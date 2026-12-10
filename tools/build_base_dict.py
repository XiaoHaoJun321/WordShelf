"""用 ECDICT 常见词 + AI 校对，生成符合本项目 DictionaryEntry 范式的基础词库。

设计要点：
  1. 中文释义以 ECDICT 原文为唯一依据，AI 只负责清洗与格式化，不得新增义项；
     这样可以避免 LLM 改写释义引入幻觉，同时保住 ECDICT 可靠的部分。
  2. AI 主要补 ECDICT 缺失或质量差的字段：标准 IPA 音标、简明英文释义、
     近义词、常用搭配、例句、派生词。
  3. 每条词条落盘前做 schema 校验与释义偏离度检测，异常只标记不丢弃，
     最终在报告中汇总，便于人工抽样复核。
  4. 支持断点续跑：输出文件里已有的词头会跳过，中途中断不必重来。

用法：
    python tools/build_base_dict.py --dry-run                 # 只看选词，不花钱
    python tools/build_base_dict.py --limit 20 --seed flawless,less
    python tools/build_base_dict.py --limit 500 --workers 4
"""

import argparse
import concurrent.futures
import csv
import json
import os
import re
import sys
import threading
import time
import urllib.error
import urllib.request

# 收录的考试标签，与 build_ecdict.py 保持一致。
CORE_TAGS = {"zk", "gk", "cet4", "cet6", "ky", "toefl", "ielts", "gre"}

# 提示词版本号，改动提示词时递增，便于回溯某批数据的生成条件。
PROMPT_VERSION = "base-v1"

# 功能词（冠词、介词、代词、连词、助动词）：词频极高但对学习词库价值低，默认排除。
STOPWORDS = {
    "a", "an", "the", "and", "or", "but", "if", "of", "to", "in", "on", "at", "by",
    "for", "with", "from", "into", "onto", "upon", "about", "above", "below", "over",
    "under", "between", "among", "through", "during", "before", "after", "since",
    "until", "till", "as", "than", "so", "because", "though", "although", "while",
    "i", "me", "my", "mine", "we", "us", "our", "ours", "you", "your", "yours",
    "he", "him", "his", "she", "her", "hers", "it", "its", "they", "them", "their",
    "theirs", "this", "that", "these", "those", "who", "whom", "whose", "which",
    "what", "when", "where", "why", "how", "all", "any", "both", "each", "few",
    "more", "most", "other", "some", "such", "no", "nor", "not", "only", "own",
    "same", "too", "very", "just", "also", "then", "there", "here", "now", "up",
    "down", "out", "off", "again", "further", "once", "am", "is", "are", "was",
    "were", "be", "been", "being", "have", "has", "had", "having", "do", "does",
    "did", "doing", "done", "will", "would", "shall", "should", "can", "could",
    "may", "might", "must", "ought", "let", "yes", "ok", "okay", "oh", "hi",
}

# 合法词头：仅英文字母、空格、连字符、撇号、句点（排除 "analyze/-yse" 这类合并写法）。
HEADWORD_PATTERN = re.compile(r"^[A-Za-z][A-Za-z \-'.]{0,29}$")

# 缩写残片与语气词：不是独立词条或无可学价值，直接跳过。
ARTIFACTS = {
    "n't", "'s", "'re", "'ve", "'ll", "'d", "'m", "'t", "t's",
    "mr", "mrs", "ms", "dr", "prof", "st", "jr", "sr", "etc", "ie", "eg", "vs",
    "erm", "um", "uh", "hmm", "yeah", "yep", "nope", "ah", "eh", "ow", "ha",
}

# 旧式 ASCII 转写里常见、标准 IPA 不应出现的字符。
# 注意只列真正非法的：ә 是 ECDICT 用的西里尔转写，":" 不是 IPA 的长度符号（应为 ː）。
LEGACY_PHONETIC_CHARS = set("ә:")

