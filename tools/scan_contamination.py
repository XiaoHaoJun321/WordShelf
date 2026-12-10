"""扫描基础词库里的「串义」条目：释义其实是别的词的。

子代理在重写词条时已人工剔除了一批（ethical 写成「民族的」之类），
这个脚本用来兜剩下的：把每条词条的释义与它自己的 ECDICT 原文比一次，
再与形近词的 ECDICT 原文比一次。如果与自己原文重合很低、
却与某个形近词高度重合，就说明这条被别的词顶替了。

用法：
    python tools/scan_contamination.py            # 全量扫描并列出可疑条目
    python tools/scan_contamination.py --top 40   # 只看前 40 条
"""

import argparse
import csv
import difflib
import json
import os
import re
import sys

CJK = re.compile(r"[\u4e00-\u9fff]")

# 释义里高频出现、但不承载语义的虚字：比对时先剔除，
# 否则「伦理的」和「民族的」会因为共用一个「的」而被判成吻合。
FUNCTION_CHARS = set("的地得了着过和与等及或而使让从向对在为是有无之其所")


def load_ecdict(Path):
    """读取 ECDICT，返回 {小写词头: 中文释义}。"""
    Rows = {}
    with open(Path, "r", encoding="utf-8-sig", newline="") as Handle:
        for Row in csv.DictReader(Handle):
            Word = (Row.get("word") or "").strip().lower()
            if not Word or Word in Rows:
                continue
            Rows[Word] = (Row.get("translation") or "").strip()
    return Rows


def hanzi(Text):
    """取文本里的汉字集合，忽略词性缩写与标点。"""
    return set(CJK.findall(Text or ""))


def content_hanzi(Text):
    """只取承载语义的汉字，剔除「的、地、了、为、是」这类虚字。"""
    return {Char for Char in CJK.findall(Text or "") if Char not in FUNCTION_CHARS}


def overlap(Left, Right):
    """Left 有多少内容能在 Right 里找到（precision）。"""
    if not Left:
        return 0.0
    if not Right:
        return 0.0
    return len(Left & Right) / len(Left)


def neighbors(Word, Pool, Cache):
    """取形近词：首字母相同、长度相差不超过 2、编辑距离 ≤ 2。"""
    if Word in Cache:
        return Cache[Word]
    Candidates = []
    First = Word[:1]
    for Other in Pool:
        if Other == Word or Other[:1] != First:
            continue
        if abs(len(Other) - len(Word)) > 2:
            continue
        # 先做廉价过滤，避免对 5000 词全量算编辑距离
        if difflib.SequenceMatcher(None, Word, Other).quick_ratio() < 0.65:
            continue
        if difflib.SequenceMatcher(None, Word, Other).ratio() < 0.72:
            continue
        Candidates.append(Other)
    Cache[Word] = Candidates
    return Candidates


def main():
    Parser = argparse.ArgumentParser(description="扫描基础词库中的串义条目")
    Parser.add_argument("--dict", default=os.path.join("assets", "data", "base_dict.json"))
    Parser.add_argument("--csv", default=os.path.join("tools", "ecdict.csv"))
    Parser.add_argument("--top", type=int, default=25, help="最多列出多少条")
    Parser.add_argument("--own-min", type=float, default=0.60, help="与自身原文的覆盖率下限")
    Parser.add_argument("--neighbor-min", type=float, default=0.65, help="与形近词原文的覆盖率下限")
    Args = Parser.parse_args()

    with open(Args.dict, "r", encoding="utf-8") as Handle:
        Entries = json.load(Handle).get("entries") or {}
    Ecdict = load_ecdict(Args.csv)
    Pool = list(Ecdict.keys())
    Cache = {}

    Flagged = []
    for Word, Entry in Entries.items():
        Own = Ecdict.get(Word)
        if not Own:
            continue
        Senses = Entry.get("senses") or []
        if not Senses:
            continue
        # 只看第一条义项：它是子代理认定的「主义」。
        # 若主义的实词在自身源释义里一个都找不到，基本可以断定这条写的是别的词。
        Core = content_hanzi(Senses[0].get("translation"))
        if not Core:
            continue
        if Core & content_hanzi(Own):
            continue  # 主义能在自身源释义里找到依据，正常

        # 主义与自身原文完全不搭：找它到底来自哪个形近词
        Best = (None, 0.0)
        for Other in neighbors(Word, Pool, Cache):
            OtherSource = Ecdict.get(Other)
            if not OtherSource:
                continue
            Score = overlap(Core, content_hanzi(OtherSource))
            if Score > Best[1]:
                Best = (Other, Score)

        if Best[0] and Best[1] >= Args.neighbor_min:
            Flagged.append((Word, Best[0], Best[1], Entry))

    Flagged.sort(key=lambda Item: Item[2], reverse=True)
    print(f"词条 {len(Entries)} 条，主义与自身原文对不上且能在形近词找到来源的：{len(Flagged)} 条\n")
    for Word, Other, Score, Entry in Flagged[: Args.top]:
        Senses = " | ".join(
            f"{Sense.get('pos', '')} {Sense.get('translation', '')}".strip()
            for Sense in Entry.get("senses") or []
        )
        print(f"{Word:<16} 主义疑来自 {Other:<16} 吻合{Score:.2f}")
        print(f"    当前释义：{Senses[:90]}")
        print(f"    自身原文：{Ecdict.get(Word, '')[:80]}")
        print(f"    {Other} 原文：{Ecdict.get(Other, '')[:80]}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
