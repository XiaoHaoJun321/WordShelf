using System;
using System.Collections.Generic;
using Godot;

public partial class LearningView : VBoxContainer
{
	// ==================== 常量 ====================

	// 弱化文字颜色（灰色）。
	private static readonly Color ColorMuted = Color.FromHtml("#9aa4b8");
	// 正确/成功提示颜色（绿色）。
	private static readonly Color ColorSuccess = Color.FromHtml("#7fd28a");
	// 错误提示颜色（红色）。
	private static readonly Color ColorError = Color.FromHtml("#f28b82");

	// 备用释义池：干扰项不足时补充的常见中文释义。
	private static readonly string[] FallbackTranslations =
	{
		"苹果", "书本", "奔跑", "快乐", "天气", "朋友", "学习", "时间", "城市", "音乐",
	};

	// ==================== 节点引用（在场景中赋值） ====================

	// 轮次标签：显示当前是第几轮。
	[Export] public Label RoundLabelNode { get; set; }
	// 单词标签：显示待学习的英文单词。
	[Export] public Label WordLabelNode { get; set; }
	// 详情标签：显示音标与释义等提示信息。
	[Export] public Label DetailLabelNode { get; set; }
	// 反馈标签：显示答题对错提示。
	[Export] public Label FeedbackLabelNode { get; set; }
	// 统计标签：显示未学习、未复习、已熟记数量。
	[Export] public Label StatsLabelNode { get; set; }
	// 选项容器：承载第 1 轮的选择按钮。
	[Export] public VBoxContainer OptionsContainerNode { get; set; }
	// 选项按钮 1：第 1 轮的释义选项。
	[Export] public Button OptionButton1Node { get; set; }
	// 选项按钮 2：第 1 轮的释义选项。
	[Export] public Button OptionButton2Node { get; set; }
	// 选项按钮 3：第 1 轮的释义选项。
	[Export] public Button OptionButton3Node { get; set; }
	// 选项按钮 4：第 1 轮的释义选项。
	[Export] public Button OptionButton4Node { get; set; }
	// 选择容器：承载“认识/不认识”按钮。
	[Export] public VBoxContainer ChoiceContainerNode { get; set; }
	// “认识”按钮：第 2、3 轮判断是否记得。
	[Export] public Button KnowButtonNode { get; set; }
	// “不认识”按钮：第 2、3 轮判断是否记得。
	[Export] public Button UnknownButtonNode { get; set; }
	// 词义面板：答题后展示完整词条详情（与词典页共用预制件）。
	[Export] public WordDetail MeaningPanelNode { get; set; }
	// 继续按钮：答题后进入下一单词或下一轮。
	[Export] public Button ContinueButtonNode { get; set; }
	// 卡片居中容器：滚动承载学习卡片。
	[Export] public ScrollContainer CardCenterNode { get; set; }
	// 空状态容器：无可学习单词时显示。
	[Export] public VBoxContainer EmptyStateNode { get; set; }
	// 空状态标题标签。
	[Export] public Label EmptyTitleNode { get; set; }
	// 空状态提示标签。
	[Export] public Label EmptyHintNode { get; set; }

	// 选项按钮数组：便于统一遍历设置状态。
	private Button[] OptionButtons;

	// ==================== 自动加载 ====================

	// 学习管理节点：读写学习进度与轮次。
	private LearningManager LearningManagerNode;
	// 词典存储节点：提供词条内容与学习词表。
	private DictionaryStore DictionaryStoreNode;
	// 复习配置节点：决定学习顺序为随机还是顺序。
	private ReviewConfig ReviewConfigNode;

	// ==================== 状态 ====================

	// 随机数生成器：用于打乱选项与随机选词。
	private readonly RandomNumberGenerator Rng = new();
	// 当前展示单词对应的学习记录。
	private LearningRecord CurrentRecord;
	// 当前展示单词的词典词条内容。
	private DictionaryEntry CurrentEntry;
	// 第 1 轮中正确的释义文本，用于判定答案。
	private string CorrectOptionText = string.Empty;
	// 当前所在的学习轮次（1~3）。
	private int CurrentRound = 1;
	// 本轮是否已作答，防止重复提交。
	private bool IsAnswered;

	// 学习队列容量：队列始终尽量保持这么多单词，出队后再补新词。
	private const int SessionQueueSize = 10;
	// 当前学习队列：队头即当前单词，答完未满三轮回到队尾，满三轮出队。
	private readonly List<string> SessionQueue = new();
	// 队列对应的词典与设置组合；切换词典或选项时重置。
	private string SessionQueueKey = string.Empty;

