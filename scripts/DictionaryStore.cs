using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

public partial class DictionaryStore : Node
{
	// ==================== 本地词典存储 ====================
	// 查询结果会写入 user://dictionary.json，下次查询同一内容时直接读取。
	// 词条统一存放在 Entries（全局词条池），Dictionaries 只记录每本词典的单词目录。
	// 学习进度由 LearningManager 单独保存，因此更换、删除词典都不会丢失已学单词。

	// 本地词典文件路径。
	private const string StorePath = "user://dictionary.json";
	// 当前数据格式版本：2 起支持多词典；3 起以基础词库为唯一基准重建词池。
	private const int FormatVersion = 3;

	// 词条表，以小写 headword 为键。
	public Dictionary<string, DictionaryEntry> Entries { get; private set; } = new();
	// 查询缓存：“方向:查询词”到小写词头列表的映射。
	public Dictionary<string, List<string>> Queries { get; private set; } = new();

	// 全部已导入的词典。
	public List<DictionaryRecord> Dictionaries { get; private set; } = new();
	// 当前正在学习的词典 Id。
	public string ActiveDictionaryId { get; private set; } = string.Empty;

	// 是否已创建内置「考试大纲词汇」词典。
	public bool BaseDictionaryInitialized { get; private set; }
	// 是否已把旧官方六级词表并入 CET-6 标签词表。
	public bool OfficialCet6Merged { get; private set; }
	// 内置基础词库的全部词头，按载入顺序排列。
	private readonly List<string> BaseHeadwords = new();
	// 基础词库的考试标签到词头列表的映射，用于生成分册词典。
	private readonly Dictionary<string, List<string>> BaseTagWords = new(StringComparer.OrdinalIgnoreCase);
	// 预设的分册顺序与显示名称。
	private static readonly (string Code, string Name)[] BaseTagCatalogs =
	{
		("zk", "中考大纲词汇"),
		("gk", "高考大纲词汇"),
		("cet4", "CET-4 大纲词汇"),
		("cet6", "CET-6 大纲词汇"),
		("ky", "考研大纲词汇"),
		("toefl", "托福大纲词汇"),
		("ielts", "雅思大纲词汇"),
		("gre", "GRE 大纲词汇"),
	};
	// 基础词库标记：写入 DictionaryRecord.SourceFile，用于识别预置词典。
	private const string BaseDictionaryMarker = "res://assets/data/base_dict.json";

	// 当前正在学习的词典；没有词典时为 null。
	public DictionaryRecord ActiveDictionary => FindDictionary(ActiveDictionaryId)
		?? (Dictionaries.Count > 0 ? Dictionaries[0] : null);

	// 默认的「我的词典」：不可删除，星标单词统一加入这里。
	public DictionaryRecord DefaultDictionary
	{
		get
		{
			foreach (var Record in Dictionaries)
			{
				if (Record != null && Record.IsDefault)
					return Record;
			}
			return null;
		}
	}

	// 当前词典的单词目录，学习页按这份列表取词。
	public List<string> LearningWords => ActiveDictionary?.Words ?? EmptyWords;

	// 空词表：没有词典时返回的只读占位列表。
	private static readonly List<string> EmptyWords = new();

	public override void _Ready()
	{
		LoadStore();
	}

	public void LoadStore()
	{
		Entries = new Dictionary<string, DictionaryEntry>();
		Queries = new Dictionary<string, List<string>>();
		Dictionaries = new List<DictionaryRecord>();
		ActiveDictionaryId = string.Empty;
		BaseDictionaryInitialized = false;
		OfficialCet6Merged = false;
		BaseHeadwords.Clear();
		BaseTagWords.Clear();

		if (!FileAccess.FileExists(StorePath))
		{
			EnsureDefaultDictionary();
			return;
		}

		using var File = FileAccess.Open(StorePath, FileAccess.ModeFlags.Read);
		if (File == null)
			return;

		try
		{
			var Data = JsonSerializer.Deserialize<DictionaryData>(File.GetAsText(), JsonDefaults.Options);
			if (Data == null)
				return;
			Entries = Data.Entries ?? new Dictionary<string, DictionaryEntry>();
			Queries = Data.Queries ?? new Dictionary<string, List<string>>();
			Dictionaries = NormalizeDictionaries(Data.Dictionaries);
			ActiveDictionaryId = Data.ActiveDictionaryId ?? string.Empty;
			BaseDictionaryInitialized = Data.BaseDictionaryInitialized;
			OfficialCet6Merged = Data.OfficialCet6Merged;

			// 旧版本没有多词典数据：把原词表迁移成一本默认词典。
			if (Data.FormatVersion < 2)
				MigrateLegacyWords(Data.Words);

			// 3 起以基础词库为唯一基准：清空旧词条、旧词典与学习进度，
			// 只把旧「六级大纲词汇」保留为归档词表。
			if (Data.FormatVersion < FormatVersion)
			{
				RebuildPoolForBase();
				EnsureDefaultDictionary();
				SaveStore();
				return;
			}

			if (FindDictionary(ActiveDictionaryId) == null)
				ActiveDictionaryId = Dictionaries.Count > 0 ? Dictionaries[0].Id : string.Empty;

			EnsureDefaultDictionary();
			MarkOfflineEntries();
		}
		catch (JsonException Exception)
		{
			GD.PushWarning($"读取本地词典失败：{Exception.Message}");
		}
	}

