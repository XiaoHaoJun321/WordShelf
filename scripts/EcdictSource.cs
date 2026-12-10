using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

// 基于 ECDICT SQLite 数据库的只读词典来源。
// 数据库由 tools/build_ecdict.py 生成，字段：word/phonetic/translation/definition/tags/bnc/frq/exchange。
// 全量库体积较大，仅作为基础词库未收录时的兜底查询。
public sealed class EcdictSource : IDictionarySource, IDisposable
{
	public string Id => "ecdict";
	public string DisplayName => "ECDICT 全量词库";
	public bool SupportsPrefixSearch => true;
	public bool SupportsTags => true;

	// 词性前缀，例如 "n."、"vt."、"adj."。
	private static readonly Regex PosRegex = new(@"^([a-zA-Z]{1,6}\.)\s*(.*)$", RegexOptions.Compiled);

	private readonly SqliteConnection Connection;

	// 词条总数，载入时查询一次供状态展示。
	public int Count { get; }

	public EcdictSource(string DatabasePath)
	{
		var Builder = new SqliteConnectionStringBuilder
		{
			DataSource = DatabasePath,
			Mode = SqliteOpenMode.ReadOnly,
			Cache = SqliteCacheMode.Shared,
		};
		Connection = new SqliteConnection(Builder.ToString());
		Connection.Open();

		using var CountCommand = Connection.CreateCommand();
		CountCommand.CommandText = "SELECT COUNT(*) FROM entries";
		Count = Convert.ToInt32(CountCommand.ExecuteScalar() ?? 0);
	}

	public DictionaryEntry Lookup(string Headword)
	{
		var Key = (Headword ?? string.Empty).Trim().ToLowerInvariant();
		if (Key.Length == 0)
			return null;

		using var Command = Connection.CreateCommand();
		Command.CommandText =
			"SELECT word, phonetic, translation, definition, tags FROM entries WHERE word_lower = $word LIMIT 1";
		Command.Parameters.AddWithValue("$word", Key);
		using var Reader = Command.ExecuteReader();
		return Reader.Read() ? ReadEntry(Reader) : null;
	}

	public List<string> Suggest(string Prefix, int Limit)
	{
		var Result = new List<string>();
		var Normalized = (Prefix ?? string.Empty).Trim().ToLowerInvariant();
		if (Normalized.Length == 0)
			return Result;

		using var Command = Connection.CreateCommand();
		Command.CommandText =
			"SELECT word FROM entries WHERE word_lower LIKE $prefix || '%' ORDER BY word_lower LIMIT $limit";
		Command.Parameters.AddWithValue("$prefix", Normalized);
		Command.Parameters.AddWithValue("$limit", Math.Max(1, Limit));
		using var Reader = Command.ExecuteReader();
		while (Reader.Read())
			Result.Add(Reader.GetString(0));
		return Result;
	}

	public List<DictionaryEntry> QueryByTag(string Tag, int Limit)
	{
		var Result = new List<DictionaryEntry>();
		var Normalized = (Tag ?? string.Empty).Trim().ToLowerInvariant();
		if (Normalized.Length == 0)
			return Result;

		using var Command = Connection.CreateCommand();
		Command.CommandText =
			"SELECT word, phonetic, translation, definition, tags FROM entries " +
			"WHERE instr(' ' || tags || ' ', ' ' || $tag || ' ') > 0 " +
			"ORDER BY CASE WHEN bnc > 0 THEN bnc ELSE 999999 END, word LIMIT $limit";
		Command.Parameters.AddWithValue("$tag", Normalized);
		Command.Parameters.AddWithValue("$limit", Math.Max(1, Limit));
		using var Reader = Command.ExecuteReader();
		while (Reader.Read())
			Result.Add(ReadEntry(Reader));
		return Result;
	}

	public IEnumerable<DictionaryEntry> Enumerate()
	{
		using var Command = Connection.CreateCommand();
		Command.CommandText =
			"SELECT word, phonetic, translation, definition, tags FROM entries ORDER BY word_lower";
		using var Reader = Command.ExecuteReader();
		while (Reader.Read())
			yield return ReadEntry(Reader);
	}

	public void Dispose()
	{
		Connection?.Dispose();
	}

	// ==================== 行转换 ====================

	private static DictionaryEntry ReadEntry(SqliteDataReader Reader)
	{
		var Entry = new DictionaryEntry
		{
			Headword = Reader.GetString(0),
			Phonetic = Reader.IsDBNull(1) ? string.Empty : Reader.GetString(1),
			Source = "ecdict",
		};

		var Translation = Reader.IsDBNull(2) ? string.Empty : Reader.GetString(2);
		var Definition = Reader.IsDBNull(3) ? string.Empty : Reader.GetString(3);
		Entry.Senses = BuildSenses(Translation, Definition);

		var Tags = Reader.IsDBNull(4) ? string.Empty : Reader.GetString(4);
		foreach (var Code in Tags.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (!Entry.Tags.Contains(Code))
				Entry.Tags.Add(Code);
		}
		return Entry;
	}

	// ECDICT 用字面量 \n 分隔多行释义；按行拆成 senses，英文释义按顺序对应。
	private static List<DictionarySense> BuildSenses(string Translation, string Definition)
	{
		var ChineseLines = SplitBlocks(Translation);
		var EnglishLines = SplitBlocks(Definition);
		var Result = new List<DictionarySense>();

		for (var Index = 0; Index < ChineseLines.Count; Index++)
		{
			var Sense = new DictionarySense();
			var Match = PosRegex.Match(ChineseLines[Index]);
			if (Match.Success)
			{
				Sense.Pos = Match.Groups[1].Value;
				Sense.Translation = Match.Groups[2].Value.Trim();
			}
			else
			{
				Sense.Translation = ChineseLines[Index];
			}

			if (Index < EnglishLines.Count)
			{
				var EnglishMatch = PosRegex.Match(EnglishLines[Index]);
				Sense.Definition = EnglishMatch.Success
					? EnglishMatch.Groups[2].Value.Trim()
					: EnglishLines[Index];
			}

			if (Sense.Translation.Length > 0 || Sense.Definition.Length > 0)
				Result.Add(Sense);
		}

		// 只有英文释义的情况也保留。
		if (Result.Count == 0 && EnglishLines.Count > 0)
		{
			foreach (var Line in EnglishLines)
				Result.Add(new DictionarySense { Definition = Line });
		}
		return Result;
	}

	// 同时兼容字面量 "\n" 与真实换行。
	private static List<string> SplitBlocks(string Text)
	{
		var Result = new List<string>();
		if (string.IsNullOrWhiteSpace(Text))
			return Result;

		var Normalized = Text.Replace("\\n", "\n").Replace("\r", string.Empty);
		foreach (var Raw in Normalized.Split('\n'))
		{
			var Line = Raw.Trim();
			if (Line.Length > 0)
				Result.Add(Line);
		}
		return Result;
	}
}