	public override void _Ready()
	{
		OptionButtons = new[]
		{
			OptionButton1Node,
			OptionButton2Node,
			OptionButton3Node,
			OptionButton4Node,
		};
		foreach (var OptionButton in OptionButtons)
			OptionButton.Pressed += () => OnRoundOneOptionPressed(OptionButton);

		KnowButtonNode.Pressed += () => OnChoicePressed(true);
		UnknownButtonNode.Pressed += () => OnChoicePressed(false);

		LearningManagerNode = GetNode<LearningManager>("/root/LearningManager");
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		ReviewConfigNode = GetNode<ReviewConfig>("/root/ReviewConfig");

		Rng.Randomize();
		ContinueButtonNode.Pressed += OnContinuePressed;

		Refresh();
	}

	// ==================== 界面刷新 ====================

	public void Refresh()
	{
		UpdateStats();
		SetFeedback(string.Empty, ColorMuted);
		ContinueButtonNode.Visible = false;
		MeaningPanelNode.Visible = false;
		IsAnswered = false;

		EnsureSessionQueue();
		CurrentRecord = TakeHeadRecord(out CurrentEntry);
		if (CurrentRecord == null)
		{
			ShowEmptyState();
			return;
		}

		CardCenterNode.Visible = true;
		EmptyStateNode.Visible = false;
		RenderRound(Math.Clamp(CurrentRecord.Round, 1, 3));
	}

	private void UpdateStats()
	{
		var UnlearnedCount = BuildLearningCandidates().Count;
		var UnreviewedCount = LearningManagerNode.CountByStatus(LearningManager.StatusUnreviewed);
		var MasteredCount = LearningManagerNode.CountByStatus(LearningManager.StatusMastered);
		StatsLabelNode.Text = $"未学习 {UnlearnedCount} · 未复习 {UnreviewedCount} · 已熟记 {MasteredCount}";
	}

	// 取队头的单词：确保有学习记录与词条，缺失时出队继续取下一个。
	private LearningRecord TakeHeadRecord(out DictionaryEntry Entry)
	{
		Entry = null;
		while (SessionQueue.Count > 0)
		{
			var Headword = SessionQueue[0];
			var Record = FindRecord(Headword);
			if (Record == null)
			{
				LearningManagerNode.AddWord(Headword);
				Record = FindRecord(Headword);
			}

			if (Record != null && TryGetEntry(Headword, out Entry))
				return Record;

			SessionQueue.RemoveAt(0);
		}
		return null;
	}

	private LearningRecord FindRecord(string Headword)
	{
		foreach (var Record in LearningManagerNode.Words)
		{
			if (Record != null && string.Equals(Record.Headword, Headword, StringComparison.OrdinalIgnoreCase))
				return Record;
		}
		return null;
	}

	// 维护学习队列：队头出队单词，答完未满三轮回到队尾，满三轮出队并补新词。
	private void EnsureSessionQueue()
	{
		var Key = BuildQueueKey();
		if (!string.Equals(Key, SessionQueueKey, StringComparison.Ordinal))
		{
			SessionQueue.Clear();
			SessionQueueKey = Key;
		}

		// 移除已学完（未复习/已熟记）或词条已不存在的单词。
		for (var Index = SessionQueue.Count - 1; Index >= 0; Index--)
		{
			var Word = SessionQueue[Index];
			if (!IsUnlearned(Word) || !TryGetEntry(Word, out _))
				SessionQueue.RemoveAt(Index);
		}

		FillSessionQueue();
	}

	// 补足队列：按顺序取第一个未学习的词，随机则从候选里随机抽。
	private void FillSessionQueue()
	{
		if (SessionQueue.Count >= SessionQueueSize)
			return;

		var Candidates = BuildLearningCandidates();
		var Queued = new HashSet<string>(SessionQueue, StringComparer.OrdinalIgnoreCase);
		Candidates.RemoveAll(Word => Queued.Contains(Word));

		if (ReviewConfigNode.LearningOrder == ReviewConfig.LearningRandom)
			Shuffle(Candidates);

		foreach (var Candidate in Candidates)
		{
			if (SessionQueue.Count >= SessionQueueSize)
				break;
			SessionQueue.Add(Candidate);
		}
	}