	// 把旧版离线词库缓存的词条补上来源标记：考试标签目前只有 ECDICT 会带。
	private void MarkOfflineEntries()
	{
		foreach (var Pair in Entries)
		{
			var Entry = Pair.Value;
			if (Entry == null || !string.IsNullOrEmpty(Entry.Source))
				continue;
			if (Entry.Tags != null && Entry.Tags.Count > 0)
				Entry.Source = "ecdict";
		}
	}

	// 把旧版单一词表迁移成一本名为「我的词典」的词典。
	private void MigrateLegacyWords(List<string> LegacyWords)
	{
		var Words = NormalizeWordList(LegacyWords);
		if (Words.Count == 0 && Entries.Count > 0)
		{
			foreach (var Pair in Entries)
			{
				var Headword = (Pair.Value?.Headword ?? Pair.Key).Trim();
				if (Headword.Length > 0 && !ContainsWord(Words, Headword))
					Words.Add(Headword);
			}
		}

		var Record = new DictionaryRecord
		{
			Id = NewId(),
			Name = "我的词典",
			Words = Words,
			CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			IsDefault = true,
		};
		Dictionaries.Add(Record);
		ActiveDictionaryId = Record.Id;
	}

	// 以基础词库为唯一基准重建词池：清空词条、查询缓存、词典与学习进度。
	// 旧的「六级大纲词汇」保留为归档词表，其他词典全部移除。
	private void RebuildPoolForBase()
	{
		Entries = new Dictionary<string, DictionaryEntry>();
		Queries = new Dictionary<string, List<string>>();

		DictionaryRecord Archive = null;
		foreach (var Record in Dictionaries)
		{
			if (Record == null)
				continue;
			if ((Record.Name ?? string.Empty).Contains("六级", StringComparison.Ordinal))
			{
				Archive = Record;
				break;
			}
		}

		Dictionaries = new List<DictionaryRecord>();
		if (Archive != null)
		{
			Archive.Name = "六级大纲词汇（归档）";
			Archive.IsDefault = false;
			Dictionaries.Add(Archive);
		}

		ActiveDictionaryId = string.Empty;
		BaseDictionaryInitialized = false;

		// 学习进度一并清空，避免旧词库的已学记录继续影响新词池。
		using var LearningFile = FileAccess.Open("user://learning.json", FileAccess.ModeFlags.Write);
		if (LearningFile != null)
			LearningFile.StoreString("{\"words\": []}");
	}

	// 确保「我的词典」始终存在：它是默认词典，不可删除。
	private void EnsureDefaultDictionary()
	{
		foreach (var Record in Dictionaries)
		{
			if (Record != null && Record.IsDefault)
				return;
		}

		// 旧数据里已有同名词典时，直接标记为默认，避免出现两本「我的词典」。
		foreach (var Record in Dictionaries)
		{
			if (Record != null && string.Equals(Record.Name, "我的词典", StringComparison.Ordinal))
			{
				Record.IsDefault = true;
				SaveStore();
				return;
			}
		}

		var DefaultRecord = new DictionaryRecord
		{
			Id = NewId(),
			Name = MakeUniqueName("我的词典", null),
			CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			IsDefault = true,
		};
		Dictionaries.Insert(0, DefaultRecord);
		if (string.IsNullOrEmpty(ActiveDictionaryId))
			ActiveDictionaryId = DefaultRecord.Id;
		SaveStore();
	}

	// ==================== 内置基础词库 ====================

