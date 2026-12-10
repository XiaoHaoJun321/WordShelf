using System.Collections.Generic;
using System.Text.Json;

// ==================== 词典数据模型 ====================
// 字段名序列化为 camelCase，与旧版 GDScript 写出的字典格式保持一致。
//其实就是把需要用到的数据都封装成类，然后大包套小包
/// <summary>词意</summary>
public sealed class DictionarySense
{
	// 词性缩写，如 n.、v.、adj.。
	public string Pos { get; set; } = string.Empty;
	// 中文释义。
	public string Translation { get; set; } = string.Empty;
	// 简明英文释义。
	public string Definition { get; set; } = string.Empty;
}
/// <summary>词组</summary>
public sealed class DictionaryPhrase
{
	// 英文词组搭配。
	public string Phrase { get; set; } = string.Empty;
	// 词组的中文含义。
	public string Meaning { get; set; } = string.Empty;
}
/// <summary>例句</summary>
public sealed class DictionaryExample
{
	// 英文例句。
	public string En { get; set; } = string.Empty;
	// 例句的中文翻译。
	public string Zh { get; set; } = string.Empty;
}
/// <summary>派生词</summary>
public sealed class DictionaryDerivative
{
	// 英文派生词。
	public string Word { get; set; } = string.Empty;
	// 派生词的中文含义。
	public string Meaning { get; set; } = string.Empty;
}
/// <summary>词条总和</summary>
public sealed class DictionaryEntry
{
	// 英文词头（单词或短语）。
	public string Headword { get; set; } = string.Empty;
	// IPA 音标。
	public string Phonetic { get; set; } = string.Empty;
	// 释义列表，每条含词性、中文释义与英文释义。
	public List<DictionarySense> Senses { get; set; } = new();
	// 英文近义词列表。
	public List<string> Synonyms { get; set; } = new();
	// 常用词组搭配列表。
	public List<DictionaryPhrase> Phrases { get; set; } = new();
	// 例句列表。
	public List<DictionaryExample> Examples { get; set; } = new();
	// 派生词列表。
	public List<DictionaryDerivative> Derivatives { get; set; } = new();
	// 考试标签代码：zk、gk、cet4、cet6、ky、toefl、ielts、gre。
	public List<string> Tags { get; set; } = new();
	// 数据来源：base 表示内置基础词库；ai 表示 AI 生成或补全；ecdict 为旧版离线词库；
	// user 表示手动编辑过；空表示导入或其他。
	public string Source { get; set; } = string.Empty;
	// 最后一次补全/更新的时间戳（Unix 秒），0 表示从未更新过。
	public long UpdatedAt { get; set; }
	// 用户自己输入的注释文本。
	public string Note { get; set; } = string.Empty;
}

// 考试标签代码与显示名称的转换。
public static class DictionaryTags
{
	public static string ToLabel(string Code)
	{
		switch ((Code ?? string.Empty).Trim().ToLowerInvariant())
		{
			case "zk": return "中考";
			case "gk": return "高考";
			case "cet4": return "CET-4";
			case "cet6": return "CET-6";
			case "ky": return "考研";
			case "toefl": return "托福";
			case "ielts": return "雅思";
			case "gre": return "GRE";
			default: return Code ?? string.Empty;
		}
	}
}

// 一本已导入的词典：记录名称、词表与创建时间。
// 词条内容统一存放在词条池中，词典只保存自己的单词目录。
public sealed class DictionaryRecord
{
	// 词典唯一标识。
	public string Id { get; set; } = string.Empty;
	// 词典显示名称，可重命名。
	public string Name { get; set; } = string.Empty;
	// 词典的单词目录，按导入顺序保存。
	public List<string> Words { get; set; } = new();
	// 创建时间戳（Unix 秒）。
	public long CreatedAt { get; set; }
	// 来源文件名，便于识别。
	public string SourceFile { get; set; } = string.Empty;
	// 是否为默认的「我的词典」：不可删除，星标单词统一加入这里。
	public bool IsDefault { get; set; }
}

public sealed class DictionaryData
{
	// 数据格式版本：2 起支持多词典；旧文件没有该字段，读取时按 0 处理。
	public int FormatVersion { get; set; }

	// 词条表，以小写 headword 为键。
	public Dictionary<string, DictionaryEntry> Entries { get; set; } = new();
	// 查询缓存：“方向:查询词”到小写词头列表的映射。
	public Dictionary<string, List<string>> Queries { get; set; } = new();

	// 旧版单词典词表：仅用于迁移，新版写入时同步保存当前词典词表。
	public List<string> Words { get; set; } = new();

	// 全部已导入的词典。
	public List<DictionaryRecord> Dictionaries { get; set; } = new();
	// 当前正在学习的词典 Id。
	public string ActiveDictionaryId { get; set; } = string.Empty;
	// 是否已创建内置「考试大纲词汇」词典：删除后不再自动重建。
	public bool BaseDictionaryInitialized { get; set; }
	// 是否已把旧官方六级词表并入 CET-6 标签词表。
	public bool OfficialCet6Merged { get; set; }
}

public sealed class DictionaryResponse
{
	// AI 返回的词条列表。
	public List<DictionaryEntry> Entries { get; set; } = new();
	// AI 返回的错误信息，无法识别输入时使用。
	public string Error { get; set; } = string.Empty;
}

public static class JsonDefaults
{
	// 全局 JSON 序列化选项：camelCase 字段名、忽略大小写、缩进输出。
	public static readonly JsonSerializerOptions Options = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
		WriteIndented = true,
	};
}
