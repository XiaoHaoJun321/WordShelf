"""把待补的词条切成任务文件，交给子代理逐批生成。

本地运行，不调用任何付费接口：只做选词、清洗 ECDICT 释义、切分任务。
子代理读取 task_XXXX.json，按项目 DictionaryEntry 范式写出 out_XXXX.json，
再由 merge_batches.py 校验合并。

用法：
    python tools/prepare_batches.py --size 40 --batches 3
    python tools/prepare_batches.py --size 40 --batches 20 --start 1530
"""

import argparse
import importlib.util
import json
import os
import sys

Spec = importlib.util.spec_from_file_location(
    "build_base_dict", os.path.join(os.path.dirname(os.path.abspath(__file__)), "build_base_dict.py")
)
Builder = importlib.util.module_from_spec(Spec)
Spec.loader.exec_module(Builder)

# 不适合进学习词库的形态：全大写缩写（UK / USA / IBM / TV / PM / PP）与
# 单个字母、罗马数字碎片（j / x / p / ii / iii）。人名地名保留，阅读时确实会遇到。
ABBREV_MIN_LENGTH = 2

# 明确的语气词/碎片：字典里有，但不值得占一个学习单元。
FRAGMENTS = {"erm", "mm", "hmm", "eh", "ooh", "ah", "oh", "uh", "ha", "hm"}


def load_excluded():
    """读取「永不选入」清单（由 finalize_headwords.py 维护）。

    词库删掉某词后，若不记录在此，下次切批次会把它重新选中 —— 这是排除清单存在的唯一原因。
    """
    Path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "base_dict_excluded.json")
    try:
        with open(Path, encoding="utf-8") as Handle:
            Payload = json.load(Handle)
        Raw = Payload.get("words") if isinstance(Payload, dict) else Payload
        return {str(Item).strip().lower() for Item in (Raw or [])}
    except (FileNotFoundError, ValueError):
        return set()


EXCLUDED = load_excluded()


def skip_word(Word):
    """判断该词头是否应跳过：只挡缩写与碎片，不挡正常词汇。"""
    Text = (Word or "").strip()
    if not Text:
        return True
    if Text.lower() in EXCLUDED:
        return True
    if Text.lower() in FRAGMENTS:
        return True
    # 单个字母（a / I 由停用词表另行处理）
    if len(Text) == 1:
        return True
    # 全大写且长度≥2：缩写或罗马数字
    if len(Text) >= ABBREV_MIN_LENGTH and Text.isupper():
        return True
    return False


def main():
    Parser = argparse.ArgumentParser(description="切分基础词库补全任务")
    Parser.add_argument("--csv", default=os.path.join("tools", "ecdict.csv"))
    Parser.add_argument("--dict", default=os.path.join("assets", "data", "base_dict.json"))
    Parser.add_argument("--outdir", default=os.path.join("tools", "batches"))
    Parser.add_argument("--size", type=int, default=40, help="每个任务文件的词条数")
    Parser.add_argument("--batches", type=int, default=1, help="本次生成几个任务文件")
    Parser.add_argument("--start", type=int, default=0, help="任务编号起始值，避免覆盖已有任务")
    Parser.add_argument(
        "--levels",
        default="cet6,ky,cet4,gk,zk",
        help="按大纲词表优先选词，逗号分隔（默认六级→考研→四级→高考→中考，空字符串则退回按词频选词）",
    )
    Args = Parser.parse_args()

    # 已经生成的词头，不再重复派单
    Existing = set()
    if os.path.exists(Args.dict):
        with open(Args.dict, "r", encoding="utf-8") as Handle:
            Existing = set((json.load(Handle).get("entries") or {}).keys())
        print(f"已有词条 {len(Existing)} 条，将跳过")

    Need = Args.size * Args.batches
    Levels = [Item.strip() for Item in (Args.levels or "").split(",") if Item.strip()]
    # 指定大纲词表时要把整个候选池都拿出来排序，否则前面的词频切片会把大纲词切掉。
    Pool = 200000 if Levels else len(Existing) + Need + 200
    Candidates = Builder.load_candidates(Args.csv, Pool, [], 1, 20000, False, Levels)
    Fresh = [
        Item for Item in Candidates
        if Item["word"].lower() not in Existing and not skip_word(Item["word"])
    ]
    if len(Fresh) < Need:
        print(f"[warn] 候选池只剩 {len(Fresh)} 条，不足 {Need} 条", file=sys.stderr)
        Fresh = Fresh[:Need]

    os.makedirs(Args.outdir, exist_ok=True)
    Written = 0
    for Index in range(Args.batches):
        Slice = Fresh[Index * Args.size:(Index + 1) * Args.size]
        if not Slice:
            break
        BatchNo = Args.start + Index
        BatchId = f"{BatchNo:04d}"
        Path = os.path.join(Args.outdir, f"task_{BatchId}.json")
        Payload = {
            "batchId": BatchId,
            "promptVersion": Builder.PROMPT_VERSION,
            "words": [
                {
                    "word": Item["word"],
                    "translation": Item["translation"],
                    "tags": Item["tags"],
                    "forms": Item["forms"],
                }
                for Item in Slice
            ],
        }
        with open(Path, "w", encoding="utf-8") as Handle:
            json.dump(Payload, Handle, ensure_ascii=False, indent=1)
        Written += 1
        print(f"  {Path}  {len(Slice)} 词：{Slice[0]['word']} … {Slice[-1]['word']}")

    print(f"共生成 {Written} 个任务文件，覆盖 {min(Need, len(Fresh))} 个新词")
    return 0


if __name__ == "__main__":
    sys.exit(main())
