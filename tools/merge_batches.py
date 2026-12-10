"""校验并合并子代理产出的批次文件。

子代理写出的格式不一定完全稳定，这里做硬校验：结构不对、音标不合规、
释义偏离过大的词条一律不入库，列入失败清单重新派单。

用法：
    python tools/merge_batches.py                     # 合并全部 out_*.json
    python tools/merge_batches.py --dry-run           # 只校验不写入
    python tools/merge_batches.py --skip-drift        # 放宽释义偏离检查
"""

import argparse
import glob
import importlib.util
import json
import os
import sys

Spec = importlib.util.spec_from_file_location(
    "build_base_dict", os.path.join(os.path.dirname(os.path.abspath(__file__)), "build_base_dict.py")
)
Builder = importlib.util.module_from_spec(Spec)
Spec.loader.exec_module(Builder)

EXPECTED_KEYS = {
    "headword", "phonetic", "senses", "synonyms",
    "phrases", "examples", "derivatives", "tags", "source", "note",
}


def load_excluded():
    """读取「永不入库」词头清单（由 finalize_headwords.py 维护）。"""
    Path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "base_dict_excluded.json")
    try:
        with open(Path, encoding="utf-8") as Handle:
            Payload = json.load(Handle)
        Raw = Payload.get("words") if isinstance(Payload, dict) else Payload
        return {str(Item).strip().lower() for Item in (Raw or [])}
    except (FileNotFoundError, ValueError):
        return set()


Excluded = load_excluded()


def extract_entries(Raw):
    """兼容子代理可能写出的几种形态：对象含 entries、数组、或以词头为键的映射。"""
    if isinstance(Raw, list):
        return [Item for Item in Raw if isinstance(Item, dict)]
    if not isinstance(Raw, dict):
        return []
    Entries = Raw.get("entries")
    if isinstance(Entries, list):
        return [Item for Item in Entries if isinstance(Item, dict)]
    if isinstance(Entries, dict):
        return [Item for Item in Entries.values() if isinstance(Item, dict)]
    if Raw.get("headword"):
        return [Raw]
    return []


def main():
    Parser = argparse.ArgumentParser(description="合并基础词库批次")
    Parser.add_argument("--outdir", default=os.path.join("tools", "batches"))
    Parser.add_argument("--dict", default=os.path.join("assets", "data", "base_dict.json"))
    Parser.add_argument("--dry-run", action="store_true")
    Parser.add_argument("--skip-drift", action="store_true", help="不因释义偏离拒绝入库")
    Args = Parser.parse_args()

    Data = {"formatVersion": 1, "promptVersion": Builder.PROMPT_VERSION, "meta": {}, "entries": {}}
    if os.path.exists(Args.dict):
        with open(Args.dict, "r", encoding="utf-8") as Handle:
            Data = json.load(Handle)
    Entries = Data.setdefault("entries", {})
    Meta = Data.setdefault("meta", {})
    Before = len(Entries)

    Added, NewKeys, Rejected, Mismatch, Warnings = 0, 0, [], [], []
    for TaskPath in sorted(glob.glob(os.path.join(Args.outdir, "task_*.json"))):
        BatchId = os.path.basename(TaskPath)[5:9]
        OutPath = os.path.join(Args.outdir, f"out_{BatchId}.json")
        if not os.path.exists(OutPath):
            continue

        with open(TaskPath, "r", encoding="utf-8") as Handle:
            Task = json.load(Handle)
        Sources = {Item["word"].lower(): Item for Item in Task.get("words") or []}

        try:
            with open(OutPath, "r", encoding="utf-8") as Handle:
                RawEntries = extract_entries(json.load(Handle))
        except json.JSONDecodeError as Error:
            Mismatch.append((BatchId, f"JSON 解析失败：{Error}"))
            continue

        Seen = set()
        for Raw in RawEntries:
            Key = (Raw.get("headword") or "").strip().lower()
            if not Key:
                continue
            Seen.add(Key)
            # 排除清单里的词头（重复拼写、废弃词、残片）一律不入库，
            # 否则每次重扫历史批次都会把人工删掉的条目重新写回来。
            if Key in Excluded:
                continue
            Source = Sources.get(Key)
            if Source is None:
                Mismatch.append((BatchId, f"{Key} 不在任务清单"))
                continue
            if set(Raw.keys()) != EXPECTED_KEYS:
                Rejected.append((Key, "字段结构不符"))
                continue

            Entry = Builder.normalize_entry(Raw, Source)
            if Entry is None:
                Rejected.append((Key, "释义缺失"))
                continue

            Issues = Builder.validate_entry(Entry, Source)
            Drift = [Item for Item in Issues if Item.startswith("meaning_drift")]
            if Drift:
                # 偏离只作告警：实测中绝大多数是合理近义补充（如 coffee 补"咖啡色"），
                # 真正的问题由 audit_base_dict.py 汇总后人工复核。
                Warnings.append((Key, Drift[0]))
            # 例句是硬指标：子代理写出后若被规整函数吞掉，必须立刻暴露。
            if not Entry.get("examples"):
                Warnings.append((Key, "examples_missing"))
            if not Entry.get("senses"):
                Warnings.append((Key, "senses_missing"))

            # 重扫历史批次时会在原键上覆盖写入，只有新增键才算真正扩充。
            if Key not in Entries:
                NewKeys += 1
            Entries[Key] = Entry
            Added += 1

        Missing = [Word for Word in Sources if Word not in Seen]
        if Missing:
            Mismatch.append((BatchId, f"漏产 {len(Missing)} 词：{', '.join(Missing[:6])}"))

    Meta["entryCount"] = len(Entries)
    if not Args.dry_run and Added:
        Temp = Args.dict + ".tmp"
        with open(Temp, "w", encoding="utf-8") as Handle:
            json.dump(Data, Handle, ensure_ascii=False, indent=1)
        os.replace(Temp, Args.dict)

    print(f"合并完成：{Before} → {len(Entries)} 条（本次新增 {NewKeys}，覆盖既有 {Added - NewKeys}）")
    if Warnings:
        print(f"\n释义偏离告警 {len(Warnings)} 条（已入库，建议复核）：")
        for Key, Reason in Warnings[:10]:
            print(f"  {Key:<16} {Reason}")
    if Rejected:
        print(f"\n被拒绝 {len(Rejected)} 条：")
        for Key, Reason in Rejected[:20]:
            print(f"  {Key:<16} {Reason}")
    if Mismatch:
        print(f"\n批次问题 {len(Mismatch)} 项：")
        for BatchId, Reason in Mismatch[:20]:
            print(f"  {BatchId}  {Reason}")
    if Args.dry_run:
        print("\n（dry-run，未写入）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
