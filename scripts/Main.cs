using System;
using System.Collections.Generic;
using Godot;

public partial class Main : Control
{
	// ==================== 常量 ====================

	// 查询方向：英译中。
	private const string DirectionEnZh = "en_zh";
	// 查询方向：中译英。
	private const string DirectionZhEn = "zh_en";
	// 滑动手势的最小横向位移阈值（像素）。
	private const float SwipeThreshold = 80f;
	// 触摸拖动判定为滚动的最小位移（像素）。
	private const float DragDeadzone = 8f;

	// 单词卡片场景：用于渲染查询结果。
	private static readonly PackedScene WordCardScene = GD.Load<PackedScene>("res://scenes/WordCard.tscn");

	// ==================== 状态 ====================

	// 中文检测正则：用于自动判断查询方向。
	private readonly RegEx CjkRegex = new();
	// 当前正在查询的词条，AI 回调时使用。
	private string PendingQuery = string.Empty;
	// 当前查询方向，AI 回调时使用。
	private string PendingDirection = DirectionEnZh;
	// 是否正在跟踪当前手势。
	private bool GestureTracking;
	// 当前手势的累计位移。
	private Vector2 GestureTotal;
	// 是否有触摸手势正在进行：移动端会同时派发模拟鼠标事件，用它过滤掉重复事件。
	private bool TouchGestureActive;
	// 手势是否已判定为纵向滚动页面。
	private bool DragScrolling;
	// 手势起点下方的滚动容器，纵向拖动时直接驱使它滚动。
	private ScrollContainer GestureScroll;
	// 上一次手势事件的位置，用于计算位移（避免触摸与鼠标的位移缩放差异）。
	private Vector2 GestureLastPosition;
	// 手动滚动尚未应用的小数位移，避免逐帧取整导致滚动不跟手。
	private float ScrollRemainder;
	// 查询中占位卡片的呼吸动画。
	private Tween LoadingTween;

	// ==================== 节点引用（在场景中赋值） ====================

	// 搜索输入框。
	[Export] public LineEdit SearchInputNode { get; set; }
	// 搜索按钮。
	[Export] public Button SearchButtonNode { get; set; }
	// 查询方向选择下拉框。
	[Export] public OptionButton DirectionOptionNode { get; set; }
	// 状态标签：显示查询状态。
	[Export] public Label StatusLabelNode { get; set; }
	// 提示标签：显示操作提示。
	[Export] public Label HintLabelNode { get; set; }
	// 查询结果容器。
	[Export] public VBoxContainer ResultsContainerNode { get; set; }
	// 设置视图。
	[Export] public SettingsView SettingsViewNode { get; set; }

	// 导入按钮：打开导入面板。
	[Export] public Button ImportButtonNode { get; set; }
	// 词典视图：展示词典词表。
	[Export] public VBoxContainer DictionaryViewNode { get; set; }
	// 学习视图。
	[Export] public LearningView LearningViewNode { get; set; }
	// 复习视图。
	[Export] public ReviewView ReviewViewNode { get; set; }
	// 页面切换器：负责四个页面之间的切换动画。
	[Export] public PageSwitcher PageSwitcherNode { get; set; }
	// 词典页签按钮。
	[Export] public Button DictionaryTabButtonNode { get; set; }
	// 学习页签按钮。
	[Export] public Button LearningTabButtonNode { get; set; }
	// 复习页签按钮。
	[Export] public Button ReviewTabButtonNode { get; set; }
	// 设置页签按钮。
	[Export] public Button SettingsTabButtonNode { get; set; }
	// 导入面板。
	[Export] public ImportPanel ImportPanelNode { get; set; }
	// 背景图片节点。
	[Export] public TextureRect BackgroundImageNode { get; set; }
	// 背景颜色节点：无背景图时显示纯色。
	[Export] public ColorRect BackgroundColorNode { get; set; }

	// ==================== 自动加载 ====================