# 音标里至少应出现其中之一，否则视为可疑（用来兜住 AI 直接复制旧转写的情况）。
IPA_HINTS = set("ˈˌəɪʊʌæɑɔɜɛɐɵøœŋʃʒθðɹɾʧʤɒɚɝʉɨeiaou")

SYSTEM_PROMPT = """你是一位专业的英汉双语词典编辑，熟悉国际音标（IPA）与英语教学词表。
你只输出一个合法的 JSON 对象，不要输出 Markdown 代码块、注释或任何解释性文字。"""

# 逐词要求，配合 SYSTEM_PROMPT 使用。
USER_PROMPT_TEMPLATE = """请为下列英文词条生成词典数据，严格按给定结构输出 JSON。

输入数据（每条含 word 与 ECDICT 提供的中文释义 translation、考试标签 tags）：
{payload}

必须遵守的规则：
1. 只输出 {{"entries": [ ... ]}}，entries 顺序与输入一致，不得遗漏或新增词条。
2. headword 原样返回输入的 word。
3. phonetic：标准国际音标（IPA），用斜杠包裹，例如 /ˈflɔːləs/。
   - 必须使用真正的 IPA 符号，禁止使用 ә、: 这类旧式 ASCII 转写；
   - 多音节词标注主重音 ˈ，必要时标次重音 ˌ；单音节词可不标重音；
   - 美式与英式差异较大时，采用美式发音。
4. senses：以输入的中文释义为唯一依据，输出 1~4 条最常用的义项（重要：最多 4 条）。
   - 同一词性的近义释义要合并，例如「话, 消息, 词, 诺言」可并成 2 条；
   - 按使用频率排序，最常用的排最前；
   - 不得新增原释义中不存在的义项，不得改变原意；
   - 输入已剔除专业领域义项，禁止自行补充计算机、化学、医学等专业含义；
   - 每条 sense 必须含 pos（n./v./vt./vi./adj./adv./prep./conj./pron./num./art./int./phr. 等）、
     translation（简洁中文释义）、definition（简明英文释义，不超过 12 词）。
5. synonyms：1~4 个英文近义词；确实没有时可为空数组。
6. phrases：1~2 条常用搭配，每条含 phrase 与中文 meaning。
7. examples：1 条例句，含 en 与中文 zh；句子要短、自然、符合该词最常见用法，
   句中必须出现 headword 或其变形。
8. derivatives：列出该词确实存在的常见派生词（含 word 与中文 meaning），覆盖不同词性；
   没有派生词时输出空数组，不要为了凑数编造。
9. tags：原样返回输入的 tags 数组。
10. 输出字段名必须与下面结构完全一致，不要添加其他字段：
{{"entries": [{{"headword": "", "phonetic": "", "senses": [{{"pos": "", "translation": "", "definition": ""}}], "synonyms": [""], "phrases": [{{"phrase": "", "meaning": ""}}], "examples": [{{"en": "", "zh": ""}}], "derivatives": [{{"word": "", "meaning": ""}}], "tags": [""]}}]}}
"""


def log(Message):
    print(Message, flush=True)


def parse_int(Value):
    try:
        return int(str(Value).strip() or 0)
    except ValueError:
        return 0


def clean(Value):
    return (Value or "").strip()


# 方括号领域标注（[计]、[化]、[医]、[经] 等）标识的是专业义项，基础词库不收录。
DOMAIN_LINE = re.compile(r"^\s*\[[^\]]{1,6}\]")
DOMAIN_INLINE = re.compile(r"\[[^\]]{1,6}\]")


def clean_source_translation(Text):
    """剔除带领域标注的义项行，并清理行内残留标注。

    在输入端做清洗是关键：专业义项根本不会出现在发给 AI 的素材里，
    AI 也就无法把它"忠实地"复述进结果。仅靠提示词约束并不可靠。
    """
    Lines = []
    for Line in re.split(r"\\n|\n", Text or ""):
        Line = Line.strip()
        if not Line:
            continue
        if DOMAIN_LINE.match(Line):
            continue  # 整行都是专业义项，直接丢弃
        Line = DOMAIN_INLINE.sub("", Line).strip()
        if Line:
            Lines.append(Line)
    return "\n".join(Lines)


