using System;
using System.Collections.Generic;
using Godot;

// 复习页：按偏好设置中的复习模式以队列方式逐词复习。
// 不认识的单词会在本页就地按学习流程（三轮）学一遍，完成后进入明天的复习池。
public partial class ReviewView : VBoxContainer
{
	// ==================== 常量 ====================

	// 次要文字的灰色。
	private static readonly Color ColorMuted = Color.FromHtml("#9aa4b8");
	// 成功/正确提示的绿色。
	private static readonly Color ColorSuccess = Color.FromHtml("#7fd28a");
	// 失败/答错提示的红色。
	private static readonly Color ColorError = Color.FromHtml("#f28b82");

	// 备用释义池：干扰项不足时补充的常见中文释义。
	private static readonly string[] FallbackTranslations =
	{
		"苹果", "书本", "奔跑", "快乐", "天气", "朋友", "学习", "时间", "城市", "音乐",
	};

	// ==================== 节点引用（在场景中赋值） ====================

	// 顶部统计文本（今日错词与待复习数量）。
	[Export] public Label StatsLabelNode { get; set; }

	// 答题会话面板。
	[Export] public Control SessionPanelNode { get; set; }
	// 当前进度文本（第几个/共几个）。
	[Export] public Label ProgressLabelNode { get; set; }
	// 结束复习按钮。
	[Export] public Button EndButtonNode { get; set; }
	// 当前复习的英文单词。
	[Export] public Label SessionWordLabelNode { get; set; }
	// 答题提示文字。
	[Export] public Label SessionHintLabelNode { get; set; }
	// 第 3 轮展示的音标与释义提示。
	[Export] public Label DetailLabelNode { get; set; }
	// 第 1 轮的四选一容器。
	[Export] public VBoxContainer OptionsContainerNode { get; set; }
	// 第 1 轮的释义选项按钮。
	[Export] public Button OptionButton1Node { get; set; }
	// 第 1 轮的释义选项按钮。
	[Export] public Button OptionButton2Node { get; set; }
	// 第 1 轮的释义选项按钮。
	[Export] public Button OptionButton3Node { get; set; }
	// 第 1 轮的释义选项按钮。
	[Export] public Button OptionButton4Node { get; set; }
	// “认识/不认识”按钮容器。
	[Export] public VBoxContainer ChoicesContainerNode { get; set; }
	// “认识”按钮。
	[Export] public Button KnowButtonNode { get; set; }
	// “不认识”按钮。
	[Export] public Button UnknownButtonNode { get; set; }
	// 答题后的反馈文字。
	[Export] public Label SessionFeedbackLabelNode { get; set; }
	// 词义展示面板（与词典页共用预制件）。
	[Export] public WordDetail MeaningPanelNode { get; set; }
	// 继续/下一个单词按钮。
	[Export] public Button ContinueButtonNode { get; set; }

	// 复习结果面板。
	[Export] public Control ResultPanelNode { get; set; }
	// 结果标题。
	[Export] public Label ResultTitleNode { get; set; }
	// 结果统计说明。
	[Export] public Label ResultHintNode { get; set; }
	// 重新检查按钮。
	[Export] public Button BackButtonNode { get; set; }

	// ==================== 自动加载 ====================

	// 学习记录管理器（自动加载单例）。
	private LearningManager LearningManagerNode;
	// 词典数据存储（自动加载单例）。
	private DictionaryStore DictionaryStoreNode;
	// 复习偏好配置（自动加载单例）。
	private ReviewConfig ReviewConfigNode;

	// ==================== 状态 ====================

	// 本次复习的单词队列。
	private readonly List<string> Queue = new();
	// 队列中当前单词的索引。
	private int QueueIndex;
	// 本轮已答“认识”的单词数量。
	private int KnownCount;
	// 当前正在处理的词典条目。
	private DictionaryEntry CurrentEntry;
	// 当前单词是否已作答，避免重复提交。
	private bool IsAnswered;

	// 是否处于“就地学习”流程中。
	private bool IsLearningInline;
	// 就地学习的当前轮次（1~3）。
	private int LearningRound;
	// 作答后继续时进入的学习轮次；0 表示该词学习完成，回到复习队列。
	private int PendingNextRound;
	// 第 1 轮的正确释义文本。
	private string CorrectOptionText = string.Empty;
	// 选项按钮数组，便于统一设置状态。
	private Button[] OptionButtons;
	// 随机数生成器：用于打乱选项。
	private readonly RandomNumberGenerator Rng = new();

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
			OptionButton.Pressed += () => OnOptionPressed(OptionButton);