	// API 配置节点：判断是否已配置接口。
	private ApiConfig ApiConfigNode;
	// 词典存储节点：查询与保存词条。
	private DictionaryStore DictionaryStoreNode;
	// 词典来源节点：内置离线词库查询。
	private DictionarySources DictionarySourcesNode;
	// AI 词典节点：发起在线查询。
	private AiDictionary AiDictionaryNode;
	// 外观配置节点：加载背景图与背景色。
	private AppearanceConfig AppearanceConfigNode;
	// 应用内玻璃对话框（自动加载单例）。
	private GlassDialog GlassDialogNode;
	// 应用内文件选择器（自动加载单例）。
	private FilePicker FilePickerNode;
	// 词条编辑对话框（自动加载单例）。
	private EntryEditDialog EntryEditDialogNode;

	public override void _Ready()
	{
		ApiConfigNode = GetNode<ApiConfig>("/root/ApiConfig");
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		DictionarySourcesNode = GetNode<DictionarySources>("/root/DictionarySources");
		AiDictionaryNode = GetNode<AiDictionary>("/root/AiDictionary");
		AppearanceConfigNode = GetNode<AppearanceConfig>("/root/AppearanceConfig");
		GlassDialogNode = GetNode<GlassDialog>("/root/GlassDialog");
		FilePickerNode = GetNode<FilePicker>("/root/FilePicker");
		EntryEditDialogNode = GetNode<EntryEditDialog>("/root/EntryEditDialog");
		AppearanceConfigNode.Changed += ApplyAppearance;
		ApplyAppearance();

		CjkRegex.Compile("[\\x{4e00}-\\x{9fff}]");

		DirectionOptionNode.AddItem("自动识别");
		DirectionOptionNode.AddItem("英 → 中");
		DirectionOptionNode.AddItem("中 → 英");

		SearchButtonNode.Pressed += OnSearchPressed;
		SearchInputNode.TextSubmitted += OnSearchTextSubmitted;
		DictionaryTabButtonNode.Pressed += () => SwitchToPage(0);
		LearningTabButtonNode.Pressed += () => SwitchToPage(1);
		ReviewTabButtonNode.Pressed += () => SwitchToPage(2);
		SettingsTabButtonNode.Pressed += () => SwitchToPage(3);
		ImportButtonNode.Pressed += OnImportPressed;
		AiDictionaryNode.LookupSucceeded += OnLookupSucceeded;
		AiDictionaryNode.LookupFailed += OnLookupFailed;

		if (ApiConfigNode.IsConfigured())
			StatusLabelNode.Text = "准备就绪";
		else
			StatusLabelNode.Text = "首次使用请先在「设置」中填写接口信息。";

		SwitchToPage(0, false);
		ShowHint("输入英文单词或中文释义后按回车，查询结果会自动存入本地词典。");
	}

	// ==================== 查询流程 ====================

	private void OnSearchPressed()
	{
		var Query = SearchInputNode.Text.Trim();
		if (Query.Length == 0)
		{
			StatusLabelNode.Text = "请输入要查询的单词或中文。";
			return;
		}
		StartLookup(Query);
	}

	private void OnSearchTextSubmitted(string SubmittedText)
	{
		SearchInputNode.Text = SubmittedText;
		OnSearchPressed();
	}

	private void StartLookup(string Query)
	{
		PendingQuery = Query;
		PendingDirection = DetectDirection(Query);
		ClearResults();
		HintLabelNode.Visible = false;
		SetBusy(true);

		var CachedEntries = DictionaryStoreNode.Lookup(Query, PendingDirection);
		if (CachedEntries.Count > 0)
		{
			SetBusy(false);
			// 基础词库词条已并入本地词条池，这里区分一下展示来源。
			var CachedSource = string.Equals(CachedEntries[0]?.Source, "base", StringComparison.OrdinalIgnoreCase)
				? "内置词库"
				: "本地词典";
			RenderEntries(CachedEntries, CachedSource);
			return;
		}

		// 英文查询再回退到全量 ECDICT，仍未命中才调用 AI。
		if (PendingDirection == DirectionEnZh)
		{
			var OfflineEntries = DictionarySourcesNode.LookupFallback(Query);
			if (OfflineEntries.Count > 0)
			{
				DictionaryStoreNode.StoreResults(Query, PendingDirection, OfflineEntries);
				SetBusy(false);
				RenderEntries(OfflineEntries, "离线词库");
				return;
			}
		}

		StatusLabelNode.Text = $"正在调用 AI 查询“{Query}”…";
		ShowLoadingCards();
		AiDictionaryNode.Lookup(Query, PendingDirection);
	}