def parse_exchange(Text):
    """解析 ECDICT 的 exchange 字段，取出词形变化，如 p:did/d:done → [did, done]。"""
    Forms = []
    for Part in (Text or "").split("/"):
        if ":" not in Part:
            continue
        _, _, Value = Part.partition(":")
        Value = Value.strip()
        if Value:
            Forms.append(Value)
    return Forms


def load_candidates(CsvPath, Limit, Seeds, MinRank, MaxRank, KeepStopwords=False, Levels=None):
    """从 ecdict.csv 挑选候选词：先放种子词，再按词频补足。

    传入 Levels（如 ["cet6", "ky", "cet4"]）时改为按大纲词表优先排序：
    命中越靠前的词表越先产出，同层内再按词频。这样能保证大纲词先被覆盖，
    而不是被 brian、leeds 这类高频非大纲词挤占前面几轮的名额。
    """
    if not os.path.exists(CsvPath):
        raise SystemExit(f"找不到 {CsvPath}，请先下载 ECDICT 的 ecdict.csv。")

    Rows = {}
    with open(CsvPath, "r", encoding="utf-8-sig", newline="") as Handle:
        for Row in csv.DictReader(Handle):
            Word = clean(Row.get("word"))
            if not Word or not HEADWORD_PATTERN.match(Word):
                continue
            Key = Word.lower()
            if Key in Rows:
                continue
            if not KeepStopwords and Key in STOPWORDS:
                continue
            if Key in ARTIFACTS:
                continue
            Translation = clean_source_translation(clean(Row.get("translation")))
            if not Translation:
                continue  # 清洗后没有通用释义的词条无法作为基础词库

            Tags = clean(Row.get("tag")).split()
            Bnc = parse_int(Row.get("bnc"))
            Frq = parse_int(Row.get("frq"))
            Ranks = [Rank for Rank in (Bnc, Frq) if Rank > 0]
            BestRank = min(Ranks) if Ranks else 10 ** 9

            if not (set(Tags) & CORE_TAGS) and not (MinRank <= BestRank <= MaxRank):
                continue

            Rows[Key] = {
                "word": Word,
                "translation": Translation,
                "tags": Tags,
                "bnc": Bnc,
                "frq": Frq,
                "rank": BestRank,
                "forms": parse_exchange(Row.get("exchange")),
            }

    Selected = []
    Seen = set()

    # 种子词优先：用于指定抽查对象，例如用户提到的 flawless / less。
    for Seed in Seeds:
        Key = Seed.strip().lower()
        if Key in Rows and Key not in Seen:
            Selected.append(Rows[Key])
            Seen.add(Key)
        elif Key not in Rows:
            log(f"[warn] 种子词 {Seed} 不在候选池，已跳过")

    def order_key(Key):
        Row = Rows[Key]
        if Levels:
            for Index, Level in enumerate(Levels):
                if Level in Row["tags"]:
                    return (Index, Row["rank"])
            return (len(Levels), Row["rank"])
        return (0, Row["rank"])

    for Key in sorted(Rows, key=order_key):
        if len(Selected) >= Limit:
            break
        if Key in Seen:
            continue
        Selected.append(Rows[Key])
        Seen.add(Key)

    return Selected[:Limit]


def build_messages(Words):
    PayloadItems = [
        {"word": Item["word"], "translation": Item["translation"], "tags": Item["tags"]}
        for Item in Words
    ]
    Payload = json.dumps(PayloadItems, ensure_ascii=False, indent=1)
    return [
        {"role": "system", "content": SYSTEM_PROMPT},
        {"role": "user", "content": USER_PROMPT_TEMPLATE.format(payload=Payload)},
    ]


