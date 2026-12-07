using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

// ==================== 学习数据模型 ====================

public sealed class LearningRecord
{
	// 单词本身（小写的词条名）。
	public string Headword { get; set; } = string.Empty;
	// 当前学习轮次，取值 1~3。
	public int Round { get; set; } = 1;
	// 记忆状态：未学习、未复习、已熟记。
	public string Status { get; set; } = LearningManager.StatusUnlearned;
	// 加入学习列表的 Unix 时间戳（秒）。
	public long AddedAt { get; set; }
	// 记住该单词的日期（yyyy-MM-dd）。
	public string LearnedDate { get; set; } = string.Empty;
	// 下次复习到期日期（yyyy-MM-dd，用于兼容展示）。
	public string ReviewDueDate { get; set; } = string.Empty;
	// 下次复习到期的精确时间戳（秒），优先于日期使用。
	public long ReviewDueUnix { get; set; }
	// 最近一次答错的日期（yyyy-MM-dd）。
	public string LastMistakeDate { get; set; } = string.Empty;
	// 最近一次答错的精确时间戳（秒），用于计算“复习开始时间”的延迟。
	public long MistakeAtUnix { get; set; }
}

public sealed class LearningData
{
	// 全部学习记录列表。
	public List<LearningRecord> Words { get; set; } = new();
}

// ==================== 学习进度管理 ====================

public partial class LearningManager : Node
{
	// 记忆状态值：未学习（没记过，含学习流程进行中）。
	public const string StatusUnlearned = "unlearned";
	// 记忆状态值：未复习（已完成三轮学习，等待复习）。
	public const string StatusUnreviewed = "unreviewed";
	// 记忆状态值：已熟记（已完成复习）。
	public const string StatusMastered = "mastered";

	// 学习进度持久化文件路径。
	private const string StorePath = "user://learning.json";

	// 当前内存中的全部学习记录。
	public List<LearningRecord> Words { get; private set; } = new();

	public override void _Ready()
	{
		Load();
	}

