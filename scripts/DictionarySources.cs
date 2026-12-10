using System;
using System.Collections.Generic;
using Godot;

// 词典来源管理：启动时加载内置基础词库，并准备全量 ECDICT 兜底词库。
// 查询顺序：本地词条池（含已合并的基础词条）→ 全量 ECDICT → AI。
// 基础词库是随包发布的只读 JSON（res://assets/data/base_dict.json）；
// 全量词库是只读 SQLite（res://assets/data/ecdict.db），首次运行释放到 user://。
public partial class DictionarySources : Node
{
	private const string BasePath = "res://assets/data/base_dict.json";
	private const string EcdictBundledPath = "res://assets/data/ecdict.db";
	private const string EcdictExtractedPath = "user://ecdict.db";

	// 当前可用的基础词库来源，null 表示未启用。
	public IDictionarySource OfflineSource { get; private set; }
	// 全量 ECDICT 兜底来源，null 表示未启用。
	public EcdictSource FallbackSource { get; private set; }

	public bool IsOfflineAvailable => OfflineSource != null;
	public bool IsFallbackAvailable => FallbackSource != null;
	// 已载入的基础词条数，供状态栏与日志展示。
	public int OfflineEntryCount => OfflineSource is BaseDictionarySource Source ? Source.Count : 0;
	// 全量兜底词条数。
	public int FallbackEntryCount => FallbackSource?.Count ?? 0;

	public override void _Ready()
	{
		LoadBaseDictionary();
		LoadFallbackDictionary();
		MergeOfficialCet6();
		NormalizeStoredPhonetics();
	}

	// 把旧官方六级词表并入 CET-6 分册，并补全旧表中缺失的词条内容。
	private void MergeOfficialCet6()
	{
		var Store = GetNodeOrNull<DictionaryStore>("/root/DictionaryStore");
		if (Store == null)
			return;

		if (Store.MergeOfficialCet6())
			GD.Print("旧官方六级词表已并入 CET-6 大纲词汇");

		var Cet6 = Store.FindDictionaryBySourceFile("base_tag:cet6");
		var Filled = Store.FillMissingEntries(Cet6, this);
		if (Filled > 0)
			GD.Print($"已从全量离线词库补全 {Filled} 个六级词条");
	}

	// ==================== 基础词库 ====================

	private void LoadBaseDictionary()
	{
		try
		{
			var Source = new BaseDictionarySource(BasePath);
			OfflineSource = Source;
			GD.Print($"基础词库已载入：{Source.Count} 条（{BasePath}）");

			// 把基础词条并入用户词条池，让学习、复习、星标等原有逻辑直接复用。
			var Store = GetNodeOrNull<DictionaryStore>("/root/DictionaryStore");
			if (Store != null)
			{
				Store.MergeBaseEntries(Source.Enumerate());
				Store.EnsureBaseDictionaries();
			}
		}
		catch (Exception Exception)
		{
			OfflineSource = null;
			GD.PushWarning($"加载基础词库失败：{Exception.Message}");
		}
	}

	// ==================== 全量兜底词库 ====================

	private void LoadFallbackDictionary()
	{
		try
		{
			var DatabasePath = PrepareFallbackDatabase();
			if (DatabasePath.Length == 0)
				return;

			FallbackSource = new EcdictSource(ProjectSettings.GlobalizePath(DatabasePath));
			GD.Print($"全量离线词库已载入：{FallbackSource.Count} 条");
		}
		catch (Exception Exception)
		{
			FallbackSource = null;
			GD.PushWarning($"加载全量离线词库失败：{Exception.Message}");
		}
	}

	// 把 res:// 内的数据库释放到 user://；移动端无法直接打开包内文件。
	// 全量库超过 100 MB，分块复制避免一次性读入内存。
	private static string PrepareFallbackDatabase()
	{
		if (!FileAccess.FileExists(EcdictBundledPath))
			return string.Empty;

		ulong BundledSize;
		using (var Bundled = FileAccess.Open(EcdictBundledPath, FileAccess.ModeFlags.Read))
		{
			if (Bundled == null)
				return string.Empty;
			BundledSize = Bundled.GetLength();
		}

		if (FileAccess.FileExists(EcdictExtractedPath))
		{
			using var Existing = FileAccess.Open(EcdictExtractedPath, FileAccess.ModeFlags.Read);
			if (Existing != null && Existing.GetLength() == BundledSize)
				return EcdictExtractedPath;
		}

		GD.Print("正在准备全量离线词库（首次启动需要复制约 100 MB）…");
		using var Source = FileAccess.Open(EcdictBundledPath, FileAccess.ModeFlags.Read);
		using var Target = FileAccess.Open(EcdictExtractedPath, FileAccess.ModeFlags.Write);
		if (Source == null || Target == null)
			return string.Empty;

		const int ChunkSize = 4 * 1024 * 1024;
		while (true)
		{
			var Chunk = Source.GetBuffer(ChunkSize);
			if (Chunk.Length == 0)
				break;
			Target.StoreBuffer(Chunk);
		}
		Target.Flush();
		return EcdictExtractedPath;
	}

