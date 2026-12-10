# -*- coding: utf-8 -*-
"""核对「词头拼写可疑」清单：区分真拼错与只是缺词频元数据。

判据来源：ECDICT 的 collins/oxford/bnc/frq 四列全空时高度可疑。
但连字符复合词（so-called）、屈折形式（hypotheses）、复数常用词（tactics）
天然没有这四列，属误报。本脚本对每条给出交叉证据，便于人工判定。
"""
import csv
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CSV_PATH = os.path.join(ROOT, "tools", "ecdict.csv")
DICT_PATH = os.path.join(ROOT, "assets", "data", "base_dict.json")


def load_csv():
    Rows = {}
    with open(CSV_PATH, encoding="utf-8-sig", newline="") as File:
        for Row in csv.DictReader(File):
            Word = (Row.get("word") or "").strip()
            if Word:
                Rows.setdefault(Word.lower(), []).append(Row)
    return Rows


def variants(Word):
    """给出可能的「正确拼写」候选，用于在 CSV 里找对应条目。"""
    Out = []
    if "-" in Word:
        Out.append(Word.replace("-", ""))
        Out.append(Word.replace("-", " "))
    if " " in Word:
        Out.append(Word.replace(" ", ""))
        Out.append(Word.replace(" ", "-"))
    # 复数 / 单数
    for Suffix, Stripped in (("s", ""), ("es", ""), ("ies", "y")):
        if Word.endswith(Suffix) and len(Word) > len(Suffix) + 2:
            Out.append(Word[: -len(Suffix)] + Stripped)
    Out.append(Word + "s")
    Out.append(Word + "es")
    if Word.endswith("y"):
        Out.append(Word[:-1] + "ies")
    # 常见同音/近形替换
    for Old, New in (
        ("ary", "ory"), ("ory", "ary"),
        ("ent", "ant"), ("ant", "ent"),
        ("ance", "ence"), ("ence", "ance"),
        ("ise", "ize"), ("ize", "ise"),
        ("our", "or"), ("or", "our"),
        ("ll", "l"), ("l", "ll"),
        ("mm", "m"), ("m", "mm"),
        ("ss", "s"), ("s", "ss"),
        ("tt", "t"), ("t", "tt"),
    ):
        if Old in Word:
            Out.append(Word.replace(Old, New, 1))
    # 词尾 e 增删
    if Word.endswith("e"):
        Out.append(Word[:-1])
    else:
        Out.append(Word + "e")
    return [Item for Item in dict.fromkeys(Out) if Item and Item != Word]


def rating(Row):
    """ECDICT 里缺值写作 "0" 或空串，两种都算无数据。"""
    Out = []
    for Key in ("collins", "oxford", "bnc", "frq"):
        Value = str(Row.get(Key) or "").strip()
        Out.append("" if Value in ("", "0") else Value)
    return tuple(Out)


def main():
    Rows = load_csv()
    Entries = json.load(open(DICT_PATH, encoding="utf-8"))["entries"]

    Flagged = []
    for Word in Entries:
        Row = Rows.get(Word)
        if not Row:
            continue
        if all(not Item for Item in rating(Row[0])):
            Flagged.append(Word)

    print(f"四列全空的词条：{len(Flagged)} 条\n")
    print(f"{'词头':<16}{'标签':<14}{'exchange':<26}{'近形同存':<22}判定线索")
    print("-" * 100)
    for Word in sorted(Flagged):
        Row = Rows[Word][0]
        Tags = " ".join((Row.get("tag") or "").split()) or "-"
        Exchange = (Row.get("exchange") or "").strip() or "-"
        Twins = [Item for Item in variants(Word) if Item in Rows]
        TwinText = " ".join(Twins[:3]) if Twins else "-"
        print(f"{Word:<16}{Tags:<14}{Exchange[:24]:<26}{TwinText[:20]:<22}")


if __name__ == "__main__":
    main()