	public void Load()
	{
		Words = new List<LearningRecord>();
		if (!FileAccess.FileExists(StorePath))
			return;

		using var File = FileAccess.Open(StorePath, FileAccess.ModeFlags.Read);
		if (File == null)
			return;

		try
		{
			var Data = JsonSerializer.Deserialize<LearningData>(File.GetAsText(), JsonDefaults.Options);
			if (Data?.Words == null)
				return;

			var Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var Record in Data.Words)
			{
				if (Record == null)
					continue;
				var Headword = (Record.Headword ?? string.Empty).Trim();
				if (Headword.Length == 0 || !Seen.Add(Headword))
					continue;

				Record.Headword = Headword;
				Record.Round = Math.Clamp(Record.Round, 1, 3);
				// 旧数据只有日期，没有时间戳：按当天零点补齐，便于按延迟计算。
				if (Record.MistakeAtUnix <= 0
					&& DateTime.TryParseExact(Record.LastMistakeDate, "yyyy-MM-dd",
						System.Globalization.CultureInfo.InvariantCulture,
						System.Globalization.DateTimeStyles.None, out var MistakeDate))
				{
					Record.MistakeAtUnix = new DateTimeOffset(MistakeDate).ToUnixTimeSeconds();
				}
				// 兼容旧版状态值：remembered 视为未复习，其余未知值归为未学习。
				if (Record.Status == "remembered")
					Record.Status = StatusUnreviewed;
				else if (Record.Status != StatusUnreviewed && Record.Status != StatusMastered)
					Record.Status = StatusUnlearned;
				Words.Add(Record);
			}
		}
		catch (JsonException Exception)
		{
			GD.PushWarning($"读取学习进度失败：{Exception.Message}");
		}
	}

	public void Save()
	{
		using var File = FileAccess.Open(StorePath, FileAccess.ModeFlags.Write);
		if (File == null)
		{
			GD.PushWarning("无法写入学习进度文件。");
			return;
		}

		var Data = new LearningData { Words = Words };
		File.StoreString(JsonSerializer.Serialize(Data, JsonDefaults.Options));
	}

	public bool HasWord(string Headword)
	{
		return FindRecord(Headword) != null;
	}

	// 是否已经学过（未复习或已熟记）；用于跨词典统计学习进度，学过的单词不会再进入学习队列。
	public bool IsLearned(string Headword)
	{
		var Record = FindRecord(Headword);
		return Record != null && Record.Status != StatusUnlearned;
	}

	public void AddWord(string Headword)
	{
		var Clean = Headword.Trim();
		if (Clean.Length == 0 || HasWord(Clean))
			return;

		Words.Add(new LearningRecord
		{
			Headword = Clean,
			Round = 1,
			Status = StatusUnlearned,
			AddedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
		});
		Save();
	}

	public int CountByStatus(string Status)
	{
		var Count = 0;
		foreach (var Record in Words)
		{
			if (Record != null && Record.Status == Status)
				Count++;
		}
		return Count;
	}

	public void SetRound(string Headword, int Round)
	{
		var Record = FindRecord(Headword);
		if (Record == null)
			return;
		// 轮次只作用于未学习的单词，避免把已学完或已熟记的单词降级。
		if (Record.Status != StatusUnlearned)
			return;
		Record.Round = Math.Clamp(Round, 1, 3);
		Save();
	}

	public void ResetToFirstRound(string Headword)
	{
		SetRound(Headword, 1);
	}

	// 三轮学习完成：转为未复习，按“复习开始时间”进入复习池。
	public void MarkUnreviewed(string Headword)
	{
		var Record = FindRecord(Headword);
		if (Record == null)
			return;
		Record.Round = 3;
		Record.Status = StatusUnreviewed;
		Record.LearnedDate = TodayDate();
		var Now = NowUnix();
		Record.ReviewDueUnix = DueUnixFor(Now);
		Record.ReviewDueDate = DateStringFromUnix(Record.ReviewDueUnix);
		// 学习过程中的答错只用于重置轮次，三轮完成后才统一进入复习池。
		Record.LastMistakeDate = string.Empty;
		Record.MistakeAtUnix = 0;
		Save();
	}

	// ==================== 复习 ====================

	public static string TodayDate()
	{
		return DateTime.Now.ToString("yyyy-MM-dd");
	}

	// 答错过、且已到“复习开始时间”的单词；仍在三轮学习中的单词不参与复习。
	public List<LearningRecord> GetMistakeRecords()
	{
		var Now = NowUnix();
		var Result = new List<LearningRecord>();
		foreach (var Record in Words)
		{
			if (Record == null)
				continue;
			// 还在三轮学习中的单词不进入复习池。
			if (Record.Status == StatusUnlearned)
				continue;

			var EventUnix = Record.MistakeAtUnix;
			if (EventUnix <= 0)
			{
				if (string.IsNullOrEmpty(Record.LastMistakeDate))
					continue;
				if (!DateTime.TryParseExact(Record.LastMistakeDate, "yyyy-MM-dd",
						System.Globalization.CultureInfo.InvariantCulture,
						System.Globalization.DateTimeStyles.None, out var MistakeDate))
					continue;
				EventUnix = new DateTimeOffset(MistakeDate).ToUnixTimeSeconds();
			}

			if (Now >= DueUnixFor(EventUnix))
				Result.Add(Record);
		}
		return Result;
	}

	// 未复习、且已到复习时间的单词。
	public List<LearningRecord> GetFullReviewRecords()
	{
		var Today = TodayDate();
		var Now = NowUnix();
		var Result = new List<LearningRecord>();
		foreach (var Record in Words)
		{
			if (Record == null || Record.Status != StatusUnreviewed)
				continue;

			var Due = Record.ReviewDueUnix > 0
				? Now >= Record.ReviewDueUnix
				: string.IsNullOrEmpty(Record.ReviewDueDate)
					|| string.CompareOrdinal(Record.ReviewDueDate, Today) <= 0;
			if (Due)
				Result.Add(Record);
		}
		return Result;
	}

	public void RecordMistake(string Headword)
	{
		var Record = FindRecord(Headword);
		if (Record == null)
			return;
		Record.LastMistakeDate = TodayDate();
		Record.MistakeAtUnix = NowUnix();
		Save();
	}

	// 完成一次复习：答对转为已熟记；答错记录错词，并按复习时间重新排期。
	public void MarkReviewed(string Headword, bool Known)
	{
		var Record = FindRecord(Headword);
		if (Record == null)
			return;

		if (Known)
		{
			Record.Status = StatusMastered;
			Record.ReviewDueDate = string.Empty;
			Record.ReviewDueUnix = 0;
			Record.LastMistakeDate = string.Empty;
			Record.MistakeAtUnix = 0;
		}
		else
		{
			var Now = NowUnix();
			Record.LastMistakeDate = TodayDate();
			Record.MistakeAtUnix = Now;
			if (Record.Status == StatusUnreviewed)
			{
				Record.ReviewDueUnix = DueUnixFor(Now);
				Record.ReviewDueDate = DateStringFromUnix(Record.ReviewDueUnix);
			}
		}
		Save();
	}

	// 复习中不认识的单词：重置为学习状态，在同一次复习里重新走三轮学习流程。
	public void RestartLearning(string Headword)
	{
		var Record = FindRecord(Headword);
		if (Record == null)
		{
			AddWord(Headword);
			Record = FindRecord(Headword);
			if (Record == null)
				return;
		}

		Record.Round = 1;
		Record.Status = StatusUnlearned;
		Save();
	}

	// 复习界面内完成三轮学习：移出今日错词，按复习时间进入复习池。
	public void CompleteReviewLearning(string Headword)
	{
		var Record = FindRecord(Headword);
		if (Record == null)
			return;

		Record.Round = 3;
		Record.Status = StatusUnreviewed;
		Record.LearnedDate = TodayDate();
		var Now = NowUnix();
		Record.ReviewDueUnix = DueUnixFor(Now);
		Record.ReviewDueDate = DateStringFromUnix(Record.ReviewDueUnix);
		// 已完成学习，不再留在错词列表里。
		Record.LastMistakeDate = string.Empty;
		Record.MistakeAtUnix = 0;
		Save();
	}

	// 当前时间戳（秒）。
	private static long NowUnix()
	{
		return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
	}

	// 按“复习开始时间”设置，计算事件之后的到期时间戳。
	private long DueUnixFor(long EventUnix)
	{
		// 延后获取：ReviewConfig 在 LearningManager 之后注册自动加载。
		var Config = GetNodeOrNull<ReviewConfig>("/root/ReviewConfig");
		return Config != null ? Config.GetReviewDueUnix(EventUnix) : EventUnix;
	}

	// 时间戳转本地日期字符串。
	private static string DateStringFromUnix(long Unix)
	{
		if (Unix <= 0)
			return string.Empty;
		return DateTimeOffset.FromUnixTimeSeconds(Unix).ToLocalTime().ToString("yyyy-MM-dd");
	}

	private LearningRecord FindRecord(string Headword)
	{
		var Clean = Headword.Trim();
		foreach (var Record in Words)
		{
			if (Record != null && string.Equals(Record.Headword, Clean, StringComparison.OrdinalIgnoreCase))
				return Record;
		}
		return null;
	}
}