	private string DetectDirection(string Query)
	{
		switch (DirectionOptionNode.Selected)
		{
			case 1:
				return DirectionEnZh;
			case 2:
				return DirectionZhEn;
		}
		return CjkRegex.Search(Query) != null ? DirectionZhEn : DirectionEnZh;
	}

	private void OnLookupSucceeded(List<DictionaryEntry> Entries)
	{
		DictionaryStoreNode.StoreResults(PendingQuery, PendingDirection, Entries);
		SetBusy(false);
		RenderEntries(Entries, "AI 查询");
	}

	private void OnLookupFailed(string Message)
	{
		SetBusy(false);
		// 请求失败时移除加载占位卡片，避免一直停留在等待状态。
		ClearResults();
		StatusLabelNode.Text = Message;
		ShowHint(Message);
	}

	private void SwitchToPage(int Index, bool Animate = true)
	{
		if (Index < 0 || Index > 3)
			return;

		PageSwitcherNode.ShowPage(Index, Animate);
		DictionaryTabButtonNode.ButtonPressed = Index == 0;
		LearningTabButtonNode.ButtonPressed = Index == 1;
		ReviewTabButtonNode.ButtonPressed = Index == 2;
		SettingsTabButtonNode.ButtonPressed = Index == 3;

		if (Index == 1)
			LearningViewNode.Refresh();
		else if (Index == 2)
			ReviewViewNode.Refresh();
		else if (Index == 3)
			SettingsViewNode.Refresh();
	}

	public override void _Input(InputEvent Event)
	{
		if (Event is InputEventScreenTouch Touch)
		{
			if (Touch.Pressed)
			{
				TouchGestureActive = true;
				BeginGesture(Touch.Position);
			}
			else
			{
				TouchGestureActive = false;
				EndGesture();
			}
			return;
		}

		if (Event is InputEventScreenDrag Drag)
		{
			TrackGesture(Drag.Position, true);
			return;
		}

		// 触摸手势进行期间忽略模拟出来的鼠标事件，避免位移被重复累计。
		if (TouchGestureActive)
			return;

		if (Event is InputEventMouseButton MouseEvent && MouseEvent.ButtonIndex == Godot.MouseButton.Left)
		{
			if (MouseEvent.Pressed)
				BeginGesture(MouseEvent.Position);
			else
				EndGesture();
			return;
		}

		if (Event is InputEventMouseMotion MotionEvent && (MotionEvent.ButtonMask & MouseButtonMask.Left) != 0)
			TrackGesture(MotionEvent.Position, false);
	}

	private void BeginGesture(Vector2 Position)
	{
		GestureTracking = false;
		DragScrolling = false;
		GestureTotal = Vector2.Zero;
		GestureScroll = null;
		GestureLastPosition = Position;
		ScrollRemainder = 0f;

		// 弹窗打开时页面上层被遮挡，不再处理页面手势。
		if (ImportPanelNode.Visible || GlassDialogNode.Visible
			|| FilePickerNode.Visible || EntryEditDialogNode.Visible)
			return;

		// 内置背景轮播自己处理横向拖动，这里不接管。
		var InCarousel = PageSwitcherNode.CurrentPage == 3
			&& SettingsViewNode.BuiltInCarouselNode != null
			&& SettingsViewNode.BuiltInCarouselNode.ContainsGlobalPoint(Position);
		if (InCarousel)
			return;

		GestureTracking = true;
		// 记录手指下方的滚动容器：纵向拖动时由这里直接滚动，避免被按钮等控件拦截。
		GestureScroll = FindScrollContainerAt(Position);
	}