def call_api(BaseUrl, ApiKey, Model, Messages, Timeout, UseJsonMode=True):
    """调用 OpenAI 兼容的 chat/completions 接口，返回 (content, usage)。"""
    Url = BaseUrl.rstrip("/")
    if not Url.endswith("/chat/completions"):
        Url += "/chat/completions"

    Payload = {
        "model": Model,
        "temperature": 0.2,
        "messages": Messages,
    }
    if UseJsonMode:
        Payload["response_format"] = {"type": "json_object"}

    Headers = {"Content-Type": "application/json"}
    if ApiKey:
        Headers["Authorization"] = "Bearer " + ApiKey

    Request = urllib.request.Request(
        Url,
        data=json.dumps(Payload).encode("utf-8"),
        headers=Headers,
        method="POST",
    )
    try:
        with urllib.request.urlopen(Request, timeout=Timeout) as Response:
            Body = json.loads(Response.read().decode("utf-8"))
    except urllib.error.HTTPError as Error:
        Detail = Error.read().decode("utf-8", "replace")[:300]
        raise RuntimeError(f"HTTP {Error.code}: {Detail}") from None

    Choices = Body.get("choices") or []
    if not Choices:
        raise RuntimeError(f"响应缺少 choices：{str(Body)[:300]}")
    Content = (Choices[0].get("message") or {}).get("content") or ""
    return Content, Body.get("usage") or {}


def parse_json_loose(Text):
    """容错解析：剥掉 Markdown 代码块，截取最外层花括号。"""
    Clean = (Text or "").strip()
    if Clean.startswith("```"):
        First = Clean.find("{")
        Last = Clean.rfind("}")
        if First >= 0 and Last > First:
            Clean = Clean[First:Last + 1]
    try:
        return json.loads(Clean)
    except json.JSONDecodeError:
        First = Clean.find("{")
        Last = Clean.rfind("}")
        if First >= 0 and Last > First:
            return json.loads(Clean[First:Last + 1])
        raise


def strip_domain_marks(Text):
    """去掉 [计] 这类领域标注，仅用于释义偏离度比对。"""
    return re.sub(r"\[[^\]]{1,6}\]", "", Text or "")


def meaning_overlap(SourceText, SensesText):
    """返回 (输出侧覆盖率, 源释义里找不到的额外汉字数)。

    只看输出侧：AI 输出的每个汉字都应能在源释义中找到依据，用于抓幻觉。
    额外字数是重要信号——"月→月；月份"只多一个「份」属于合理补充，
    而整条义项都对不上才是可疑的编造。
    """
    Left = set(re.findall(r"[\u4e00-\u9fff]", strip_domain_marks(SourceText)))
    Right = set(re.findall(r"[\u4e00-\u9fff]", SensesText or ""))
    if not Right:
        return 0.0, 0
    if not Left:
        return 1.0, 0
    Extra = Right - Left
    return len(Left & Right) / len(Right), len(Extra)


