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
	private const float SwipeThreshold = 70f;

	// 单词卡片场景：用于渲染查询结果。
	private static readonly PackedScene WordCardScene = GD.Load<PackedScene>("res://scenes/WordCard.tscn");

	// ==================== 状态 ====================

	// 中文检测正则：用于自动判断查询方向。
	private readonly RegEx CjkRegex = new();
	// 当前正在查询的词条，AI 回调时使用。
	private string PendingQuery = string.Empty;
	// 当前查询方向，AI 回调时使用。
	private string PendingDirection = DirectionEnZh;
	// 是否正在跟踪滑动手势。
	private bool SwipeTracking;
	// 本次滑动的累计位移。
	private Vector2 SwipeTotal;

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
			RenderEntries(CachedEntries, "本地词典");
			return;
		}

		StatusLabelNode.Text = $"正在调用 AI 查询“{Query}”…";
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
				BeginSwipe(Touch.Position);
			else
				FinishSwipe();
			return;
		}

		if (Event is InputEventScreenDrag Drag)
		{
			TrackSwipe(Drag.Relative);
			return;
		}

		if (Event is InputEventMouseButton MouseEvent && MouseEvent.ButtonIndex == Godot.MouseButton.Left)
		{
			if (MouseEvent.Pressed)
				BeginSwipe(MouseEvent.Position);
			else
				FinishSwipe();
			return;
		}

		if (Event is InputEventMouseMotion MotionEvent && (MotionEvent.ButtonMask & MouseButtonMask.Left) != 0)
			TrackSwipe(MotionEvent.Relative);
	}

	private void BeginSwipe(Vector2 Position)
	{
		SwipeTotal = Vector2.Zero;
		var InCarousel = PageSwitcherNode.CurrentPage == 3
			&& SettingsViewNode.BuiltInCarouselNode != null
			&& SettingsViewNode.BuiltInCarouselNode.ContainsGlobalPoint(Position);
		SwipeTracking = !InCarousel;
	}

	private void TrackSwipe(Vector2 Relative)
	{
		if (SwipeTracking)
			SwipeTotal += Relative;
	}

	private void FinishSwipe()
	{
		if (!SwipeTracking)
			return;

		SwipeTracking = false;
		var Total = SwipeTotal;
		SwipeTotal = Vector2.Zero;

		if (PageSwitcherNode.IsAnimating || ImportPanelNode.Visible
			|| GlassDialogNode.Visible || FilePickerNode.Visible
			|| EntryEditDialogNode.Visible)
			return;
		if (Mathf.Abs(Total.X) < SwipeThreshold || Mathf.Abs(Total.X) < Mathf.Abs(Total.Y) * 1.2f)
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
		foreach (var Entry in Entries)
		{
			var Card = WordCardScene.Instantiate<WordCard>();
			ResultsContainerNode.AddChild(Card);
			Card.Bind(Entry);
		}
	}

	private void ShowHint(string HintText)
	{
		HintLabelNode.Text = HintText;
		HintLabelNode.Visible = true;
	}

	private void ClearResults()
	{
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
