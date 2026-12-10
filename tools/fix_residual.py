# -*- coding: utf-8 -*-
"""修掉最后两类残留问题：英文释义超 12 词、音标英式混入。

A. 释义：逐条指定替换，只替换「原文完全一致」的那条义项，避免误伤。
B. 音标：把 ɒ / əʊ 转成美式。规则
   - əʊ → oʊ（无例外）
   - ɒ → ɑː，但当 ɒ 后接 f / s / ŋ / g 时转 ɔː（off / loss / long / dog 类）
   - 词尾 (r) → r（与库内其余美式标注一致）

用法：
    python tools/fix_residual.py --defs
    python tools/fix_residual.py --phonetics --dry-run
    python tools/fix_residual.py --phonetics
"""

import argparse
import json
import os
import re
import shutil
import sys
from datetime import datetime

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DICT_PATH = os.path.join(ROOT, "assets", "data", "base_dict.json")

# 旧释义 → 新释义（都控制在 12 词内）
DEFINITION_FIXES = {
    "join": ("to become a member of a group or take part in an activity",
             "to become a member of a group"),
    "image": ("a picture or copy of something seen on a screen or in a mirror",
              "a picture of something seen on a screen or in a mirror"),
    "herself": ("used to refer to a female person as the object of her own action",
                "used for a female person as the object of her own action"),
    "shoot": ("to send something out quickly, or to kick or throw at a goal",
              "to fire a gun, or to kick or throw at a goal"),
    "smith": ("a person who makes things out of metal by heating and hammering it",
              "a person who makes things out of metal"),
    "cabin": ("a small room on a ship or the passenger area of a plane",
              "a small room on a ship, or a plane's passenger area"),
    "patent": ("the legal right to be the only one to make or sell an invention",
               "the legal right to make or sell an invention alone"),
    "badge": ("a small piece of metal or cloth worn to show who you are",
              "a small piece of metal or cloth showing who you are"),
    "escort": ("a ship or group of ships that travels with others to protect them",
               "a ship or group of ships travelling with others to protect them"),
    "rig": ("a set of equipment or a large structure such as an oil rig",
            "a set of equipment, or a large structure like an oil rig"),
    "belt": ("a strip of material worn around the waist or used to hold things",
             "a strip worn around the waist, or used to hold things"),
    "bath": ("a large container you sit in to wash, or the room containing it",
             "a large container you sit in to wash, or the bathroom"),
    "bracket": ("a piece of metal or wood fixed to a wall as a support",
                "a piece of metal or wood fixed to a wall as support"),
}


def british_to_american(Phonetic):
    """按美式读音转换英式标注。"""
    Text = Phonetic.replace("əʊ", "oʊ")
    # ɒ 后接 f / s / ŋ / g 时，美式读 ɔː
    Text = re.sub(r"ɒ(?=[fsŋɡ]|g)", "ɔː", Text)
    Text = Text.replace("ɒ", "ɑː")
    # 圆括号里的 r 是英式「可选卷舌」，美式一律发出来
    Text = re.sub(r"\(r\)", "r", Text)
    return Text


def main():
    Parser = argparse.ArgumentParser(description="修释义长度与音标英美混杂")
    Parser.add_argument("--defs", action="store_true")
    Parser.add_argument("--phonetics", action="store_true")
    Parser.add_argument("--dry-run", action="store_true")
    Args = Parser.parse_args()
    if not (Args.defs or Args.phonetics):
        Parser.print_help()
        return 1

    with open(DICT_PATH, encoding="utf-8") as Handle:
        Data = json.load(Handle)
    Entries = Data["entries"]

    DefChanges = []
    if Args.defs:
        for Word, (Old, New) in DEFINITION_FIXES.items():
            Entry = Entries.get(Word)
            if not Entry:
                print(f"  [跳过] {Word} 不在词库")
                continue
            Hit = False
            for Sense in Entry.get("senses") or []:
                if (Sense.get("definition") or "").strip() == Old:
                    Sense["definition"] = New
                    Hit = True
                    DefChanges.append((Word, Old, New))
            if not Hit:
                print(f"  [跳过] {Word} 未找到匹配原文")

    PhonChanges = []
    if Args.phonetics:
        for Word, Entry in Entries.items():
            Old = Entry.get("phonetic") or ""
            if not any(Mark in Old for Mark in ("ɒ", "əʊ")):
                continue
            New = british_to_american(Old)
            if New != Old:
                PhonChanges.append((Word, Old, New))

    if DefChanges:
        print(f"释义改写 {len(DefChanges)} 条：")
        for Word, Old, New in DefChanges:
            print(f"  {Word:<12} {len(re.findall(r'[A-Za-z]+', Old)):>2}词 → {len(re.findall(r'[A-Za-z]+', New)):>2}词  {New}")
    if Args.phonetics:
        print(f"\n音标转换 {len(PhonChanges)} 条：")
        for Word, Old, New in PhonChanges:
            print(f"  {Word:<16} {Old:<22} → {New}")

    if Args.dry_run:
        print("\n--dry-run：未写入")
        return 0

    Stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    Backup = f"{DICT_PATH}.bak-{Stamp}"
    shutil.copy2(DICT_PATH, Backup)
    print(f"\n已备份：{os.path.basename(Backup)}")

    for Word, _, New in PhonChanges:
        Entries[Word]["phonetic"] = New

    with open(DICT_PATH, "w", encoding="utf-8") as Handle:
        json.dump(Data, Handle, ensure_ascii=False, indent=1)
    print(f"已写入：释义 {len(DefChanges)} 处、音标 {len(PhonChanges)} 处")
    return 0


if __name__ == "__main__":
    sys.exit(main())
