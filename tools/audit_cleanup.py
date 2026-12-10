"""基础词库的收尾体检：四个已知问题的量化报告。

不需要子代理，纯本地统计：
1. 词头拼写可疑 —— ECDICT 里 collins/oxford/bnc/frq 全空的词，多为拼错的词头
2. 音标英美混杂 —— 含 ɒ / əʊ / aɪə 等英式特征音的比例
3. 音标与首义项词性不符 —— 名动异读词可能取了错误一侧
4. 大小写/单复数同形词 —— 词库按小写建索引会撞键的那一类

用法：
    python tools/audit_cleanup.py
"""

import csv
import json
import os
import re
import sys

CJK = re.compile(r"[\u4e00-\u9fff]")

# 真正的英式音标特征：短 o（ɒ）与 eʊ 双元音（əʊ）。
# 注意 aɪə / aʊə / ɪə 不能算 —— /ˈpaʊər/、/ˈsaɪəns/ 在美式转写里也这么写。
BRITISH_MARKS = ("ɒ", "əʊ")

# 名动异读（重音移位）的常见词：只有这些词的音标才存在「取错一侧」的问题。
# 大体同音的重音词（result、police、report）不在此列，它们的名动读音一致。
STRESS_SHIFT_WORDS = {
    "record", "present", "permit", "produce", "project", "protest", "reject",
    "subject", "object", "contract", "contest", "convert", "convict", "extract",
    "export", "import", "increase", "decrease", "insult", "conduct", "conflict",
    "content", "contrast", "desert", "digest", "discount", "escort", "impact",
    "incline", "insert", "rebel", "refuse", "survey", "suspect", "transfer",
    "transport", "upset", "address", "attribute", "advocate", "alternate",
    "appropriate", "associate", "combine", "compact", "compound", "console",
    "converse", "delegate", "duplicate", "estimate", "exploit", "frequent",
    "graduate", "invalid", "minute", "moderate", "perfect", "refund", "segment",
    "separate", "subordinate", "suspect", "torment", "update", "upgrade",
}


def load_ecdict(Path):
    Rows = {}
    with open(Path, "r", encoding="utf-8-sig", newline="") as Handle:
        for Row in csv.DictReader(Handle):
            Word = (Row.get("word") or "").strip().lower()
            if not Word or Word in Rows:
                continue
            Rows[Word] = Row
    return Rows


def main():
    with open(os.path.join("assets", "data", "base_dict.json"), "r", encoding="utf-8") as Handle:
        Entries = json.load(Handle).get("entries") or {}

    try:
        with open(os.path.join("tools", "base_dict_unknown.json"), "r", encoding="utf-8") as Handle:
            Unknown = set(json.load(Handle))
    except FileNotFoundError:
        Unknown = set()

    Rows = load_ecdict(os.path.join("tools", "ecdict.csv"))

    # ---- 1. 词头拼写可疑：四个权威字段全空 ----
    Suspicious = []
    for Word in Entries:
        Row = Rows.get(Word)
        if not Row:
            continue
        Stars = "".join(str(Row.get(Key) or "").strip() for Key in ("collins", "oxford"))
        Ranks = [int(Value) for Value in (Row.get("bnc") or "0", Row.get("frq") or "0") if str(Value).isdigit()]
        if not Stars.strip("0") and not any(Rank > 0 for Rank in Ranks):
            Suspicious.append(Word)

    # ---- 2. 音标英美混杂 ----
    British = []
    for Word, Entry in Entries.items():
        Phonetic = Entry.get("phonetic") or ""
        if any(Mark in Phonetic for Mark in BRITISH_MARKS):
            British.append((Word, Phonetic))

    # ---- 3. 名动异读词：音标是否与首义项词性对得上 ----
    Mismatch = []
    for Word, Entry in Entries.items():
        if Word not in STRESS_SHIFT_WORDS:
            continue
        Senses = Entry.get("senses") or []
        if not Senses:
            continue
        First = (Senses[0].get("pos") or "").strip()
        Phonetic = Entry.get("phonetic") or ""
        Inner = Phonetic.strip("/")
        if "ˈ" not in Inner:
            continue
        # 名词侧重音在首音节，动词侧在后：重音位置与首义项词性矛盾就记一笔
        StressLate = Inner.index("ˈ") > 1
        if First == "n." and StressLate:
            Mismatch.append((Word, Phonetic, "首义项 n.，音标重音在后（取了动词读音）"))
        elif First in ("v.", "vt.", "vi.") and not StressLate:
            Mismatch.append((Word, Phonetic, "首义项是动词，音标重音在前（取了名词读音）"))

    # ---- 4. 大小写 / 单复数同形 ----
    CasePairs = []
    for Word in Entries:
        Row = Rows.get(Word)
        if not Row:
            continue
        Original = (Row.get("word") or "").strip()
        if Original and Original[0].isupper() and Original.lower() == Word:
            CasePairs.append((Word, Original))

    PluralPairs = []
    for Word in Entries:
        for Suffix, Base in (("s", Word[:-1]), ("es", Word[:-2])):
            if Word.endswith(Suffix) and len(Base) >= 3 and Base in Entries:
                PluralPairs.append((Base, Word))
                break

    print(f"词条总数：{len(Entries)}\n")
    print(f"[1] 词头拼写可疑（collins/oxford/bnc/frq 全空）：{len(Suspicious)} 条")
    for Word in Suspicious[:12]:
        print(f"     {Word:<16} {Rows[Word].get('translation', '')[:40]}")
    print(f"\n[2] 含英式音标特征（ɒ / əʊ / ɪə 等）：{len(British)} 条")
    for Word, Phonetic in British[:12]:
        print(f"     {Word:<16} {Phonetic}")
    print(f"\n[3] 首义项为名词但音标重音在后（疑取动词读音）：{len(Mismatch)} 条")
    for Word, Phonetic, Reason in Mismatch[:12]:
        print(f"     {Word:<16} {Phonetic:<20} {Reason}")
    print(f"\n[4] 大小写同形词：{len(CasePairs)} 条 —— {', '.join(W for W, _ in CasePairs[:10])}")
    print(f"\n[5] 单复数同形词对：{len(PluralPairs)} 组 —— {', '.join(f'{A}/{B}' for A, B in PluralPairs[:10])}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
