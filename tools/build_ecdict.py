"""把 ECDICT 的 ecdict.csv 转换成应用内使用的只读 SQLite 词库。

用法：
    python tools/build_ecdict.py                    # 默认精简库：考试标签 + 高频词
    python tools/build_ecdict.py --all              # 全量导入
    python tools/build_ecdict.py --out path.db      # 指定输出文件

输入默认读取 tools/ecdict.csv（可从 https://github.com/skywind3000/ECDICT 下载，
MIT 协议）。生成的数据库不提交到仓库，由使用者本地生成或用发布附件。
"""

import argparse
import csv
import os
import sqlite3
import sys

# 收录的考试标签：中考、高考、四六级、考研、托福、雅思、GRE
CORE_TAGS = {"zk", "gk", "cet4", "cet6", "ky", "toefl", "ielts", "gre"}
# 精简库额外收录的高频词范围（BNC/COCA 词频排名）
CORE_FREQ_RANK = 20000

COLUMNS = ["word", "phonetic", "definition", "translation", "pos",
           "collins", "oxford", "tag", "bnc", "frq", "exchange"]


def parse_int(Value):
    try:
        return int(str(Value).strip() or 0)
    except ValueError:
        return 0


def clean(Value):
    return (Value or "").strip()


def should_keep(Row, KeepAll):
    if KeepAll:
        return True
    Tags = set(clean(Row.get("tag", "")).split())
    if Tags & CORE_TAGS:
        return True
    Ranks = [Rank for Rank in (parse_int(Row.get("bnc")), parse_int(Row.get("frq"))) if Rank > 0]
    return bool(Ranks) and min(Ranks) <= CORE_FREQ_RANK


def main():
    Parser = argparse.ArgumentParser()
    Parser.add_argument("--csv", default=os.path.join("tools", "ecdict.csv"))
    Parser.add_argument("--out", default=os.path.join("assets", "data", "ecdict.db"))
    Parser.add_argument("--all", action="store_true", help="导入全部词条")
    Args = Parser.parse_args()

    if not os.path.exists(Args.csv):
        print(f"找不到 {Args.csv}，请先下载 ECDICT 的 ecdict.csv。", file=sys.stderr)
        return 1

    os.makedirs(os.path.dirname(Args.out), exist_ok=True)
    if os.path.exists(Args.out):
        os.remove(Args.out)

    Connection = sqlite3.connect(Args.out)
    Cursor = Connection.cursor()
    Cursor.execute("PRAGMA journal_mode=OFF")
    Cursor.execute("PRAGMA synchronous=OFF")
    Cursor.execute("""
        CREATE TABLE entries (
            word_lower TEXT PRIMARY KEY,
            word TEXT NOT NULL,
            phonetic TEXT NOT NULL DEFAULT '',
            translation TEXT NOT NULL DEFAULT '',
            definition TEXT NOT NULL DEFAULT '',
            tags TEXT NOT NULL DEFAULT '',
            bnc INTEGER NOT NULL DEFAULT 0,
            frq INTEGER NOT NULL DEFAULT 0,
            exchange TEXT NOT NULL DEFAULT ''
        )
    """)

    Seen = set()
    Kept = 0
    with open(Args.csv, "r", encoding="utf-8-sig", newline="") as Handle:
        Reader = csv.DictReader(Handle)
        for Row in Reader:
            Word = clean(Row.get("word"))
            if not Word or "\n" in Word or "\t" in Word:
                continue
            Key = Word.lower()
            if Key in Seen or not should_keep(Row, Args.all):
                continue
            Translation = clean(Row.get("translation"))
            Definition = clean(Row.get("definition"))
            # 没有任何释义的词条没有查询价值
            if not Translation and not Definition:
                continue

            Seen.add(Key)
            Cursor.execute(
                """INSERT OR REPLACE INTO entries
                   (word_lower, word, phonetic, translation, definition, tags, bnc, frq, exchange)
                   VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)""",
                (
                    Key,
                    Word,
                    clean(Row.get("phonetic")),
                    Translation,
                    Definition,
                    clean(Row.get("tag")),
                    parse_int(Row.get("bnc")),
                    parse_int(Row.get("frq")),
                    clean(Row.get("exchange")),
                ),
            )
            Kept += 1

    Cursor.execute("CREATE INDEX idx_entries_tags ON entries(tags)")
    Cursor.execute("CREATE INDEX idx_entries_freq ON entries(bnc, frq)")
    Connection.commit()
    Cursor.execute("VACUUM")
    Connection.close()

    Size = os.path.getsize(Args.out) / 1024 / 1024
    print(f"完成：{Args.out}，{Kept} 个词条，{Size:.1f} MB")
    return 0


if __name__ == "__main__":
    sys.exit(main())