	private void TrackGesture(Vector2 Position, bool IsTouch)
	{
		if (!GestureTracking)
			return;

		// 用位置差计算位移，确保触摸与鼠标在不同缩放下表现一致。
		var Relative = Position - GestureLastPosition;
		GestureLastPosition = Position;
		GestureTotal += Relative;

		// 触摸拖动越过死区后，若以纵向为主就接管为手动滚动，
		// 这样即使手指按在按钮等控件上，也能正常滚动页面。
		if (IsTouch && GestureScroll != null && !DragScrolling
			&& GestureTotal.Length() >= DragDeadzone
			&& Mathf.Abs(GestureTotal.Y) > Mathf.Abs(GestureTotal.X))
		{
			DragScrolling = true;
			ScrollRemainder = 0f;
			// 通知列表内的按钮取消按下状态，避免滚动松手后误触发按钮。
			GestureScroll.PropagateNotification((int)Control.NotificationScrollBegin);
		}

		if (!DragScrolling)
			return;

		ScrollRemainder += Relative.Y;
		var Delta = (int)ScrollRemainder;
		if (Delta != 0)
		{
			GestureScroll.ScrollVertical -= Delta;
			ScrollRemainder -= Delta;
		}

		// 已手动接管滚动，阻止 ScrollContainer 自带的触摸滚动重复处理。
		GetViewport().SetInputAsHandled();
	}

	// 查找视图内指定坐标下最上层的滚动容器。
	private ScrollContainer FindScrollContainerAt(Vector2 GlobalPoint)
	{
		ScrollContainer Found = null;
		foreach (Node Child in FindChildren("*", "ScrollContainer", true, false))
		{
			if (Child is ScrollContainer Scroll
				&& Scroll.IsVisibleInTree()
				&& Scroll.GetGlobalRect().HasPoint(GlobalPoint))
				Found = Scroll;
		}
		return Found;
	}

	private void EndGesture()
	{
		if (!GestureTracking)
			return;

		var Total = GestureTotal;
		var Scrolled = DragScrolling;
		GestureTracking = false;
		DragScrolling = false;
		GestureScroll = null;
		GestureTotal = Vector2.Zero;
		ScrollRemainder = 0f;

		// 本次手势已经用于纵向滚动，不再触发页面切换。
		if (Scrolled)
			return;

		if (PageSwitcherNode.IsAnimating || ImportPanelNode.Visible
			|| GlassDialogNode.Visible || FilePickerNode.Visible
			|| EntryEditDialogNode.Visible)
			return;
		// 需要明显且以横向为主的位移才翻页，避免轻微划动就跳页。
		if (Mathf.Abs(Total.X) < SwipeThreshold || Mathf.Abs(Total.X) < Mathf.Abs(Total.Y) * 1.5f)
			return;

		var Next = Total.X < 0f ? PageSwitcherNode.CurrentPage + 1 : PageSwitcherNode.CurrentPage - 1;
		SwitchToPage(Next);
	}

	private void OnImportPressed()
	{
		ImportPanelNode.OpenPanel();
	}

	private void SetBusy(bool Busy)
	{
		SearchButtonNode.Disabled = Busy;
		SearchInputNode.Editable = !Busy;
		if (Busy)
			StatusLabelNode.Text = "查询中…";
	}

	// ==================== 结果渲染 ====================

	private void RenderEntries(List<DictionaryEntry> Entries, string Source)
	{
		ClearResults();
		HintLabelNode.Visible = false;
		StatusLabelNode.Text = $"找到 {Entries.Count} 个词条 · 来源：{Source}";
		for (var Index = 0; Index < Entries.Count; Index++)
		{
			var Card = WordCardScene.Instantiate<WordCard>();
			ResultsContainerNode.AddChild(Card);
			Card.Bind(Entries[Index]);
			// 结果卡片逐张错峰淡入，带轻微缩放。
			UiMotion.FadeIn(Card, 0.26f, Index * 0.06f, 0.96f);
		}
	}