	// ==================== 查询 ====================

	// 基础词库精确查词；未命中或来源不可用时返回空列表。
	public List<DictionaryEntry> Lookup(string Query)
	{
		var Result = new List<DictionaryEntry>();
		if (OfflineSource == null || string.IsNullOrWhiteSpace(Query))
			return Result;

		try
		{
			var Entry = OfflineSource.Lookup(Query);
			if (Entry != null)
				Result.Add(Entry);
		}
		catch (Exception Exception)
		{
			GD.PushWarning($"基础词库查询失败：{Exception.Message}");
		}
		return Result;
	}

	// 全量 ECDICT 精确查词；仅作基础词库的兜底。
	public List<DictionaryEntry> LookupFallback(string Query)
	{
		var Result = new List<DictionaryEntry>();
		if (FallbackSource == null || string.IsNullOrWhiteSpace(Query))
			return Result;

		try
		{
			var Entry = FallbackSource.Lookup(Query);
			if (Entry != null)
				Result.Add(Entry);
		}
		catch (Exception Exception)
		{
			GD.PushWarning($"全量离线词库查询失败：{Exception.Message}");
		}
		return Result;
	}

	// 按优先级查询任意离线词库：基础词库 → 全量 ECDICT。未命中返回 null。
	public DictionaryEntry LookupAny(string Query)
	{
		var BaseHits = Lookup(Query);
		if (BaseHits.Count > 0)
			return BaseHits[0];

		var FallbackHits = LookupFallback(Query);
		return FallbackHits.Count > 0 ? FallbackHits[0] : null;
	}

	// 前缀联想，供搜索框使用。
	public List<string> Suggest(string Prefix, int Limit)
	{
		if (OfflineSource == null || !OfflineSource.SupportsPrefixSearch)
			return new List<string>();
		return OfflineSource.Suggest(Prefix, Limit);
	}

	// 用基础词库校正缓存里遗留的旧式音标。
	// 旧版离线词库（ECDICT）存的是 ASCII 转写（如 'flɒ:lis），缓存优先于基础词库，
	// 若不处理就一直显示错误音标；这里只替换明显非 IPA 的值，其他字段一律不动。
	private void NormalizeStoredPhonetics()
	{
		var Store = GetNodeOrNull<DictionaryStore>("/root/DictionaryStore");
		if (Store == null)
			return;

		var Fixed = Store.NormalizePhonetics(this);
		if (Fixed > 0)
			GD.Print($"已按基础词库校正 {Fixed} 条旧式音标");
	}

	// 判断音标是否为旧式 ASCII 转写：未用斜杠包裹，或夹带冒号、西里尔字母。
	// 正常 IPA 只用 /.../ 包裹，不会出现 ':' 这类时长符号以外的 ASCII 冒号。
	public static bool IsLegacyPhonetic(string Phonetic)
	{
		var Value = (Phonetic ?? string.Empty).Trim();
		if (Value.Length == 0)
			return false;
		if (Value.Length < 3 || !Value.StartsWith('/') || !Value.EndsWith('/'))
			return true;
		return Value.Contains(':') || Value.Contains('ә');
	}

	// 为缺少考试标签的已有词条补充离线词库标签（基础词库 → 全量 ECDICT）；
	// 只补标签，不改动释义等现有内容。
	public bool EnrichTags(DictionaryEntry Entry)
	{
		if (Entry == null || (Entry.Tags?.Count ?? 0) > 0)
			return false;

		var Hit = LookupAny(Entry.Headword);
		if (Hit?.Tags == null || Hit.Tags.Count == 0)
			return false;

		Entry.Tags = new List<string>(Hit.Tags);
		return true;
	}

	public override void _ExitTree()
	{
		FallbackSource?.Dispose();
	}
}