	// 答完队头：满三轮直接出队并补新词，否则回到队尾。
	private void AdvanceQueue(bool Finished)
	{
		if (SessionQueue.Count == 0)
			return;

		var Headword = SessionQueue[0];
		SessionQueue.RemoveAt(0);
		if (!Finished)
			SessionQueue.Add(Headword);
		FillSessionQueue();
	}

	// 单词是否仍属于未学习状态（含学习进行中、尚无记录）。
	private bool IsUnlearned(string Headword)
	{
		var Record = FindRecord(Headword);
		return Record == null || Record.Status == LearningManager.StatusUnlearned;
	}

	private string BuildQueueKey()
	{
		var ActiveId = DictionaryStoreNode.ActiveDictionary?.Id ?? string.Empty;
		return $"{ActiveId}|{ReviewConfigNode.IncludeMyDictionary}";
	}

	// 待学习词表：当前词典；开启选项时再并入「我的词典」。学过的单词不再进入。
	private List<string> BuildLearningCandidates()
	{
		var Learned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var Record in LearningManagerNode.Words)
		{
			if (Record != null && Record.Status != LearningManager.StatusUnlearned)
				Learned.Add(Record.Headword);
		}

		var Active = DictionaryStoreNode.ActiveDictionary;
		var Sources = new List<string>();
		if (Active != null)
			Sources.AddRange(Active.Words);

		var DefaultDictionary = DictionaryStoreNode.DefaultDictionary;
		if (ReviewConfigNode.IncludeMyDictionary
			&& DefaultDictionary != null
			&& (Active == null || DefaultDictionary.Id != Active.Id))
		{
			Sources.AddRange(DefaultDictionary.Words);
		}