	// 查询期间显示占位卡片，用呼吸动画提示正在等待结果。
	private void ShowLoadingCards()
	{
		ClearResults();
		for (var Index = 0; Index < 3; Index++)
		{
			var Card = new PanelContainer();
			Card.AddThemeStyleboxOverride("panel", CreatePlaceholderCardStyle());

			var Margin = new MarginContainer();
			Margin.AddThemeConstantOverride("margin_left", 20);
			Margin.AddThemeConstantOverride("margin_top", 20);
			Margin.AddThemeConstantOverride("margin_right", 20);
			Margin.AddThemeConstantOverride("margin_bottom", 20);

			var Body = new VBoxContainer();
			Body.AddThemeConstantOverride("separation", 12);
			Body.AddChild(CreatePlaceholderBar(150f, 24f));
			Body.AddChild(CreatePlaceholderBar(90f, 14f));
			Body.AddChild(CreatePlaceholderBar(0f, 14f));

			Margin.AddChild(Body);
			Card.AddChild(Margin);
			ResultsContainerNode.AddChild(Card);
		}

		LoadingTween = CreateTween().SetLoops();
		LoadingTween.TweenProperty(ResultsContainerNode, "modulate:a", 0.4f, 0.6f)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
		LoadingTween.TweenProperty(ResultsContainerNode, "modulate:a", 1f, 0.6f)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
	}

	// 占位卡片样式：与单词卡片一致的圆角玻璃底。
	private static StyleBoxFlat CreatePlaceholderCardStyle()
	{
		return new StyleBoxFlat
		{
			BgColor = new Color(0.105882f, 0.12549f, 0.160784f, 0.62f),
			BorderColor = new Color(1f, 1f, 1f, 0.12f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 16,
			CornerRadiusTopRight = 16,
			CornerRadiusBottomLeft = 16,
			CornerRadiusBottomRight = 16,
		};
	}

	// 占位条：宽度小于等于 0 时占满可用宽度。
	private static ColorRect CreatePlaceholderBar(float Width, float Height)
	{
		var Bar = new ColorRect
		{
			Color = new Color(1f, 1f, 1f, 0.1f),
			CustomMinimumSize = new Vector2(Width, Height),
		};
		if (Width <= 0f)
			Bar.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		return Bar;
	}

	private void ShowHint(string HintText)
	{
		HintLabelNode.Text = HintText;
		HintLabelNode.Visible = true;
	}

	private void ClearResults()
	{
		// 停止加载占位动画并恢复容器透明度，避免残留呼吸效果。
		if (LoadingTween != null && LoadingTween.IsValid())
			LoadingTween.Kill();
		LoadingTween = null;
		ResultsContainerNode.Modulate = Colors.White;

		foreach (Node Child in ResultsContainerNode.GetChildren())
		{
			ResultsContainerNode.RemoveChild(Child);
			Child.QueueFree();
		}
	}

	// ==================== 外观 ====================

	private void ApplyAppearance()
	{
		var Texture = AppearanceConfigNode.LoadImageTexture();
		BackgroundImageNode.Visible = Texture != null;
		BackgroundImageNode.Texture = Texture;

		var BaseColor = AppearanceConfigNode.BackgroundColor;
		// 非 Windows 平台没有透明窗口与亚克力模糊，改用不透明底色保证可读性。
		if (!OperatingSystem.IsWindows())
			BaseColor.A = 1f;
		BackgroundColorNode.Color = Texture != null
			? new Color(0f, 0f, 0f, 0.18f)
			: BaseColor;
	}

	public override void _ExitTree()
	{
		if (AppearanceConfigNode != null)
			AppearanceConfigNode.Changed -= ApplyAppearance;
	}
}