def normalize_entry(Raw, SourceWord):
    """把 AI 返回的词条规整成本项目 DictionaryEntry 的 camelCase 结构。"""
    if not isinstance(Raw, dict):
        return None

    # 子代理偶尔把列表字段写成单个对象（examples: {en, zh}），
    # 直接遍历字典会拿到 "en"/"zh" 这类字符串键，导致整条数据被静默丢弃。
    def as_list(Value):
        if isinstance(Value, dict):
            return [Value]
        if isinstance(Value, list):
            return Value
        return []

    Senses = []
    for Sense in as_list(Raw.get("senses")):
        if not isinstance(Sense, dict):
            continue
        Translation = clean(Sense.get("translation"))
        if not Translation:
            continue
        Senses.append({
            "pos": clean(Sense.get("pos")),
            "translation": Translation,
            "definition": clean(Sense.get("definition")),
        })
    if not Senses:
        return None

    Synonyms = [clean(Item) for Item in as_list(Raw.get("synonyms")) if clean(Item)]
    Phrases = []
    for Item in as_list(Raw.get("phrases")):
        if not isinstance(Item, dict):
            continue
        Phrase = clean(Item.get("phrase"))
        Meaning = clean(Item.get("meaning"))
        if Phrase:
            Phrases.append({"phrase": Phrase, "meaning": Meaning})
    Examples = []
    for Item in as_list(Raw.get("examples")):
        if not isinstance(Item, dict):
            continue
        En = clean(Item.get("en"))
        if En:
            Examples.append({"en": En, "zh": clean(Item.get("zh"))})
    Derivatives = []
    for Item in as_list(Raw.get("derivatives")):
        if not isinstance(Item, dict):
            continue
        Word = clean(Item.get("word"))
        if Word:
            Derivatives.append({"word": Word, "meaning": clean(Item.get("meaning"))})

    return {
        "headword": clean(Raw.get("headword")) or SourceWord["word"],
        "phonetic": clean(Raw.get("phonetic")),
        "senses": Senses,
        "synonyms": Synonyms,
        "phrases": Phrases,
        "examples": Examples,
        "derivatives": Derivatives,
        "tags": SourceWord["tags"],
        "source": "base",
        "note": "",
    }


def validate_entry(Entry, SourceWord):
    """返回告警列表；空列表表示完全通过。"""
    Issues = []

    if clean(Entry.get("headword")).lower() != SourceWord["word"].lower():
        Issues.append("headword_mismatch")

    Phonetic = Entry.get("phonetic") or ""
    if not Phonetic:
        Issues.append("phonetic_missing")
    else:
        Inner = Phonetic.strip("/")
        if not (Phonetic.startswith("/") and Phonetic.endswith("/")) or not Inner:
            Issues.append("phonetic_unwrapped")
        elif any(Char in LEGACY_PHONETIC_CHARS for Char in Inner):
            Issues.append("phonetic_legacy_chars")
        elif not any(Char in Inner for Char in IPA_HINTS):
            Issues.append("phonetic_suspicious")

    if not Entry.get("senses"):
        Issues.append("senses_empty")
    for Sense in Entry.get("senses") or []:
        if not clean(Sense.get("pos")):
            Issues.append("sense_pos_missing")
            break

    if not Entry.get("synonyms"):
        Issues.append("synonyms_empty")
    if not Entry.get("phrases"):
        Issues.append("phrases_empty")
    if not Entry.get("examples"):
        Issues.append("examples_empty")
    if not Entry.get("derivatives"):
        Issues.append("derivatives_empty")

    # 例句必须真的用上这个词，允许其词形变化（不规则变化取自 ECDICT 的 exchange）
    Headword = SourceWord["word"].lower()
    Sample = " ".join((Item.get("en") or "").lower() for Item in Entry.get("examples") or [])
    if Sample:
        Forms = [Form.lower() for Form in SourceWord.get("forms") or []]
        if Headword not in Sample and not any(Form in Sample for Form in Forms):
            Issues.append("example_no_headword")

    Overlap, ExtraChars = meaning_overlap(
        SourceWord["translation"],
        "".join(Sense.get("translation") or "" for Sense in Entry.get("senses") or []),
    )
    # 允许 ≤2 个字的合理补充（如"月"→"月份"），更多则说明新增了源释义没有的义项
    if ExtraChars > 2 and Overlap < 0.6:
        Issues.append(f"meaning_drift:{Overlap:.2f}")

    return Issues


def save_output(Path, Entries, Meta, Lock):
    with Lock:
        Payload = {
            "formatVersion": 1,
            "promptVersion": PROMPT_VERSION,
            "meta": Meta,
            "entries": Entries,
        }
        Temp = Path + ".tmp"
        with open(Temp, "w", encoding="utf-8") as Handle:
            json.dump(Payload, Handle, ensure_ascii=False, indent=1)
        os.replace(Temp, Path)