		var Candidates = new List<string>();
		var Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var RawHeadword in Sources)
		{
			var Headword = (RawHeadword ?? string.Empty).Trim();
			if (Headword.Length == 0 || !Seen.Add(Headword) || Learned.Contains(Headword))
				continue;
			if (TryGetEntry(Headword, out _))
				Candidates.Add(Headword);
		}
		return Candidates;
	}

	private bool TryGetEntry(string Headword, out DictionaryEntry Entry)
	{
		Entry = null;
		var Key = (Headword ?? string.Empty).Trim().ToLowerInvariant();
		if (Key.Length == 0)
			return false;
		return DictionaryStoreNode.Entries.TryGetValue(Key, out Entry) && Entry != null;
	}

	private void ShowEmptyState()
	{
		CardCenterNode.Visible = false;
		EmptyStateNode.Visible = true;

		var Active = DictionaryStoreNode.ActiveDictionary;
		var DefaultDictionary = DictionaryStoreNode.DefaultDictionary;
		var HasAnyWords = (Active?.Words.Count ?? 0) > 0
			|| (ReviewConfigNode.IncludeMyDictionary && (DefaultDictionary?.Words.Count ?? 0) > 0);

		if (!HasAnyWords)
		{
			EmptyTitleNode.Text = "还没有可学习的词表";
			EmptyHintNode.Text = "请先在「词典」页导入词典，学习会按照导入的词表进行。";
		}
		else
		{
			EmptyTitleNode.Text = "本次学习完成";
			EmptyHintNode.Text = "当前词表中的单词都已学完，可以到「复习」页巩固，或切换到其他词典继续学习。";
		}
	}

	// ==================== 三轮学习流程 ====================

	private void RenderRound(int Round)
	{
		SetFeedback(string.Empty, ColorMuted);
		ContinueButtonNode.Visible = false;
		MeaningPanelNode.Visible = false;
		IsAnswered = false;
		CurrentRound = Round;

		switch (Round)
		{
			case 2:
				RenderRoundTwo();
				break;
			case 3:
				RenderRoundThree();
				break;
			default:
				RenderRoundOne();
				break;
		}
	}

	private void RenderRoundOne()
	{
		RoundLabelNode.Text = "第 1 轮 / 共 3 轮 · 选出正确的中文释义";
		WordLabelNode.Visible = true;
		WordLabelNode.Text = CurrentEntry.Headword;
		DetailLabelNode.Visible = false;
		DetailLabelNode.Text = string.Empty;

		var Correct = GetPrimaryTranslation(CurrentEntry);
		if (Correct.Length == 0)
			Correct = "（暂无释义）";
		CorrectOptionText = Correct;

		var Options = BuildOptions(Correct);
		for (var Index = 0; Index < OptionButtons.Length; Index++)
		{
			var OptionButton = OptionButtons[Index];
			OptionButton.Visible = Index < Options.Count;
			OptionButton.Text = Index < Options.Count ? Options[Index] : string.Empty;
			OptionButton.Disabled = false;
			OptionButton.RemoveThemeColorOverride("font_color");
		}

		OptionsContainerNode.Visible = true;
		ChoiceContainerNode.Visible = false;
	}

	private void OnRoundOneOptionPressed(Button ClickedButton)
	{
		if (IsAnswered)
			return;
		IsAnswered = true;
		DisableAnswerButtons();

		if (ClickedButton.Text == CorrectOptionText)
		{
			ClickedButton.AddThemeColorOverride("font_color", ColorSuccess);
			SetFeedback("回答正确，进入第 2 轮。", ColorSuccess);
			LearningManagerNode.SetRound(CurrentRecord.Headword, 2);
		}
		else
		{
			ClickedButton.AddThemeColorOverride("font_color", ColorError);
			HighlightCorrectOption();
			SetFeedback($"回答错误，正确答案是「{CorrectOptionText}」。继续巩固第 1 轮。", ColorError);
			LearningManagerNode.ResetToFirstRound(CurrentRecord.Headword);
			LearningManagerNode.RecordMistake(CurrentRecord.Headword);
			UpdateStats();
		}

		// 未满三轮，单词回到队尾。
		AdvanceQueue(false);
		ShowMeaningReveal();
		ShowContinueButton("继续");
	}

	private void RenderRoundTwo()
	{
		RoundLabelNode.Text = "第 2 轮 / 共 3 轮 · 看英文判断是否认识";
		WordLabelNode.Visible = true;
		WordLabelNode.Text = CurrentEntry.Headword;
		DetailLabelNode.Visible = false;
		DetailLabelNode.Text = string.Empty;

		HideOptionsContainer();
	}

	private void OnRoundTwoAnswer(bool Know)
	{
		if (IsAnswered)
			return;
		IsAnswered = true;
		DisableAnswerButtons();

		if (Know)
		{
			LearningManagerNode.SetRound(CurrentRecord.Headword, 3);
			SetFeedback("很好，进入第 3 轮。", ColorSuccess);
		}
		else
		{
			LearningManagerNode.ResetToFirstRound(CurrentRecord.Headword);
			LearningManagerNode.RecordMistake(CurrentRecord.Headword);
			UpdateStats();
			SetFeedback("已重置到第 1 轮，重新开始记忆。", ColorError);
		}

		// 未满三轮，单词回到队尾。
		AdvanceQueue(false);
		ShowMeaningReveal();
		ShowContinueButton("继续");
	}

	private void RenderRoundThree()
	{
		RoundLabelNode.Text = "第 3 轮 / 共 3 轮 · 根据音标和释义回想单词";
		WordLabelNode.Visible = false;
		WordLabelNode.Text = string.Empty;
		DetailLabelNode.Visible = true;
		DetailLabelNode.Text = BuildDetailText();

		HideOptionsContainer();
	}

	private void OnRoundThreeAnswer(bool Know)
	{
		if (IsAnswered)
			return;
		IsAnswered = true;
		DisableAnswerButtons();

		if (Know)
		{
			LearningManagerNode.MarkUnreviewed(CurrentRecord.Headword);
			// 三轮完成，单词出队并补一个新词到队尾。
			AdvanceQueue(true);
			UpdateStats();
			SetFeedback("三轮完成，已放入复习池（未复习）。", ColorSuccess);
			ShowMeaningReveal();
			ShowContinueButton("下一个单词");
		}
		else
		{
			LearningManagerNode.ResetToFirstRound(CurrentRecord.Headword);
			LearningManagerNode.RecordMistake(CurrentRecord.Headword);
			AdvanceQueue(false);
			UpdateStats();
			SetFeedback("已重置到第 1 轮，重新开始记忆。", ColorError);
			ShowMeaningReveal();
			ShowContinueButton("继续");
		}
	}

	private void OnChoicePressed(bool Know)
	{
		if (CurrentRound == 3)
			OnRoundThreeAnswer(Know);
		else
			OnRoundTwoAnswer(Know);
	}

	private void HideOptionsContainer()
	{
		OptionsContainerNode.Visible = false;
		ChoiceContainerNode.Visible = true;
		KnowButtonNode.Disabled = false;
		UnknownButtonNode.Disabled = false;
	}

	private void OnContinuePressed()
	{
		Refresh();
	}

	// 答题后展示一次词义页：不论对错，都先把当前单词的意思完整呈现出来。
	private void ShowMeaningReveal()
	{
		WordLabelNode.Visible = false;
		DetailLabelNode.Visible = false;
		OptionsContainerNode.Visible = false;
		ChoiceContainerNode.Visible = false;

		MeaningPanelNode.Bind(CurrentEntry);
		MeaningPanelNode.Visible = true;
	}

	// ==================== 题目生成 ====================

	private List<string> BuildOptions(string Correct)
	{
		var Pool = new List<string>();
		foreach (var Other in DictionaryStoreNode.Entries.Values)
		{
			if (Other == null)
				continue;
			if (string.Equals(Other.Headword, CurrentEntry.Headword, StringComparison.OrdinalIgnoreCase))
				continue;

			var Translation = GetPrimaryTranslation(Other);
			if (Translation.Length == 0 || IsOverlapping(Translation, Correct))
				continue;
			if (!Pool.Contains(Translation))
				Pool.Add(Translation);
		}

		Shuffle(Pool);

		var Result = new List<string>();
		foreach (var Translation in Pool)
		{
			if (Result.Count >= 3)
				break;
			Result.Add(Translation);
		}

		foreach (var Fallback in FallbackTranslations)
		{
			if (Result.Count >= 3)
				break;
			if (IsOverlapping(Fallback, Correct) || Result.Contains(Fallback))
				continue;
			Result.Add(Fallback);
		}

		Result.Add(Correct);
		Shuffle(Result);
		return Result;
	}

	private string BuildDetailText()
	{
		var Lines = new List<string>();
		if (!string.IsNullOrWhiteSpace(CurrentEntry.Phonetic))
			Lines.Add(CurrentEntry.Phonetic.Trim());

		var Translations = new List<string>();
		foreach (var Sense in CurrentEntry.Senses ?? new List<DictionarySense>())
		{
			if (Sense == null || string.IsNullOrWhiteSpace(Sense.Translation))
				continue;
			var Text = Sense.Translation.Trim();
			if (!Translations.Contains(Text))
				Translations.Add(Text);
		}
		if (Translations.Count > 0)
			Lines.Add(string.Join("；", Translations));
		return string.Join("\n", Lines);
	}

	private static string GetPrimaryTranslation(DictionaryEntry Entry)
	{
		if (Entry?.Senses != null)
		{
			foreach (var Sense in Entry.Senses)
			{
				if (Sense != null && !string.IsNullOrWhiteSpace(Sense.Translation))
					return Sense.Translation.Trim();
			}
		}
		return string.Empty;
	}

	// 释义互相包含时视为同一个意思，避免出现“苹果”和“苹果；苹果树”同时作为正确项与干扰项。
	private static bool IsOverlapping(string A, string B)
	{
		if (string.IsNullOrEmpty(A) || string.IsNullOrEmpty(B))
			return false;
		return A == B || A.Contains(B, StringComparison.Ordinal) || B.Contains(A, StringComparison.Ordinal);
	}

	private void Shuffle<T>(List<T> Items)
	{
		for (var Index = Items.Count - 1; Index > 0; Index--)
		{
			var SwapIndex = Rng.RandiRange(0, Index);
			(Items[Index], Items[SwapIndex]) = (Items[SwapIndex], Items[Index]);
		}
	}

	// ==================== 按钮状态 ====================

	private void HighlightCorrectOption()
	{
		foreach (var OptionButton in OptionButtons)
		{
			if (OptionButton.Visible && OptionButton.Text == CorrectOptionText)
				OptionButton.AddThemeColorOverride("font_color", ColorSuccess);
		}
	}

	private void DisableAnswerButtons()
	{
		foreach (var OptionButton in OptionButtons)
			OptionButton.Disabled = true;
		KnowButtonNode.Disabled = true;
		UnknownButtonNode.Disabled = true;
	}

	// ==================== 提示信息 ====================

	private void SetFeedback(string Text, Color TextColor)
	{
		FeedbackLabelNode.Text = Text;
		FeedbackLabelNode.AddThemeColorOverride("font_color", TextColor);
	}

	private void ShowContinueButton(string Text)
	{
		ContinueButtonNode.Text = Text;
		ContinueButtonNode.Visible = true;
	}
}
