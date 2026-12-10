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

	// 进入页面时的开始面板：只显示标题、未学习数量与「开始学习」按钮。
	[Export] public Control IntroPanelNode { get; set; }
	// 未学习数量标签。
	[Export] public Label StatsLabelNode { get; set; }
	// 「开始学习」按钮。
	[Export] public Button StartButtonNode { get; set; }
	// 学习区域根节点：开始学习后整块显示。
	[Export] public Control SessionRootNode { get; set; }
	// 进度圆圈与「忘」按钮所在的行：空状态时隐藏。
	[Export] public Control ProgressRowNode { get; set; }
	// 第 1 轮进度圆圈。
	[Export] public Button ProgressCircle1Node { get; set; }
	// 第 2 轮进度圆圈。
	[Export] public Button ProgressCircle2Node { get; set; }
	// 第 3 轮进度圆圈。
	[Export] public Button ProgressCircle3Node { get; set; }
	// 「忘」按钮：按答错处理并重置进度。
	[Export] public Button ForgotButtonNode { get; set; }
	// 轮次提示标签：显示当前轮次的作答要求。
	[Export] public Label RoundLabelNode { get; set; }
	// 单词标签：显示待学习的英文单词。
	[Export] public Label WordLabelNode { get; set; }
	// 详情标签：显示音标与释义等提示信息。
	[Export] public Label DetailLabelNode { get; set; }
	// 反馈标签：显示答题对错提示。
	[Export] public Label FeedbackLabelNode { get; set; }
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
	// 进度圆圈按钮数组：按轮次顺序排列。
	private Button[] ProgressCircles;

	// ==================== 自动加载 ====================

	// 学习管理节点：读写学习进度与轮次。
	private LearningManager LearningManagerNode;
	// 词典存储节点：提供词条内容与学习词表。
	private DictionaryStore DictionaryStoreNode;
	// 复习配置节点：决定学习顺序为随机还是顺序。
	private ReviewConfig ReviewConfigNode;
	// 应用内对话框（自动加载单例）：调整进度与「忘」操作前确认。
	private GlassDialog DialogNode;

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
	// 当前单词已经通过的轮次数：决定进度圆圈打勾的数量。
	private int PassedRounds;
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

		ProgressCircles = new[]
		{
			ProgressCircle1Node,
			ProgressCircle2Node,
			ProgressCircle3Node,
		};
		for (var Index = 0; Index < ProgressCircles.Length; Index++)
		{
			var Round = Index + 1;
			ProgressCircles[Index].Pressed += () => OnProgressCirclePressed(Round);
		}

		ForgotButtonNode.Pressed += OnForgotPressed;
		StartButtonNode.Pressed += OnStartPressed;

		LearningManagerNode = GetNode<LearningManager>("/root/LearningManager");
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		ReviewConfigNode = GetNode<ReviewConfig>("/root/ReviewConfig");
		DialogNode = GetNode<GlassDialog>("/root/GlassDialog");

		Rng.Randomize();
		ContinueButtonNode.Pressed += OnContinuePressed;

		Refresh();
	}

	// ==================== 界面刷新 ====================

	// 切入学习页时只显示开始面板：标题、未学习数量与「开始学习」按钮。
	public void Refresh()
	{
		UpdateStats();
		IntroPanelNode.Visible = true;
		SessionRootNode.Visible = false;
	}

	// 点击「开始学习」：隐藏开始面板，整块区域切换为学习内容。
	private void OnStartPressed()
	{
		IntroPanelNode.Visible = false;
		SessionRootNode.Visible = true;
		RenderNextWord();
	}

	// 渲染队列中的下一个单词；队列为空时显示空状态。
	private void RenderNextWord()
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
		ProgressRowNode.Visible = true;
		RenderRound(Math.Clamp(CurrentRecord.Round, 1, 3));
		// 换词时让整张学习卡片淡入，避免内容瞬切。
		UiMotion.FadeIn(CardCenterNode, 0.2f);
	}

	private void UpdateStats()
	{
		var UnlearnedCount = BuildLearningCandidates().Count;
		StatsLabelNode.Text = $"未学习 {UnlearnedCount} 个单词";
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
		ProgressRowNode.Visible = false;
		EmptyStateNode.Visible = true;
		UiMotion.FadeIn(EmptyStateNode, 0.2f);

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
		// 进入第 N 轮时，前 N-1 轮视为已通过。
		PassedRounds = Round - 1;
		UpdateProgressCircles();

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
		RoundLabelNode.Text = "选出正确的中文释义";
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
			UiMotion.ResetAnswer(OptionButton);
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
			UiMotion.MarkAnswer(ClickedButton, true);
			SetFeedback("回答正确，进入第 2 轮。", ColorSuccess);
			LearningManagerNode.SetRound(CurrentRecord.Headword, 2);
			PassedRounds = 1;
		}
		else
		{
			UiMotion.MarkAnswer(ClickedButton, false);
			UiMotion.Shake(ClickedButton);
			HighlightCorrectOption();
			SetFeedback($"回答错误，正确答案是「{CorrectOptionText}」。继续巩固第 1 轮。", ColorError);
			LearningManagerNode.ResetToFirstRound(CurrentRecord.Headword);
			LearningManagerNode.RecordMistake(CurrentRecord.Headword);
			UpdateStats();
			PassedRounds = 0;
		}

		UpdateProgressCircles();

		// 未满三轮，单词回到队尾。
		AdvanceQueue(false);
		ShowMeaningReveal();
		ShowContinueButton("继续");
	}

	private void RenderRoundTwo()
	{
		RoundLabelNode.Text = "看英文判断是否认识";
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
			PassedRounds = 2;
		}
		else
		{
			LearningManagerNode.ResetToFirstRound(CurrentRecord.Headword);
			LearningManagerNode.RecordMistake(CurrentRecord.Headword);
			UpdateStats();
			SetFeedback("已重置到第 1 轮，重新开始记忆。", ColorError);
			PassedRounds = 0;
		}

		UpdateProgressCircles();

		// 未满三轮，单词回到队尾。
		AdvanceQueue(false);
		ShowMeaningReveal();
		ShowContinueButton("继续");
	}

	private void RenderRoundThree()
	{
		RoundLabelNode.Text = "根据音标和释义回想单词";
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
			PassedRounds = 3;
			UpdateProgressCircles();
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
			PassedRounds = 0;
			UpdateProgressCircles();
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
		RenderNextWord();
	}

	// ==================== 进度圆圈与「忘」 ====================

	// 按当前通过轮次刷新三个圆圈：已通过的打勾，当前轮次高亮，其余保持待完成。
	private void UpdateProgressCircles()
	{
		if (ProgressCircles == null)
			return;

		for (var Index = 0; Index < ProgressCircles.Length; Index++)
		{
			var Round = Index + 1;
			var Circle = ProgressCircles[Index];
			var IsDone = Round <= PassedRounds;
			var IsCurrent = Round == CurrentRound && !IsDone;

			Circle.Text = IsDone ? "✓" : string.Empty;
			Circle.TooltipText = Round == 3
				? "第 3 轮：点击标记为已会并跳过这个单词"
				: $"第 {Round} 轮：点击把学习进度改为第 {Round} 轮";
			ApplyCircleStyle(Circle, IsDone, IsCurrent);
		}
	}

	// 圆圈样式与全局玻璃按钮保持一致：半透明底 + 细描边，通过染色区分状态，不做厚重高亮。
	private static void ApplyCircleStyle(Button Circle, bool IsDone, bool IsCurrent)
	{
		var Accent = Color.FromHtml("#7aa2f7");
		var Success = ColorSuccess;

		// 未完成时的默认底与描边，取自全局按钮样式。
		var Tint = IsDone
			? Success
			: IsCurrent
				? Accent
				: Colors.White;
		var BaseAlpha = IsDone || IsCurrent ? 0.16f : 0.12f;
		var BorderAlpha = IsDone || IsCurrent ? 0.5f : 0.24f;

		var Normal = CreateCircleStyle(
			new Color(Tint.R, Tint.G, Tint.B, BaseAlpha),
			new Color(Tint.R, Tint.G, Tint.B, BorderAlpha));
		var Hover = CreateCircleStyle(
			new Color(Tint.R, Tint.G, Tint.B, BaseAlpha + 0.08f),
			new Color(Tint.R, Tint.G, Tint.B, Mathf.Min(BorderAlpha + 0.14f, 0.72f)));
		var Pressed = CreateCircleStyle(
			new Color(Tint.R, Tint.G, Tint.B, BaseAlpha + 0.14f),
			new Color(Tint.R, Tint.G, Tint.B, Mathf.Min(BorderAlpha + 0.2f, 0.8f)));

		Circle.AddThemeStyleboxOverride("normal", Normal);
		Circle.AddThemeStyleboxOverride("hover", Hover);
		Circle.AddThemeStyleboxOverride("pressed", Pressed);
		Circle.AddThemeStyleboxOverride("disabled", Normal);
		Circle.AddThemeStyleboxOverride("focus", Normal);

		var FontColor = IsDone
			? Success
			: IsCurrent
				? new Color(0.8f, 0.87f, 1f, 0.95f)
				: new Color(1f, 1f, 1f, 0.5f);
		foreach (var ColorName in new[]
		{
			"font_color", "font_hover_color", "font_pressed_color", "font_disabled_color", "font_focus_color",
		})
			Circle.AddThemeColorOverride(ColorName, FontColor);
	}

	// 生成圆形按钮底：内边距归零以保证勾选居中。
	// 圆角取 13 而不是正方形边长的一半 14：Godot 在圆角恰好等于半边长时，
	// 带边框的圆角矩形会沿中线出现一条接缝，并让四角出现亮点。
	private static StyleBoxFlat CreateCircleStyle(Color Bg, Color Border)
	{
		return new StyleBoxFlat
		{
			BgColor = Bg,
			BorderColor = Border,
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 13,
			CornerRadiusTopRight = 13,
			CornerRadiusBottomLeft = 13,
			CornerRadiusBottomRight = 13,
			ContentMarginLeft = 0f,
			ContentMarginTop = 0f,
			ContentMarginRight = 0f,
			ContentMarginBottom = 0f,
		};
	}

	// 点击圆圈：确认后把当前单词的学习进度改为该轮次；第 3 轮代表已经会了，直接跳过。
	private void OnProgressCirclePressed(int Round)
	{
		if (CurrentRecord == null || IsAnswered)
			return;

		var Headword = CurrentRecord.Headword;
		var Message = Round == 3
			? $"确定把「{Headword}」标记为已会并跳过剩余学习吗？\n标记后会直接进入复习池。"
			: $"确定把「{Headword}」的学习进度改为第 {Round} 轮吗？";

		DialogNode.ShowConfirm(
			$"调整学习进度 · {Headword}",
			Message,
			"确定",
			() => ApplyProgressRound(Round));
	}

	// 应用手动选择的学习进度。
	private void ApplyProgressRound(int Round)
	{
		if (CurrentRecord == null)
			return;

		var Headword = CurrentRecord.Headword;
		if (Round >= 3)
		{
			// 第三个圈代表已经会了：直接标记完成并跳过这个单词。
			LearningManagerNode.MarkUnreviewed(Headword);
			AdvanceQueue(true);
			RenderNextWord();
			SetFeedback($"已把「{Headword}」标记为已会，已跳过。", ColorSuccess);
			return;
		}

		LearningManagerNode.SetRound(Headword, Round);
		RenderRound(Round);
	}

	// 点击「忘」：确认后按答错处理，进度重置到第 1 轮。
	private void OnForgotPressed()
	{
		if (CurrentRecord == null || IsAnswered)
			return;

		var Headword = CurrentRecord.Headword;
		DialogNode.ShowConfirm(
			"忘记了这个单词？",
			$"确定忘记「{Headword}」吗？\n会按答错处理，学习进度重置到第 1 轮。",
			"忘记",
			ApplyForgot);
	}

	// 按答错处理当前单词：重置轮次、记录错词，并展示词义。
	private void ApplyForgot()
	{
		if (CurrentRecord == null)
			return;

		IsAnswered = true;
		DisableAnswerButtons();
		PassedRounds = 0;
		UpdateProgressCircles();

		LearningManagerNode.ResetToFirstRound(CurrentRecord.Headword);
		LearningManagerNode.RecordMistake(CurrentRecord.Headword);
		UpdateStats();
		SetFeedback("已按答错处理，学习进度重置到第 1 轮。", ColorError);

		// 未满三轮，单词回到队尾。
		AdvanceQueue(false);
		ShowMeaningReveal();
		ShowContinueButton("继续");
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
