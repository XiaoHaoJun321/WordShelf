"""基础词库质量审计：校验结构、统计字段完整度、列出需要人工复核的词条。

用法：
    python tools/audit_base_dict.py                      # 审计默认输出
    python tools/audit_base_dict.py --file xxx.json
"""

import argparse
import csv
import importlib.util
import json
import os

# 复用建库脚本里的清洗与校验逻辑，保证两边判断标准一致。
Spec = importlib.util.spec_from_file_location(
    "build_base_dict", os.path.join(os.path.dirname(__file__), "build_base_dict.py")
)
Builder = importlib.util.module_from_spec(Spec)
Spec.loader.exec_module(Builder)

EXPECTED_KEYS = {
    "headword", "phonetic", "senses", "synonyms",
    "phrases", "examples", "derivatives", "tags", "source", "note",
}


def load_sources(CsvPath, Entries):
    """按词头取出 ECDICT 原始数据，供偏离度比对使用。"""
    Result = {}
    if not os.path.exists(CsvPath):
        return Result
    with open(CsvPath, "r", encoding="utf-8-sig", newline="") as Handle:
        for Row in csv.DictReader(Handle):
            Key = (Row.get("word") or "").strip().lower()
            if Key in Entries and Key not in Result:
                Result[Key] = {
                    "word": Row["word"],
                    "translation": Builder.clean_source_translation(Row.get("translation", "")),
                    "tags": (Row.get("tag") or "").split(),
                    "forms": Builder.parse_exchange(Row.get("exchange", "")),
                }
    return Result


def main():
    Parser = argparse.ArgumentParser(description="审计基础词库 JSON")
    Parser.add_argument("--file", default=os.path.join("assets", "data", "base_dict.json"))
    Parser.add_argument("--csv", default=os.path.join("tools", "ecdict.csv"))
    Parser.add_argument("--show", type=int, default=5, help="每类告警展示几条")
    Args = Parser.parse_args()

    if not os.path.exists(Args.file):
        raise SystemExit(f"找不到 {Args.file}")

    with open(Args.file, "r", encoding="utf-8") as Handle:
        Data = json.load(Handle)
    Entries = Data.get("entries") or {}
    Meta = Data.get("meta") or {}
    Sources = load_sources(Args.csv, Entries)

    print(f"文件：{Args.file}")
    print(f"体积：{os.path.getsize(Args.file) / 1048576:.2f} MB，词条 {len(Entries)} 条")
    if Meta:
        Tokens = (Meta.get("promptTokens") or 0) + (Meta.get("completionTokens") or 0)
        print(f"生成：{Meta.get('model')}，{Meta.get('requests')} 次请求，{Tokens} token"
              f"（{Tokens / max(len(Entries), 1):.0f}/条）")

    WrongShape = [Key for Key, Value in Entries.items() if set(Value.keys()) != EXPECTED_KEYS]
    print(f"\n结构不符 {len(WrongShape)} 条" + (f"：{WrongShape[:8]}" if WrongShape else ""))

    Dist = {}
    for Value in Entries.values():
        Count = len(Value.get("senses") or [])
        Dist[Count] = Dist.get(Count, 0) + 1
    print("义项数分布：" + ", ".join(f"{K}义项 {V}条" for K, V in sorted(Dist.items())))

    Total = max(len(Entries), 1)
    for Field, Label in [("examples", "例句"), ("phrases", "搭配"),
                         ("derivatives", "派生词"), ("synonyms", "近义词")]:
        Have = sum(1 for Value in Entries.values() if Value.get(Field))
        print(f"有{Label}：{Have}/{Total}（{Have / Total * 100:.1f}%）")

    Wrapped = all(
        (Value.get("phonetic") or "").startswith("/") and (Value.get("phonetic") or "").endswith("/")
        for Value in Entries.values()
    )
    print(f"音标格式全部合规：{Wrapped}")

    Issues = {}
    for Key, Value in Entries.items():
        Source = Sources.get(Key, {"word": Key, "translation": "", "tags": [], "forms": []})
        for Issue in Builder.validate_entry(Value, Source):
            Name = Issue.split(":")[0]
            Issues.setdefault(Name, []).append((Key, Issue))

    print("\n校验告警：")
    if not Issues:
        print("  无")
    for Name, Items in sorted(Issues.items(), key=lambda Pair: -len(Pair[1])):
        print(f"  {Name}：{len(Items)} 条 —— {', '.join(Key for Key, _ in Items[:8])}")

    Drift = Issues.get("meaning_drift") or []
    if Drift:
        print(f"\n需要人工复核（释义偏离，展示 {min(Args.show, len(Drift))} 条）：")
        for Key, Issue in Drift[: Args.show]:
            Source = Sources.get(Key, {"translation": ""})
            print(f"  {Key}  {Issue}")
            print(f"    源：{Source['translation'].replace(chr(10), ' / ')[:100]}")
            print(f"    出：{' | '.join(S.get('translation') or '' for S in Entries[Key]['senses'])[:100]}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
