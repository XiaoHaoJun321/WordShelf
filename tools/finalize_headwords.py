# -*- coding: utf-8 -*-
"""收尾：剔除重复/错误的词头，并维护一份「永不再收」的排除清单。

为什么要单独一份排除清单：prepare_batches.py 以「ECDICT 有标签 + 词库没有」为选词条件，
一旦从词库删掉某词，下次切批次时它会被重新选中。排除清单同时被本脚本和
prepare_batches.skip_word 读取，保证删掉的词不会再回流。

用法：
    python tools/finalize_headwords.py --dry-run     # 只看会改什么
    python tools/finalize_headwords.py               # 实际执行（自动备份）
"""

import argparse
import json
import os
import shutil
import sys
from datetime import datetime

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DICT_PATH = os.path.join(ROOT, "assets", "data", "base_dict.json")
EXCLUDED_PATH = os.path.join(ROOT, "tools", "base_dict_excluded.json")

# 1) 重复词头：正确拼写已在词库，且含义完全相同 —— 纯冗余，删。
DUPLICATES = {
    "reservior": "reservoir",
    "uptodate": "up-to-date",
    "vitamine": "vitamin",
    "systematical": "systematic",
    "outskirt": "outskirts",
    "hypotheses": "hypothesis",
}

# 2) 现代英语基本不用、且带 cet6 标签纯属 ECDICT 标注噪声 —— 删。
OBSOLETE = {
    "protend": "古语，意为“伸展”，现代英语不用",
    "seminate": "极罕见，意为“播种”，现代英语不用",
    "equipe": "法语借词，英语几乎不用",
}

# 3) 从未入库、也不该入库：截断残片、缩写、旧拼法、屈折形式（原形已在词库）。
NEVER = {
    "attent": "attention 的截断残片，非英语词",
    "cance": "截断残片（自称人名音译），非英语词",
    "cd": "缩写（光盘）",
    "cd-rom": "缩写（光盘驱动器）",
    "vcd": "缩写（影音光盘）",
    "b.c.": "缩写（公元前），非单词",
    "p.m.": "缩写（下午），非单词",
    "f": "单字母符号",
    "reflexion": "reflection 的旧拼法，现代标准拼写已收录",
    "emerging": "emerge 的现在分词，原形已收录",
    "founding": "found 的现在分词，原形已收录",
    "funding": "fund 的动名词，原形已收录",
    "grants": "grant 的复数，原形已收录",
    "skipping": "skip 的现在分词，原形已收录",
}


def main():
    Parser = argparse.ArgumentParser(description="剔除重复与错误词头")
    Parser.add_argument("--dry-run", action="store_true", help="只打印，不写入")
    Args = Parser.parse_args()

    with open(DICT_PATH, encoding="utf-8") as Handle:
        Data = json.load(Handle)
    Entries = Data["entries"]

    Removed = []
    for Word, Correct in DUPLICATES.items():
        if Word in Entries:
            if Correct not in Entries:
                print(f"  [警告] {Word} 的形状正确形式 {Correct} 不在词库，跳过不删")
                continue
            Removed.append((Word, f"重复：正确拼写 {Correct} 已收录"))
    for Word, Reason in OBSOLETE.items():
        if Word in Entries:
            Removed.append((Word, f"废弃：{Reason}"))

    print(f"将删除 {len(Removed)} 条：")
    for Word, Reason in Removed:
        print(f"  - {Word:<14} {Reason}")

    Excluded = sorted(set(DUPLICATES) | set(OBSOLETE) | set(NEVER))
    print(f"\n排除清单 {len(Excluded)} 条（永不选入）：{', '.join(Excluded)}")

    if Args.dry_run:
        print("\n--dry-run：未写入任何文件")
        return 0

    Stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    Backup = f"{DICT_PATH}.bak-{Stamp}"
    shutil.copy2(DICT_PATH, Backup)
    print(f"\n已备份：{os.path.basename(Backup)}")

    for Word, _ in Removed:
        Entries.pop(Word, None)

    Data["meta"]["entryCount"] = len(Entries)
    with open(DICT_PATH, "w", encoding="utf-8") as Handle:
        json.dump(Data, Handle, ensure_ascii=False, indent=1)

    Payload = {
        "note": "永不选入词库的词头：重复、废弃、截断残片、缩写与屈折形式（原形已收录）。",
        "words": Excluded,
    }
    with open(EXCLUDED_PATH, "w", encoding="utf-8") as Handle:
        json.dump(Payload, Handle, ensure_ascii=False, indent=1)

    print(f"已删除 {len(Removed)} 条，现存 {len(Entries)} 条")
    print(f"已写排除清单：{os.path.relpath(EXCLUDED_PATH, ROOT)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