	// 把内置基础词库合并进词条池：用户已有的词条保留，基础库只补空缺与缺失的考试标签。
	// 合并后的基础词条以 source=base 标记，保存时默认不写入用户文件。
	public void MergeBaseEntries(IEnumerable<DictionaryEntry> BaseEntries)
	{
		BaseHeadwords.Clear();
		BaseTagWords.Clear();
		if (BaseEntries == null)
			return;

		foreach (var BaseEntry in BaseEntries)
		{
			if (BaseEntry == null)
				continue;
			var Headword = (BaseEntry.Headword ?? string.Empty).Trim();
			var Key = Headword.ToLowerInvariant();
			if (Key.Length == 0)
				continue;
			BaseHeadwords.Add(Headword);

			foreach (var Code in BaseEntry.Tags ?? new List<string>())
			{
				if (string.IsNullOrWhiteSpace(Code))
					continue;
				if (!BaseTagWords.TryGetValue(Code, out var TagWords))
				{
					TagWords = new List<string>();
					BaseTagWords[Code] = TagWords;
				}
				TagWords.Add(Headword);
			}

			if (!Entries.TryGetValue(Key, out var Existing))
			{
				BaseEntry.Source = "base";
				Entries[Key] = BaseEntry;
				continue;
			}

			// 已有词条优先；只补缺失的考试标签，不覆盖音标、释义等用户/AI 数据。
			if ((Existing.Tags?.Count ?? 0) == 0 && BaseEntry.Tags != null && BaseEntry.Tags.Count > 0)
				Existing.Tags = new List<string>(BaseEntry.Tags);
		}
	}

	// 首次启动时创建内置词典：一本「考试大纲词汇」合集，加按考试标签拆分的分册。
	// 词典被用户删除后不会再次创建。
	public void EnsureBaseDictionaries()
	{
		if (BaseDictionaryInitialized || BaseHeadwords.Count == 0)
			return;

		var BaseRecord = EnsureDictionary(BaseDictionaryMarker, "考试大纲词汇", BaseHeadwords);
		foreach (var (Code, Name) in BaseTagCatalogs)
		{
			if (!BaseTagWords.TryGetValue(Code, out var Words) || Words.Count == 0)
				continue;
			EnsureDictionary("base_tag:" + Code, Name, Words);
		}

		BaseDictionaryInitialized = true;

		// 当前词典没有词时，默认切到合集，方便直接开始学习。
		var Active = ActiveDictionary;
		if (Active == null || Active.Words.Count == 0)
			ActiveDictionaryId = BaseRecord.Id;

		SaveStore();
	}

	// 按来源标记确保词典存在；已存在则直接返回，避免重复创建。
	private DictionaryRecord EnsureDictionary(string Marker, string Name, List<string> Words)
	{
		foreach (var Record in Dictionaries)
		{
			if (Record != null && string.Equals(Record.SourceFile, Marker, StringComparison.Ordinal))
				return Record;
		}

		var NewRecord = new DictionaryRecord
		{
			Id = NewId(),
			Name = MakeUniqueName(Name, null),
			Words = new List<string>(Words),
			CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			SourceFile = Marker,
		};
		Dictionaries.Add(NewRecord);
		return NewRecord;
	}

	// ==================== 六级词表合并 ====================

	// 把旧官方六级词表并入 CET-6 标签词表：旧表词排在前面，新表独有的词另存为待核对清单。
	// 只在首次执行，避免重复处理或重建被用户删除的清单。
	public bool MergeOfficialCet6()
	{
		if (OfficialCet6Merged)
			return false;

		var Archive = FindOfficialCet6Archive();
		var Cet6 = FindDictionaryBySourceFile("base_tag:cet6");
		if (Archive == null || Cet6 == null || Archive.Words.Count == 0)
		{
			OfficialCet6Merged = true;
			SaveStore();
			return false;
		}

		// 官方词表优先：先完整保留旧表，再追加新表独有的词。
		var Merged = new List<string>();
		var MergedSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var Raw in Archive.Words)
		{
			var Word = (Raw ?? string.Empty).Trim();
			if (Word.Length > 0 && MergedSeen.Add(Word))
				Merged.Add(Word);
		}

		var Extra = new List<string>();
		foreach (var Raw in Cet6.Words)
		{
			var Word = (Raw ?? string.Empty).Trim();
			if (Word.Length == 0 || !MergedSeen.Add(Word))
				continue;
			Merged.Add(Word);
			Extra.Add(Word);
		}

		Cet6.Words = Merged;
		if (Extra.Count > 0)
			EnsureDictionary("base_tag:cet6_extra", "CET-6 新增词（待核对）", Extra);

