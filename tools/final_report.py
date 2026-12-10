# -*- coding: utf-8 -*-
"""词库最终体检：覆盖率（扣掉设计排除项）、字段完整度、音标合规、重复词头。

与 audit_base_dict.py 的区别：本脚本给出**可用于对接的数字**——
把功能词、缩写碎片、排除清单从「应有词条」里扣掉，剩下的才是真正该补而没补的词。

用法：python tools/final_report.py
"""

import csv
import json
import os
import re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LEVELS = ["zk", "gk", "cet4", "cet6", "ky"]
LEVEL_NAMES = {"zk": "中考", "gk": "高考", "cet4": "四级", "cet6": "六级", "ky": "考研"}
LEGACY_CHARS = set("ә:")


def load_builder():
    import importlib.util

    Path = os.path.join(ROOT, "tools", "build_base_dict.py")
    Spec = importlib.util.spec_from_file_location("build_base_dict", Path)
    Module = importlib.util.module_from_spec(Spec)
    Spec.loader.exec_module(Module)
    return Module


def main():
    Builder = load_builder()
    with open(os.path.join(ROOT, "assets", "data", "base_dict.json"), encoding="utf-8") as Handle:
        Data = json.load(Handle)
    Entries = Data["entries"]

    try:
        with open(os.path.join(ROOT, "tools", "base_dict_excluded.json"), encoding="utf-8") as Handle:
            Excluded = {Item.lower() for Item in (json.load(Handle).get("words") or [])}
    except FileNotFoundError:
        Excluded = set()

    Tagged = {}
    with open(os.path.join(ROOT, "tools", "ecdict.csv"), encoding="utf-8-sig", newline="") as Handle:
        for Row in csv.DictReader(Handle):
            Word = (Row.get("word") or "").strip().lower()
            if not Word or not (Row.get("translation") or "").strip():
                continue
            Tags = set((Row.get("tag") or "").split()) & set(LEVELS)
            if Tags:
                Tagged.setdefault(Word, Tags)

    Designed = set(Builder.STOPWORDS) | set(Builder.ARTIFACTS) | Excluded
    Have = set(Entries)

    print("=" * 62)
    print(f"词条 {len(Entries)} 条 | 体积 {os.path.getsize(os.path.join(ROOT, 'assets', 'data', 'base_dict.json')) / 1048576:.2f} MB")
    print("=" * 62)

    print("\n【大纲覆盖】括号内为扣除设计排除项后的净值")
    Total = Effective = Covered = 0
    for Level in LEVELS:
        Wanted = {Word for Word, Tags in Tagged.items() if Level in Tags}
        Real = Wanted - Designed
        Hit = Wanted & Have
        Total += len(Wanted)
        Effective += len(Real)
        Covered += len(Hit)
        print(
            f"  {LEVEL_NAMES[Level]:<4} {len(Hit):>5}/{len(Wanted):<5} {len(Hit) / len(Wanted) * 100:>6.2f}%"
            f"   （应补 {len(Real):<5} 缺 {len(Real - Have)}）"
        )
    AllWanted = set(Tagged)
    AllReal = AllWanted - Designed
    AllHit = AllWanted & Have
    print(
        f"  {'合计':<4} {len(AllHit):>5}/{len(AllWanted):<5} {len(AllHit) / len(AllWanted) * 100:>6.2f}%"
        f"   （应补 {len(AllReal):<5} 缺 {len(AllReal - Have)}）"
    )
    Missing = sorted(AllReal - Have)
    if Missing:
        print(f"  真实缺口：{', '.join(Missing)}")

    print("\n【字段完整度】")
    Total = len(Entries)
    Checks = {
        "例句": lambda Entry: bool(Entry.get("examples")),
        "音标": lambda Entry: bool((Entry.get("phonetic") or "").strip("/ ")),
        "搭配": lambda Entry: bool(Entry.get("phrases")),
        "派生词": lambda Entry: bool(Entry.get("derivatives")),
        "近义词": lambda Entry: bool(Entry.get("synonyms")),
    }
    for Name, Test in Checks.items():
        Hit = sum(1 for Entry in Entries.values() if Test(Entry))
        print(f"  {Name:<5} {Hit:>5}/{Total}  {Hit / Total * 100:>6.2f}%")

    print("\n【合规性】")
    Legacy = [Word for Word, Entry in Entries.items() if LEGACY_CHARS & set(Entry.get("phonetic") or "")]
    print(f"  旧式音标字符（ә / :）  {len(Legacy)} 条")
    NoPos = [
        Word
        for Word, Entry in Entries.items()
        for Sense in Entry.get("senses") or []
        if not (Sense.get("pos") or "").strip()
    ]
    print(f"  义项缺词性             {len(NoPos)} 条")
    LongDef = [
        Word
        for Word, Entry in Entries.items()
        for Sense in Entry.get("senses") or []
        if len(re.findall(r"[A-Za-z']+", Sense.get("definition") or "")) > 12
    ]
    print(f"  英文释义超 12 词        {len(LongDef)} 条")
    EmptySenses = [Word for Word, Entry in Entries.items() if not Entry.get("senses")]
    print(f"  无义项                 {len(EmptySenses)} 条")
    print(f"  词头重复               {len(Entries) - len(set(Entries))} 条")

    print("\n【音标英美混杂】")
    British = [Word for Word, Entry in Entries.items() if any(Mark in (Entry.get("phonetic") or "") for Mark in ("ɒ", "əʊ"))]
    print(f"  含 ɒ / əʊ 的英式音标     {len(British)} 条（占 {len(British) / Total * 100:.2f}%）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