def process_batch(Args, Batch, Entries, Meta, Issues, Lock, Counter):
    """处理一批词条：请求、解析、校验、入库，并刷新统计。"""
    Messages = build_messages(Batch)
    Content, Usage = None, {}
    LastError = None

    for Attempt in range(1, Args.retries + 1):
        try:
            UseJsonMode = not (LastError and "response_format" in str(LastError))
            Content, Usage = call_api(
                Args.base_url, Args.api_key, Args.model,
                Messages, Args.timeout, UseJsonMode,
            )
            break
        except Exception as Error:  # noqa: BLE001 - 线上需容错继续
            LastError = Error
            Wait = min(2 ** Attempt, 20)
            log(f"[retry {Attempt}/{Args.retries}] {Error}；{Wait}s 后重试")
            time.sleep(Wait)

    with Lock:
        Meta["requests"] += 1
        Meta["promptTokens"] += int(Usage.get("prompt_tokens") or 0)
        Meta["completionTokens"] += int(Usage.get("completion_tokens") or 0)

    if Content is None:
        with Lock:
            for Item in Batch:
                Meta["failed"].append({"word": Item["word"], "error": str(LastError)})
        Counter["done"] += len(Batch)
        return

    try:
        Parsed = parse_json_loose(Content)
        RawEntries = Parsed.get("entries") or []
    except Exception as Error:  # noqa: BLE001
        with Lock:
            for Item in Batch:
                Meta["failed"].append({"word": Item["word"], "error": f"JSON: {Error}"})
        Counter["done"] += len(Batch)
        log(f"[fail] 第 {len(Batch)} 条批次 JSON 解析失败：{Error}")
        return

    ByHeadword = {
        clean(Item.get("headword")).lower(): Item
        for Item in RawEntries if isinstance(Item, dict)
    }

    Added = 0
    for Item in Batch:
        Raw = ByHeadword.get(Item["word"].lower())
        Entry = normalize_entry(Raw, Item) if Raw else None
        if Entry is None:
            with Lock:
                Meta["failed"].append({"word": Item["word"], "error": "missing_or_invalid"})
            continue

        Found = validate_entry(Entry, Item)
        with Lock:
            Entries[Item["word"].lower()] = Entry
            for Issue in Found:
                Issues[Issue.split(":")[0]] = Issues.get(Issue.split(":")[0], 0) + 1
        Added += 1

    with Lock:
        Counter["done"] += len(Batch)
        Counter["added"] += Added
    log(f"[ok] {Counter['done']}/{Counter['total']} 已处理，本批入库 {Added}/{len(Batch)}")