		OfficialCet6Merged = true;
		SaveStore();
		return true;
	}

	// 按来源标记查找词典。
	public DictionaryRecord FindDictionaryBySourceFile(string Marker)
	{
		foreach (var Record in Dictionaries)
		{
			if (Record != null && string.Equals(Record.SourceFile, Marker, StringComparison.Ordinal))
				return Record;
		}
		return null;
	}

	// 识别旧版导入的官方六级词表：来源文件名或名称带「六级」，且不是内置分册。
	private DictionaryRecord FindOfficialCet6Archive()
	{
		foreach (var Record in Dictionaries)
		{
			if (Record == null)
				continue;
			var Source = Record.SourceFile ?? string.Empty;
			if (Source.Contains("cet_wordlist", StringComparison.OrdinalIgnoreCase))
				return Record;
			if ((Record.Name ?? string.Empty).Contains("六级", StringComparison.Ordinal)
				&& !Source.StartsWith("base_tag:", StringComparison.Ordinal))
				return Record;
		}
		return null;
	}

	// 为词典词表里缺少词条内容的单词补上离线数据（基础词库 → 全量 ECDICT）。
	// 用于旧官方词表中不在基础词库里的词。
	public int FillMissingEntries(DictionaryRecord Record, DictionarySources Sources)
	{
		if (Record == null || Sources == null)
			return 0;

		var Added = 0;
		foreach (var Raw in Record.Words)
		{
			var Headword = (Raw ?? string.Empty).Trim();
			var Key = Headword.ToLowerInvariant();
			if (Key.Length == 0 || Entries.ContainsKey(Key))
				continue;

			var Hit = Sources.LookupAny(Headword);
			if (Hit == null)
				continue;

			Entries[Key] = Hit;
			Added++;
		}

		if (Added > 0)
			SaveStore();
		return Added;
	}

	public void SaveStore()
	{
		using var File = FileAccess.Open(StorePath, FileAccess.ModeFlags.Write);
		if (File == null)
		{
			GD.PushWarning("无法写入本地词典文件。");
			return;
		}

		// 内置基础词条不写入用户文件：它们随包发布，下次启动会重新合并。
		// 例外：被更新过（UpdatedAt>0）或带注释的基础词条已经变成用户数据，需要保存。
		var PersistEntries = new Dictionary<string, DictionaryEntry>(Entries.Count);
		foreach (var Pair in Entries)
		{
			var Entry = Pair.Value;
			if (Entry != null
				&& string.Equals(Entry.Source, "base", StringComparison.OrdinalIgnoreCase)
				&& Entry.UpdatedAt == 0
				&& string.IsNullOrEmpty(Entry.Note))
				continue;
			PersistEntries[Pair.Key] = Pair.Value;
		}

		var Data = new DictionaryData
		{
			FormatVersion = FormatVersion,
			Entries = PersistEntries,
			Queries = Queries,
			Words = LearningWords,
			Dictionaries = Dictionaries,
			ActiveDictionaryId = ActiveDictionaryId,
			BaseDictionaryInitialized = BaseDictionaryInitialized,
			OfficialCet6Merged = OfficialCet6Merged,
		};
		File.StoreString(JsonSerializer.Serialize(Data, JsonDefaults.Options));
	}

	public string MakeQueryKey(string Query, string Direction)
	{
		return Direction + ":" + Query.Trim().ToLowerInvariant();
	}

	public List<DictionaryEntry> Lookup(string Query, string Direction)
	{
		var Result = new List<DictionaryEntry>();
		var QueryKey = MakeQueryKey(Query, Direction);

		if (Queries.TryGetValue(QueryKey, out var Headwords))
		{
			foreach (var Headword in Headwords)
			{
				if (Entries.TryGetValue(Headword, out var Entry))
					Result.Add(Entry);
			}
			if (Result.Count > 0)
				return Result;
		}

		// 中文查询产生的英文词条，也可以被英文查询直接命中。
		var Normalized = Query.Trim().ToLowerInvariant();
		if (Entries.TryGetValue(Normalized, out var DirectEntry))
			Result.Add(DirectEntry);
		return Result;
	}

	public void StoreResults(string Query, string Direction, List<DictionaryEntry> NewEntries)
	{
		var Headwords = new List<string>();
		foreach (var EntryValue in NewEntries)
		{
			if (EntryValue == null)
				continue;
			var Headword = (EntryValue.Headword ?? string.Empty).Trim();
			if (Headword.Length == 0)
				continue;

			var EntryKey = Headword.ToLowerInvariant();
			Entries[EntryKey] = EntryValue;
			Headwords.Add(EntryKey);
		}

		if (Headwords.Count == 0)
			return;
		Queries[MakeQueryKey(Query, Direction)] = Headwords;
		SaveStore();
	}

	public bool HasWord(string Headword)
	{
		return Entries.ContainsKey(Headword.Trim().ToLowerInvariant());
	}

	// 把 AI 补全的内容合并进现有词条：只填充空栏目与空的英文释义，不覆盖已有数据。
	public bool ApplyCompletion(string Headword, DictionaryEntry Completion)
	{
		return MergeCompletion(Headword, Completion, true);
	}

	// 用内置基础词库补全现有词条：同样只填空栏目，但不做任何覆盖，也不标记为 AI 数据。
	// 用于「先查本地词库、查不到才调 AI」这条路径，避免为本就能离线补全的词条花 token。
	public bool ApplyBaseCompletion(string Headword, DictionaryEntry Completion)
	{
		return MergeCompletion(Headword, Completion, false);
	}

	// 用基础词库校正缓存里的旧式音标，返回被修正的条数。
	// 缓存优先于基础词库，旧数据会一直挡住新数据；只改明显非 IPA 的音标，
	// 释义、例句与用户手动编辑过的词条（source=user）保持原样。
	public int NormalizePhonetics(DictionarySources Sources)
	{
		if (Sources == null || (!Sources.IsOfflineAvailable && !Sources.IsFallbackAvailable))
			return 0;

		var Fixed = 0;
		foreach (var Entry in Entries.Values)
		{
			if (Entry == null || string.Equals(Entry.Source, "user", StringComparison.OrdinalIgnoreCase))
				continue;
			if (!DictionarySources.IsLegacyPhonetic(Entry.Phonetic))
				continue;

			var Hit = Sources.LookupAny(Entry.Headword);
			if (Hit == null)
				continue;

			var Normalized = (Hit.Phonetic ?? string.Empty).Trim();
			if (Normalized.Length == 0 || DictionarySources.IsLegacyPhonetic(Normalized))
				continue;

			Entry.Phonetic = Normalized;
			Fixed++;
		}

		if (Fixed > 0)
			SaveStore();
		return Fixed;
	}

	private bool MergeCompletion(string Headword, DictionaryEntry Completion, bool AllowOverwrite)
	{
		if (Completion == null || string.IsNullOrWhiteSpace(Headword))
			return false;
		var Key = Headword.Trim().ToLowerInvariant();
		if (!Entries.TryGetValue(Key, out var Entry) || Entry == null)
			return false;

		var Changed = false;

		// 基础词库与旧离线词库的音标与释义可能存在偏差：AI 补全时以 AI 结果为准并覆盖。
		// 用户手动编辑过的词条（source=user）保留原内容。基础词库补全一律不覆盖。
		var Authoritative = AllowOverwrite
			&& (string.Equals(Entry.Source, "base", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Entry.Source, "ecdict", StringComparison.OrdinalIgnoreCase));

		// 旧式 ASCII 音标（如 'flɒ:lis）按无效数据处理，允许被 AI 结果替换。
		if (Authoritative
			|| string.IsNullOrWhiteSpace(Entry.Phonetic)
			|| DictionarySources.IsLegacyPhonetic(Entry.Phonetic))
		{
			var Phonetic = (Completion.Phonetic ?? string.Empty).Trim();
			if (Phonetic.Length > 0 && !string.Equals(Entry.Phonetic, Phonetic, StringComparison.Ordinal))
			{
				Entry.Phonetic = Phonetic;
				Changed = true;
			}
		}

		if ((Authoritative || Entry.Senses == null || Entry.Senses.Count == 0)
			&& Completion.Senses != null && Completion.Senses.Count > 0)
		{
			Entry.Senses = Completion.Senses;
			Changed = true;
		}

		if ((Entry.Synonyms == null || Entry.Synonyms.Count == 0)
			&& Completion.Synonyms != null && Completion.Synonyms.Count > 0)
		{
			Entry.Synonyms = Completion.Synonyms;
			Changed = true;
		}

		if ((Entry.Phrases == null || Entry.Phrases.Count == 0)
			&& Completion.Phrases != null && Completion.Phrases.Count > 0)
		{
			Entry.Phrases = Completion.Phrases;
			Changed = true;
		}

		if ((Entry.Examples == null || Entry.Examples.Count == 0)
			&& Completion.Examples != null && Completion.Examples.Count > 0)
		{
			Entry.Examples = Completion.Examples;
			Changed = true;
		}

		if ((Entry.Derivatives == null || Entry.Derivatives.Count == 0)
			&& Completion.Derivatives != null && Completion.Derivatives.Count > 0)
		{
			Entry.Derivatives = Completion.Derivatives;
			Changed = true;
		}

		// 英文释义：只为原本为空的义项补上，优先匹配相同词性。
		if (Entry.Senses != null && Completion.Senses != null)
		{
			foreach (var Sense in Entry.Senses)
			{
				if (Sense == null || !string.IsNullOrWhiteSpace(Sense.Definition))
					continue;
				var Definition = FindDefinition(Completion.Senses, Sense.Pos);
				if (Definition.Length == 0)
					continue;
				Sense.Definition = Definition;
				Changed = true;
			}
		}

		if (Changed)
		{
			// 校验完成后标记为 AI 数据，避免补全按钮常驻。
			if (Authoritative)
				Entry.Source = "ai";
			// 基础词库补全后标记来源，既与其他离线数据一致，也保留后续 AI 校对入口。
			else if (string.IsNullOrWhiteSpace(Entry.Source))
				Entry.Source = "base";
			// 记录本次更新时刻，供「更新」对话框展示。
			Entry.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			SaveStore();
		}
		return Changed;
	}

	// 在 AI 返回的义项里查找英文释义：优先相同词性，否则取第一条非空释义。
	private static string FindDefinition(List<DictionarySense> Senses, string Pos)
	{
		var Fallback = string.Empty;
		foreach (var Sense in Senses)
		{
			if (Sense == null || string.IsNullOrWhiteSpace(Sense.Definition))
				continue;
			if (Fallback.Length == 0)
				Fallback = Sense.Definition.Trim();
			if (!string.IsNullOrWhiteSpace(Pos)
				&& string.Equals((Sense.Pos ?? string.Empty).Trim(), Pos.Trim(), StringComparison.OrdinalIgnoreCase))
				return Sense.Definition.Trim();
		}
		return Fallback;
	}

	// ==================== 词典管理 ====================

	public DictionaryRecord FindDictionary(string Id)
	{
		foreach (var Record in Dictionaries)
		{
			if (Record != null && Record.Id == Id)
				return Record;
		}
		return null;
	}

	public bool SetActiveDictionary(string Id)
	{
		if (FindDictionary(Id) == null)
			return false;
		if (ActiveDictionaryId == Id)
			return true;
		ActiveDictionaryId = Id;
		SaveStore();
		return true;
	}

	public bool RenameDictionary(string Id, string NewName)
	{
		var Record = FindDictionary(Id);
		if (Record == null)
			return false;

		var Clean = (NewName ?? string.Empty).Trim();
		if (Clean.Length == 0)
			return false;

		Record.Name = MakeUniqueName(Clean, Id);
		SaveStore();
		return true;
	}

	public bool DeleteDictionary(string Id)
	{
		var Record = FindDictionary(Id);
		if (Record == null)
			return false;
		// 「我的词典」作为默认词典不允许删除。
		if (Record.IsDefault)
			return false;

		Dictionaries.Remove(Record);
		if (ActiveDictionaryId == Id)
			ActiveDictionaryId = Dictionaries.Count > 0 ? Dictionaries[0].Id : string.Empty;
		SaveStore();
		return true;
	}

	// 统计一本词典里已学（未复习或已熟记）和总词数，用于学习进度展示。
	public void GetProgress(string Id, Func<string, bool> IsLearned, out int Learned, out int Total)
	{
		Learned = 0;
		Total = 0;
		var Record = FindDictionary(Id);
		if (Record == null)
			return;

		foreach (var Headword in Record.Words)
		{
			Total++;
			if (IsLearned != null && IsLearned(Headword))
				Learned++;
		}
	}

	// ==================== 词典导入 ====================

	public static bool TryParseImport(string Text, out List<DictionaryEntry> Entries, out string ErrorMessage)
	{
		Entries = new List<DictionaryEntry>();
		ErrorMessage = string.Empty;

		if (string.IsNullOrWhiteSpace(Text))
		{
			ErrorMessage = "文件内容为空。";
			return false;
		}

		// 从文件解析出的原始词条列表，解析失败时保持为 null。
		List<DictionaryEntry> RawEntries = null;
		try
		{
			using var Document = JsonDocument.Parse(Text);
			var Root = Document.RootElement;

			if (Root.ValueKind == JsonValueKind.Array)
			{
				RawEntries = Root.Deserialize<List<DictionaryEntry>>(JsonDefaults.Options);
			}
			else if (Root.ValueKind == JsonValueKind.Object)
			{
				if (Root.TryGetProperty("entries", out var EntriesElement))
				{
					if (EntriesElement.ValueKind == JsonValueKind.Array)
					{
						RawEntries = EntriesElement.Deserialize<List<DictionaryEntry>>(JsonDefaults.Options);
					}
					else if (EntriesElement.ValueKind == JsonValueKind.Object)
					{
						var EntryMap = EntriesElement.Deserialize<Dictionary<string, DictionaryEntry>>(JsonDefaults.Options);
						if (EntryMap != null)
							RawEntries = new List<DictionaryEntry>(EntryMap.Values);
					}
				}
				else if (Root.TryGetProperty("headword", out _))
				{
					var SingleEntry = Root.Deserialize<DictionaryEntry>(JsonDefaults.Options);
					if (SingleEntry != null)
						RawEntries = new List<DictionaryEntry> { SingleEntry };
				}
			}
		}
		catch (JsonException Exception)
		{
			ErrorMessage = "JSON 解析失败：" + Exception.Message;
			return false;
		}

		if (RawEntries == null)
		{
			ErrorMessage = "未找到 entries 数组或词条列表。";
			return false;
		}

		// 因缺少词头或释义而被跳过的条目数。
		var Skipped = 0;
		foreach (var RawEntry in RawEntries)
		{
			var Entry = NormalizeImportEntry(RawEntry);
			if (Entry == null)
			{
				Skipped++;
				continue;
			}
			Entries.Add(Entry);
		}

		if (Entries.Count == 0)
		{
			ErrorMessage = Skipped > 0
				? $"找到 {Skipped} 条数据，但都缺少 headword 或中文释义。"
				: "文件中没有词条。";
			return false;
		}

		return true;
	}

	// 把一批词条导入为一本新词典，并切换为当前词典。
	public DictionaryRecord ImportEntries(
		List<DictionaryEntry> NewEntries,
		string DictionaryName,
		string SourceFile,
		out int UpdatedCount,
		out int SkippedCount)
	{
		UpdatedCount = 0;
		SkippedCount = 0;

		var Words = new List<string>();
		if (NewEntries == null)
			return null;

		foreach (var RawEntry in NewEntries)
		{
			var Entry = NormalizeImportEntry(RawEntry);
			if (Entry == null)
			{
				SkippedCount++;
				continue;
			}

			var EntryKey = Entry.Headword.ToLowerInvariant();
			if (Entries.ContainsKey(EntryKey))
				UpdatedCount++;
			Entries[EntryKey] = Entry;

			if (!ContainsWord(Words, Entry.Headword))
				Words.Add(Entry.Headword);
		}

		if (Words.Count == 0)
			return null;

		var Record = new DictionaryRecord
		{
			Id = NewId(),
			Name = MakeUniqueName(DictionaryName, null),
			Words = Words,
			CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			SourceFile = (SourceFile ?? string.Empty).Trim(),
		};
		Dictionaries.Add(Record);
		ActiveDictionaryId = Record.Id;
		SaveStore();
		return Record;
	}

	// 供「加入学习」使用：把词库里已有的单词追加到当前词典词表末尾。
	// 供「星标」使用：把词库里已有的单词追加到默认的「我的词典」末尾。
	public bool EnsureLearningWord(string Headword)
	{
		if (!HasWord(Headword))
			return false;

		var Clean = Headword.Trim();
		var Key = Clean.ToLowerInvariant();
		var Display = Entries.TryGetValue(Key, out var Entry) && Entry != null
			? (Entry.Headword ?? string.Empty).Trim()
			: Clean;
		if (Display.Length == 0)
			Display = Clean;

		var Record = DefaultDictionary;
		if (Record == null)
		{
			// 默认词典缺失时补建一本，保证星标始终有落点。
			Record = new DictionaryRecord
			{
				Id = NewId(),
				Name = MakeUniqueName("我的词典", null),
				CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
				IsDefault = true,
			};
			Dictionaries.Insert(0, Record);
			if (string.IsNullOrEmpty(ActiveDictionaryId))
				ActiveDictionaryId = Record.Id;
		}

		if (ContainsWord(Record.Words, Display))
			return false;
		Record.Words.Add(Display);
		SaveStore();
		return true;
	}

	// 单词是否已加入默认的「我的词典」（星标状态）。
	public bool IsInDefaultDictionary(string Headword)
	{
		var Record = DefaultDictionary;
		return Record != null && ContainsWord(Record.Words, (Headword ?? string.Empty).Trim());
	}

	private static bool ContainsWord(List<string> Words, string Headword)
	{
		foreach (var Existing in Words)
		{
			if (string.Equals(Existing, Headword, StringComparison.OrdinalIgnoreCase))
				return true;
		}
		return false;
	}

	// 生成不与现有词典重名的名称；ExcludeId 用于重命名自己时跳过自身。
	private string MakeUniqueName(string BaseName, string ExcludeId)
	{
		var Clean = (BaseName ?? string.Empty).Trim();
		if (Clean.Length == 0)
			Clean = "未命名词典";

		var Candidate = Clean;
		var Suffix = 2;
		while (HasDictionaryName(Candidate, ExcludeId))
		{
			Candidate = $"{Clean} ({Suffix})";
			Suffix++;
		}
		return Candidate;
	}

	private bool HasDictionaryName(string Name, string ExcludeId)
	{
		foreach (var Record in Dictionaries)
		{
			if (Record == null || Record.Id == ExcludeId)
				continue;
			if (string.Equals((Record.Name ?? string.Empty).Trim(), Name, StringComparison.OrdinalIgnoreCase))
				return true;
		}
		return false;
	}

	private static List<DictionaryRecord> NormalizeDictionaries(List<DictionaryRecord> Raw)
	{
		var Result = new List<DictionaryRecord>();
		var SeenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (var Record in Raw ?? new List<DictionaryRecord>())
		{
			if (Record == null)
				continue;

			var Id = (Record.Id ?? string.Empty).Trim();
			if (Id.Length == 0 || !SeenIds.Add(Id))
				Id = NewId();
			SeenIds.Add(Id);

			var Name = (Record.Name ?? string.Empty).Trim();
			if (Name.Length == 0)
				Name = "未命名词典";

			Result.Add(new DictionaryRecord
			{
				Id = Id,
				Name = Name,
				Words = NormalizeWordList(Record.Words),
				CreatedAt = Record.CreatedAt,
				SourceFile = Record.SourceFile ?? string.Empty,
			});
		}
		return Result;
	}

	private static string NewId()
	{
		return Guid.NewGuid().ToString("N");
	}

	private static List<string> NormalizeWordList(List<string> Raw)
	{
		var Result = new List<string>();
		var Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var Item in Raw ?? new List<string>())
		{
			var Clean = (Item ?? string.Empty).Trim();
			if (Clean.Length > 0 && Seen.Add(Clean))
				Result.Add(Clean);
		}
		return Result;
	}

	private static DictionaryEntry NormalizeImportEntry(DictionaryEntry Raw)
	{
		if (Raw == null)
			return null;

		var Headword = (Raw.Headword ?? string.Empty).Trim();
		if (Headword.Length == 0)
			return null;

		var Senses = new List<DictionarySense>();
		foreach (var Sense in Raw.Senses ?? new List<DictionarySense>())
		{
			if (Sense == null)
				continue;
			var Translation = (Sense.Translation ?? string.Empty).Trim();
			if (Translation.Length == 0)
				continue;
			Senses.Add(new DictionarySense
			{
				Pos = (Sense.Pos ?? string.Empty).Trim(),
				Translation = Translation,
				Definition = (Sense.Definition ?? string.Empty).Trim(),
			});
		}
		if (Senses.Count == 0)
			return null;

		var Synonyms = new List<string>();
		foreach (var Synonym in Raw.Synonyms ?? new List<string>())
		{
			var Text = (Synonym ?? string.Empty).Trim();
			if (Text.Length > 0)
				Synonyms.Add(Text);
		}

		var Phrases = new List<DictionaryPhrase>();
		foreach (var PhraseValue in Raw.Phrases ?? new List<DictionaryPhrase>())
		{
			if (PhraseValue == null)
				continue;
			var PhraseText = (PhraseValue.Phrase ?? string.Empty).Trim();
			var Meaning = (PhraseValue.Meaning ?? string.Empty).Trim();
			if (PhraseText.Length == 0 && Meaning.Length == 0)
				continue;
			Phrases.Add(new DictionaryPhrase { Phrase = PhraseText, Meaning = Meaning });
		}

		var Examples = new List<DictionaryExample>();
		foreach (var ExampleValue in Raw.Examples ?? new List<DictionaryExample>())
		{
			if (ExampleValue == null)
				continue;
			var En = (ExampleValue.En ?? string.Empty).Trim();
			var Zh = (ExampleValue.Zh ?? string.Empty).Trim();
			if (En.Length == 0 && Zh.Length == 0)
				continue;
			Examples.Add(new DictionaryExample { En = En, Zh = Zh });
		}

		var Derivatives = new List<DictionaryDerivative>();
		foreach (var DerivativeValue in Raw.Derivatives ?? new List<DictionaryDerivative>())
		{
			if (DerivativeValue == null)
				continue;
			var Word = (DerivativeValue.Word ?? string.Empty).Trim();
			var Meaning = (DerivativeValue.Meaning ?? string.Empty).Trim();
			if (Word.Length == 0 && Meaning.Length == 0)
				continue;
			Derivatives.Add(new DictionaryDerivative { Word = Word, Meaning = Meaning });
		}

		return new DictionaryEntry
		{
			Headword = Headword,
			Phonetic = (Raw.Phonetic ?? string.Empty).Trim(),
			Senses = Senses,
			Synonyms = Synonyms,
			Phrases = Phrases,
			Examples = Examples,
			Derivatives = Derivatives,
			Note = (Raw.Note ?? string.Empty).Trim(),
		};
	}
}
