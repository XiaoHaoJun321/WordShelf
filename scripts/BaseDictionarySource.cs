using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

// 基于随包 JSON 的只读基础词库。
// 数据由 tools/ 下的离线流水线生成：prepare_batches.py 切分任务、子代理撰写、
// merge_batches.py 校验合并，最终产出 assets/data/base_dict.json。
// 相比旧的 SQLite 方案，这里不需要原生库、不需要把数据库释放到 user://，
// 启动时一次性读入内存字典即可，查询为 O(1)。
public sealed class BaseDictionarySource : IDictionarySource, IDisposable
{
	public string Id => "base";
	public string DisplayName => "基础词库";
	public bool SupportsPrefixSearch => true;
	public bool SupportsTags => true;

	// 词条表，小写词头为键。
	private readonly Dictionary<string, DictionaryEntry> Entries = new(StringComparer.Ordinal);
	// 排序后的词头，用于前缀联想的二分查找。
	private readonly List<string> SortedKeys = new();

	// 实际载入的词条数，供状态展示。
	public int Count => Entries.Count;

	public BaseDictionarySource(string JsonPath)
	{
		var Text = FileAccess.GetFileAsString(JsonPath);
		if (string.IsNullOrWhiteSpace(Text))
			throw new InvalidOperationException($"基础词库文件为空：{JsonPath}");

		// 复用 DictionaryData：基础词库与用户词库共用同一套词条结构，
		// 文件里的 promptVersion / meta 等额外字段会被自动忽略。
		var Data = JsonSerializer.Deserialize<DictionaryData>(Text, JsonDefaults.Options);
		if (Data?.Entries == null)
			throw new InvalidOperationException("基础词库 JSON 缺少 entries 字段。");

		foreach (var Pair in Data.Entries)
		{
			var Key = (Pair.Key ?? string.Empty).Trim().ToLowerInvariant();
			if (Key.Length == 0 || Pair.Value == null)
				continue;
			Entries[Key] = Pair.Value;
			SortedKeys.Add(Key);
		}
		SortedKeys.Sort(StringComparer.Ordinal);
	}

	public DictionaryEntry Lookup(string Headword)
	{
		var Key = (Headword ?? string.Empty).Trim().ToLowerInvariant();
		if (Key.Length == 0)
			return null;
		return Entries.TryGetValue(Key, out var Entry) ? Entry : null;
	}

	public List<string> Suggest(string Prefix, int Limit)
	{
		var Result = new List<string>();
		var Normalized = (Prefix ?? string.Empty).Trim().ToLowerInvariant();
		if (Normalized.Length == 0)
			return Result;

		// 二分定位到第一个不小于前缀的位置，再顺序取到不匹配为止。
		var Start = SortedKeys.BinarySearch(Normalized, StringComparer.Ordinal);
		if (Start < 0)
			Start = ~Start;

		for (var Index = Start; Index < SortedKeys.Count && Result.Count < Math.Max(1, Limit); Index++)
		{
			if (!SortedKeys[Index].StartsWith(Normalized, StringComparison.Ordinal))
				break;
			var Entry = Entries[SortedKeys[Index]];
			Result.Add(string.IsNullOrEmpty(Entry.Headword) ? SortedKeys[Index] : Entry.Headword);
		}
		return Result;
	}

	public List<DictionaryEntry> QueryByTag(string Tag, int Limit)
	{
		var Result = new List<DictionaryEntry>();
		var Normalized = (Tag ?? string.Empty).Trim().ToLowerInvariant();
		if (Normalized.Length == 0)
			return Result;

		foreach (var Key in SortedKeys)
		{
			var Entry = Entries[Key];
			foreach (var Code in Entry.Tags ?? new List<string>())
			{
				if (!string.Equals((Code ?? string.Empty).Trim(), Normalized, StringComparison.OrdinalIgnoreCase))
					continue;
				Result.Add(Entry);
				break;
			}
			if (Result.Count >= Math.Max(1, Limit))
				break;
		}
		return Result;
	}

	public IEnumerable<DictionaryEntry> Enumerate()
	{
		foreach (var Key in SortedKeys)
			yield return Entries[Key];
	}

	// 词条全部在内存中，无需释放外部句柄。
	public void Dispose()
	{
	}
}