def main():
    Parser = argparse.ArgumentParser(description="用 ECDICT + AI 生成基础词库")
    Parser.add_argument("--csv", default=os.path.join("tools", "ecdict.csv"))
    Parser.add_argument("--out", default=os.path.join("assets", "data", "base_dict.json"))
    Parser.add_argument("--limit", type=int, default=500, help="选取词条数")
    Parser.add_argument("--min-rank", type=int, default=1, help="词频排名下限")
    Parser.add_argument("--max-rank", type=int, default=20000, help="词频排名上限")
    Parser.add_argument("--seed", default="", help="优先包含的词，逗号分隔")
    Parser.add_argument("--include-stopwords", action="store_true", help="保留 the/a/of 等功能词")
    Parser.add_argument("--batch", type=int, default=10, help="每次请求的词条数")
    Parser.add_argument("--workers", type=int, default=4, help="并发请求数")
    Parser.add_argument("--retries", type=int, default=3)
    Parser.add_argument("--timeout", type=int, default=180)
    Parser.add_argument("--base-url", default="")
    Parser.add_argument("--api-key", default="")
    Parser.add_argument("--model", default="")
    Parser.add_argument("--dry-run", action="store_true", help="只选词并打印，不发请求")
    Args = Parser.parse_args()

    Seeds = [Item for Item in (Args.seed or "").split(",") if Item.strip()]
    Candidates = load_candidates(
        Args.csv, Args.limit, Seeds, Args.min_rank, Args.max_rank, Args.include_stopwords
    )
    if not Candidates:
        raise SystemExit("没有选出任何候选词，请检查筛选参数。")

    log(f"选定 {len(Candidates)} 个词条，提示词版本 {PROMPT_VERSION}")
    if Args.dry_run:
        for Index, Item in enumerate(Candidates, 1):
            log(f"  {Index:3d}. {Item['word']:<18} rank={Item['rank']:<7} tags={','.join(Item['tags']) or '-'}")
        log("（dry-run 结束，未调用接口）")
        return 0

    if not Args.base_url or not Args.model:
        raise SystemExit("需要 --base-url 与 --model（或从 user://settings.cfg 读取后再传入）。")

    # 断点续跑：已生成的词头直接跳过
    Entries = {}
    Meta = {
        "promptVersion": PROMPT_VERSION,
        "model": Args.model,
        "limit": Args.limit,
        "requests": 0,
        "promptTokens": 0,
        "completionTokens": 0,
        "failed": [],
        "generatedAt": time.strftime("%Y-%m-%dT%H:%M:%S"),
    }
    if os.path.exists(Args.out):
        try:
            with open(Args.out, "r", encoding="utf-8") as Handle:
                Previous = json.load(Handle)
            Entries = Previous.get("entries") or {}
            log(f"检测到已有输出，复用 {len(Entries)} 条词条")
        except (json.JSONDecodeError, OSError):
            log("已有输出无法解析，将重新生成")

    Pending = [Item for Item in Candidates if Item["word"].lower() not in Entries]
    if not Pending:
        log("所有候选词都已生成，无需再请求。")
        return 0

    Batches = [Pending[Index:Index + Args.batch] for Index in range(0, len(Pending), Args.batch)]
    Issues = {}
    Lock = threading.Lock()
    Counter = {"done": 0, "added": 0, "total": len(Pending)}

    log(f"待处理 {len(Pending)} 条，分 {len(Batches)} 批，并发 {Args.workers}")
    Started = time.time()

    with concurrent.futures.ThreadPoolExecutor(max_workers=Args.workers) as Pool:
        Futures = [
            Pool.submit(process_batch, Args, Batch, Entries, Meta, Issues, Lock, Counter)
            for Batch in Batches
        ]
        for Future in concurrent.futures.as_completed(Futures):
            Future.result()
            save_output(Args.out, Entries, Meta, Lock)

    Elapsed = time.time() - Started
    Meta["elapsedSeconds"] = round(Elapsed, 1)
    Meta["entryCount"] = len(Entries)
    Meta["validationIssues"] = Issues
    save_output(Args.out, Entries, Meta, Lock)

    TotalTokens = Meta["promptTokens"] + Meta["completionTokens"]
    log("")
    log("=" * 56)
    log(f"完成：{Meta['entryCount']} 条词条 → {Args.out}")
    log(f"请求 {Meta['requests']} 次，耗时 {Elapsed:.1f}s（{Elapsed / max(len(Batches), 1):.1f}s/批）")
    log(f"token：输入 {Meta['promptTokens']}，输出 {Meta['completionTokens']}，合计 {TotalTokens}")
    if Meta["entryCount"]:
        log(f"平均每条词条 {TotalTokens / Meta['entryCount']:.0f} token")
    if Meta["failed"]:
        log(f"失败 {len(Meta['failed'])} 条，示例：{Meta['failed'][:3]}")
    if Issues:
        log("校验告警分布：")
        for Key, Value in sorted(Issues.items(), key=lambda Pair: -Pair[1]):
            log(f"  {Key:<26} {Value}")
    log("=" * 56)
    return 0


if __name__ == "__main__":
    sys.exit(main())
