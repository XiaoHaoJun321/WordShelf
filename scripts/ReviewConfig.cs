using System;
using Godot;

// 偏好设置：复习上限与学习顺序，保存在 user://review.cfg。
public partial class ReviewConfig : Node
{
	// 英文释义显示开关变化：已显示的词条详情据此刷新。
	public event Action ShowEnglishDefinitionChanged;
	// 配置文件的保存路径。
	private const string StorePath = "user://review.cfg";

	// 每日复习数量不限的取值。
	public const int Unlimited = 0;

	// 学习顺序：按顺序。
	public const int LearningSequential = 0;
	// 学习顺序：随机。
	public const int LearningRandom = 1;

	// 复习模式：错词复习。
	public const int ReviewModeMistake = 0;
	// 复习模式：全量复习。
	public const int ReviewModeFull = 1;

	// 复习开始时间：即刻复习。
	public const int DelayImmediate = 0;
	// 复习开始时间：半小时后。
	public const int DelayHalfHour = 1;
	// 复习开始时间：一小时后。
	public const int DelayOneHour = 2;
	// 复习开始时间：六小时后。
	public const int DelaySixHours = 3;
	// 复习开始时间：次日（第二天零点）。
	public const int DelayNextDay = 4;
	// 复习开始时间：自定义小时数。
	public const int DelayCustom = 5;

	// 每日复习上限，默认 20，0 表示不限。
	public int DailyLimit { get; private set; } = 20;
	// 学习顺序，默认按顺序。
	public int LearningOrder { get; private set; } = LearningSequential;
	// 复习模式，默认错词复习。
	public int ReviewMode { get; private set; } = ReviewModeMistake;
	// 复习开始时间，默认次日。
	public int ReviewDelayMode { get; private set; } = DelayNextDay;
	// 自定义复习延迟的小时数，默认 1 小时。
	public double ReviewDelayCustomHours { get; private set; } = 1.0;
	// 学习时是否把「我的词典」里的单词一起加入，默认关闭。
	public bool IncludeMyDictionary { get; private set; }
	// 词条详情是否显示英文释义说明，默认关闭。
	public bool ShowEnglishDefinition { get; private set; }

	public override void _Ready()
	{
		Load();
	}

	public void SetDailyLimit(int Limit)
	{
		DailyLimit = Limit < 0 ? Unlimited : Limit;
		Save();
	}

	public void SetLearningOrder(int Order)
	{
		LearningOrder = Order == LearningRandom ? LearningRandom : LearningSequential;
		Save();
	}

	public void SetReviewMode(int Mode)
	{
		ReviewMode = Mode == ReviewModeFull ? ReviewModeFull : ReviewModeMistake;
		Save();
	}

	public void SetReviewDelay(int Mode, double CustomHours)
	{
		ReviewDelayMode = Math.Clamp(Mode, DelayImmediate, DelayCustom);
		ReviewDelayCustomHours = Math.Clamp(CustomHours, 0.1, 240);
		Save();
	}

	// 根据“复习开始时间”设置，计算某个事件（答错/完成学习）之后的可复习时间戳（秒）。
	public long GetReviewDueUnix(long EventUnix)
	{
		var Base = EventUnix <= 0 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : EventUnix;
		switch (ReviewDelayMode)
		{
			case DelayHalfHour:
				return Base + 30 * 60;
			case DelayOneHour:
				return Base + 60 * 60;
			case DelaySixHours:
				return Base + 6 * 60 * 60;
			case DelayNextDay:
				// 次日零点（本地时间）。
				var Local = DateTimeOffset.FromUnixTimeSeconds(Base).ToLocalTime().Date.AddDays(1);
				return new DateTimeOffset(Local).ToUnixTimeSeconds();
			case DelayCustom:
				return Base + (long)Math.Round(ReviewDelayCustomHours * 3600);
			default:
				return Base;
		}
	}

	public void SetIncludeMyDictionary(bool Include)
	{
		IncludeMyDictionary = Include;
		Save();
	}

	public void SetShowEnglishDefinition(bool Show)
	{
		ShowEnglishDefinition = Show;
		Save();
		ShowEnglishDefinitionChanged?.Invoke();
	}

	private void Load()
	{
		var Config = new ConfigFile();
		if (Config.Load(StorePath) != Error.Ok)
			return;

		var Limit = (int)Config.GetValue("review", "daily_limit", 20);
		DailyLimit = Limit < 0 ? Unlimited : Limit;

		var Order = (int)Config.GetValue("learning", "order", LearningSequential);
		LearningOrder = Order == LearningRandom ? LearningRandom : LearningSequential;

		var Mode = (int)Config.GetValue("review", "mode", ReviewModeMistake);
		ReviewMode = Mode == ReviewModeFull ? ReviewModeFull : ReviewModeMistake;

		var DelayMode = (int)Config.GetValue("review", "delay_mode", DelayNextDay);
		ReviewDelayMode = Math.Clamp(DelayMode, DelayImmediate, DelayCustom);
		ReviewDelayCustomHours = Math.Clamp(
			(double)Config.GetValue("review", "delay_custom_hours", 1.0), 0.1, 240);

		IncludeMyDictionary = (bool)Config.GetValue("learning", "include_my_dictionary", false);

		ShowEnglishDefinition = (bool)Config.GetValue("display", "show_english_definition", false);
	}

	private void Save()
	{
		var Config = new ConfigFile();
		Config.SetValue("review", "daily_limit", DailyLimit);
		Config.SetValue("review", "mode", ReviewMode);
		Config.SetValue("review", "delay_mode", ReviewDelayMode);
		Config.SetValue("review", "delay_custom_hours", ReviewDelayCustomHours);
		Config.SetValue("learning", "order", LearningOrder);
		Config.SetValue("learning", "include_my_dictionary", IncludeMyDictionary);
		Config.SetValue("display", "show_english_definition", ShowEnglishDefinition);
		Config.Save(StorePath);
	}
}