		KnowButtonNode.Pressed += () => OnAnswer(true);
		UnknownButtonNode.Pressed += () => OnAnswer(false);
		ContinueButtonNode.Pressed += OnContinuePressed;
		EndButtonNode.Pressed += EndSession;
		BackButtonNode.Pressed += Refresh;

		LearningManagerNode = GetNode<LearningManager>("/root/LearningManager");
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		ReviewConfigNode = GetNode<ReviewConfig>("/root/ReviewConfig");

		Rng.Randomize();
		Refresh();
	}

	// ==================== 会话启动 ====================

	// 进入复习页即按偏好设置中的模式开始，不再显示模式选择。
	public void Refresh()
	{
		UpdateStats();
		ResultPanelNode.Visible = false;
		SessionPanelNode.Visible = false;

		StartSession(ReviewConfigNode.ReviewMode);
	}

	private void StartSession(int Mode)
	{
		var Records = Mode == ReviewConfig.ReviewModeMistake
			? LearningManagerNode.GetMistakeRecords()
			: LearningManagerNode.GetFullReviewRecords();

		Queue.Clear();
		// 用于去除重复的单词，忽略大小写。
		var Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var Record in Records)
		{
			if (Record == null || !Seen.Add(Record.Headword))
				continue;
			Queue.Add(Record.Headword);
		}

		var Limit = ReviewConfigNode.DailyLimit;
		if (Limit > 0 && Queue.Count > Limit)
			Queue.RemoveRange(Limit, Queue.Count - Limit);

		if (Queue.Count == 0)
		{
			ShowEmptyState(Mode);
			return;
		}

		QueueIndex = 0;
		KnownCount = 0;
		IsAnswered = false;
		IsLearningInline = false;
		PendingNextRound = 0;

		SessionPanelNode.Visible = true;
		ResultPanelNode.Visible = false;

		RenderReviewWord();
	}

	// ==================== 复习队列 ====================

	// 渲染队列中的当前单词：先做一次认识/不认识判断。
	private void RenderReviewWord()
	{
		if (!FindCurrentEntry())
		{
			ShowCompletion();
			return;
		}

		IsAnswered = false;
		IsLearningInline = false;
		PendingNextRound = 0;
		LearningRound = 0;

		ProgressLabelNode.Text = $"第 {QueueIndex + 1} / {Queue.Count} 个";
		SessionWordLabelNode.Text = CurrentEntry.Headword;
		SessionWordLabelNode.Visible = true;
		SessionHintLabelNode.Visible = true;
		SessionHintLabelNode.Text = "看英文回想中文，然后选择是否认识。不认识的词会先按学习流程学一遍。";
		DetailLabelNode.Visible = false;
		DetailLabelNode.Text = string.Empty;

		OptionsContainerNode.Visible = false;
		ChoicesContainerNode.Visible = true;
		KnowButtonNode.Disabled = false;
		UnknownButtonNode.Disabled = false;
		SetFeedback(string.Empty, ColorMuted);

		MeaningPanelNode.Visible = false;
		ContinueButtonNode.Visible = false;
		ContinueButtonNode.Text = "继续";
		// 换词时让复习面板淡入，避免内容瞬切。
		UiMotion.FadeIn(SessionPanelNode, 0.18f);
	}

	private bool FindCurrentEntry()
	{
		while (QueueIndex < Queue.Count)
		{
			var Key = Queue[QueueIndex].Trim().ToLowerInvariant();
			if (DictionaryStoreNode.Entries.TryGetValue(Key, out var Entry) && Entry != null)
			{
				CurrentEntry = Entry;
				return true;
			}
			QueueIndex++;
		}
		return false;
	}

	// 认识/不认识：复习阶段直接判定；学习阶段则用于第 2、3 轮。
	private void OnAnswer(bool Known)
	{
		if (IsAnswered)
			return;
		if (IsLearningInline)
		{
			OnLearningChoice(Known);
			return;
		}

		IsAnswered = true;
		DisableAnswerButtons();

		if (Known)
		{
			LearningManagerNode.MarkReviewed(CurrentEntry.Headword, true);
			KnownCount++;
			SetFeedback("回答正确，这个单词已熟记。", ColorSuccess);
			ShowMeaningReveal();
			ContinueButtonNode.Text = QueueIndex + 1 >= Queue.Count ? "完成复习" : "下一个单词";
			ContinueButtonNode.Visible = true;
		}
		else
		{
			// 记录为今日错词，并重置为学习状态，在当前页面按三轮流程学一遍。
			LearningManagerNode.MarkReviewed(CurrentEntry.Headword, false);
			SetFeedback("这个词还不认识，先按学习流程学一遍，完成后进入明天的复习池。", ColorError);
			StartInlineLearning();
		}

		UpdateStats();
	}

	// ==================== 复习中的就地学习 ====================

	private void StartInlineLearning()
	{
		LearningManagerNode.RestartLearning(CurrentEntry.Headword);
		IsLearningInline = true;
		PendingNextRound = 0;
		RenderLearningRound(1);
	}

	private void RenderLearningRound(int Round)
	{
		IsAnswered = false;
		LearningRound = Round;
		PendingNextRound = 0;
		ContinueButtonNode.Visible = false;
		MeaningPanelNode.Visible = false;
		SetFeedback(string.Empty, ColorMuted);
		ProgressLabelNode.Text = $"第 {QueueIndex + 1} / {Queue.Count} 个 · 学习第 {Round} / 3 轮";

		SessionWordLabelNode.Visible = true;
		SessionHintLabelNode.Visible = true;
		DetailLabelNode.Visible = false;
		DetailLabelNode.Text = string.Empty;

		switch (Round)
		{
			case 2:
				RenderLearningRoundTwo();
				break;
			case 3:
				RenderLearningRoundThree();
				break;
			default:
				RenderLearningRoundOne();
				break;
		}

		// 进入下一轮时让面板淡入，弱化内容瞬切。
		UiMotion.FadeIn(SessionPanelNode, 0.18f);
	}

	private void RenderLearningRoundOne()
	{
		SessionHintLabelNode.Text = "第 1 轮 / 共 3 轮 · 选出正确的中文释义";
		SessionWordLabelNode.Text = CurrentEntry.Headword;
		DetailLabelNode.Visible = false;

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
			UiMotion.ResetAnswer(OptionButton);
		}

		OptionsContainerNode.Visible = true;
		ChoicesContainerNode.Visible = false;
	}

	private void RenderLearningRoundTwo()
	{
		SessionHintLabelNode.Text = "第 2 轮 / 共 3 轮 · 看英文判断是否认识";
		SessionWordLabelNode.Text = CurrentEntry.Headword;
		OptionsContainerNode.Visible = false;
		ChoicesContainerNode.Visible = true;
		KnowButtonNode.Disabled = false;
		UnknownButtonNode.Disabled = false;
	}

	private void RenderLearningRoundThree()
	{
		SessionHintLabelNode.Text = "第 3 轮 / 共 3 轮 · 根据音标和释义回想单词";
		SessionWordLabelNode.Visible = false;
		DetailLabelNode.Text = BuildDetailText();
		DetailLabelNode.Visible = true;
		OptionsContainerNode.Visible = false;
		ChoicesContainerNode.Visible = true;
		KnowButtonNode.Disabled = false;
		UnknownButtonNode.Disabled = false;
	}

	// 第 1 轮：四选一。
	private void OnOptionPressed(Button ClickedButton)
	{
		if (IsAnswered)
			return;
		IsAnswered = true;
		DisableAnswerButtons();

		if (ClickedButton.Text == CorrectOptionText)
		{
			UiMotion.MarkAnswer(ClickedButton, true);
			LearningManagerNode.SetRound(CurrentEntry.Headword, 2);
			PendingNextRound = 2;
			SetFeedback("回答正确，进入第 2 轮。", ColorSuccess);
		}
		else
		{
			UiMotion.MarkAnswer(ClickedButton, false);
			UiMotion.Shake(ClickedButton);
			HighlightCorrectOption();
			LearningManagerNode.ResetToFirstRound(CurrentEntry.Headword);
			LearningManagerNode.RecordMistake(CurrentEntry.Headword);
			PendingNextRound = 1;
			SetFeedback($"回答错误，正确答案是「{CorrectOptionText}」。继续巩固第 1 轮。", ColorError);
		}

		UpdateStats();
		ShowMeaningReveal();
		ContinueButtonNode.Text = "继续";
		ContinueButtonNode.Visible = true;
	}

	// 第 2、3 轮：认识/不认识。
	private void OnLearningChoice(bool Know)
	{
		if (IsAnswered)
			return;
		IsAnswered = true;
		DisableAnswerButtons();

		if (LearningRound == 2)
		{
			if (Know)
			{
				LearningManagerNode.SetRound(CurrentEntry.Headword, 3);
				PendingNextRound = 3;
				SetFeedback("很好，进入第 3 轮。", ColorSuccess);
			}
			else
			{
				LearningManagerNode.ResetToFirstRound(CurrentEntry.Headword);
				LearningManagerNode.RecordMistake(CurrentEntry.Headword);
				PendingNextRound = 1;
				SetFeedback("已重置到第 1 轮，重新开始记忆。", ColorError);
			}
		}
		else
		{
			if (Know)
			{
				// 三轮完成：退出今日队列，进入明天的复习池。
				LearningManagerNode.CompleteReviewLearning(CurrentEntry.Headword);
				PendingNextRound = 0;
				SetFeedback("三轮完成，已放入明天的复习池。", ColorSuccess);
			}
			else
			{
				LearningManagerNode.ResetToFirstRound(CurrentEntry.Headword);
				LearningManagerNode.RecordMistake(CurrentEntry.Headword);
				PendingNextRound = 1;
				SetFeedback("已重置到第 1 轮，重新开始记忆。", ColorError);
			}
		}

		UpdateStats();
		ShowMeaningReveal();
		ContinueButtonNode.Text = PendingNextRound == 0
			? (QueueIndex + 1 >= Queue.Count ? "完成复习" : "下一个单词")
			: "继续";
		ContinueButtonNode.Visible = true;
	}

	// ==================== 继续与结束 ====================

	private void OnContinuePressed()
	{
		if (IsLearningInline)
		{
			if (PendingNextRound > 0)
			{
				RenderLearningRound(PendingNextRound);
				return;
			}
			// 该词的三轮学习已完成，回到复习队列。
			IsLearningInline = false;
		}

		QueueIndex++;
		if (QueueIndex >= Queue.Count)
		{
			ShowCompletion();
			return;
		}
		RenderReviewWord();
	}

	// 主动结束本次复习：不重新开始，只展示本次结果。
	private void EndSession()
	{
		IsLearningInline = false;
		SessionPanelNode.Visible = false;
		ResultPanelNode.Visible = true;
		UiMotion.FadeIn(ResultPanelNode, 0.22f);
		ResultTitleNode.Text = "已结束本次复习";
		ResultHintNode.Text = $"本次共作答 {Math.Min(QueueIndex + 1, Queue.Count)} 个单词，认识 {KnownCount} 个。";
	}

	private void ShowCompletion()
	{
		IsLearningInline = false;
		UpdateStats();
		SessionPanelNode.Visible = false;
		ResultPanelNode.Visible = true;
		UiMotion.FadeIn(ResultPanelNode, 0.22f);
		ResultTitleNode.Text = "本轮复习完成";
		ResultHintNode.Text = $"共复习 {Queue.Count} 个单词，认识 {KnownCount} 个。不认识的单词已完成学习，明天会再次进入复习。";
	}

	// 当前模式下没有可复习的单词：给出提示，引导到设置页切换模式。
	private void ShowEmptyState(int Mode)
	{
		SessionPanelNode.Visible = false;
		ResultPanelNode.Visible = true;
		UiMotion.FadeIn(ResultPanelNode, 0.22f);
		ResultTitleNode.Text = "暂无可复习的单词";

		if (Mode == ReviewConfig.ReviewModeMistake)
		{
			ResultHintNode.Text = "当前没有到复习时间的错词。可以在「设置 → 偏好设置」中调整复习开始时间，或切换为全量复习。";
		}
		else
		{
			ResultHintNode.Text = "今天没有到期的复习单词。可以在「设置 → 偏好设置」中切换为错词复习，或先去学习新词。";
		}
	}

	// ==================== 词义展示 ====================

	private void ShowMeaningReveal()
	{
		SessionWordLabelNode.Visible = false;
		SessionHintLabelNode.Visible = false;
		DetailLabelNode.Visible = false;
		OptionsContainerNode.Visible = false;
		ChoicesContainerNode.Visible = false;

		MeaningPanelNode.Bind(CurrentEntry);
		MeaningPanelNode.Visible = true;
		// 词义面板带轻微缩放淡入。
		UiMotion.FadeIn(MeaningPanelNode, 0.24f, 0f, 0.97f);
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

	// 释义互相包含时视为同一个意思，避免正确项与干扰项重复。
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

	// ==================== 按钮与状态 ====================

	private void HighlightCorrectOption()
	{
		foreach (var OptionButton in OptionButtons)
		{
			if (OptionButton.Visible && OptionButton.Text == CorrectOptionText)
				UiMotion.MarkAnswer(OptionButton, true);
		}
	}

	private void DisableAnswerButtons()
	{
		foreach (var OptionButton in OptionButtons)
			OptionButton.Disabled = true;
		KnowButtonNode.Disabled = true;
		UnknownButtonNode.Disabled = true;
	}

	private void UpdateStats()
	{
		var Mistakes = LearningManagerNode.GetMistakeRecords();
		var Due = LearningManagerNode.GetFullReviewRecords();
		StatsLabelNode.Text = $"错词 {Mistakes.Count} · 待复习 {Due.Count}";
	}

	// ==================== 提示信息 ====================

	private void SetFeedback(string Text, Color TextColor)
	{
		SessionFeedbackLabelNode.Text = Text;
		SessionFeedbackLabelNode.AddThemeColorOverride("font_color", TextColor);
	}
}
