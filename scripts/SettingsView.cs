using System.Collections.Generic;
using Godot;

public partial class SettingsView : VBoxContainer
{
	// ==================== 常量 ====================

	// 成功提示的绿色。
	private static readonly Color ColorSuccess = Color.FromHtml("#7fd28a");
	// 失败提示的红色。
	private static readonly Color ColorError = Color.FromHtml("#f28b82");

	// 关于 API Key 仅保存在本机的默认提示文字。
	private const string DefaultHint = "API Key 只保存在本机 user://settings.cfg 中，不会上传到其他位置。";

	// 内置背景清单：图片放在 assets/backgrounds 下，按 background_01.jpg、background_02.jpg… 命名。
	private static readonly (string Path, string Name)[] BuiltInBackgroundOptions = BuildBuiltInOptions();

	private static (string Path, string Name)[] BuildBuiltInOptions()
	{
		var Options = new List<(string Path, string Name)>();
		for (var Index = 1; Index <= 30; Index++)
		{
			var Path = $"res://assets/backgrounds/background_{Index:00}.jpg";
			if (ResourceLoader.Exists(Path))
				Options.Add((Path, $"背景 {Index}"));
		}
		return Options.ToArray();
	}

	// ==================== 节点引用（在场景中赋值） ====================

	// AI 接口地址输入框。
	[Export] public LineEdit BaseUrlInputNode { get; set; }
	// API Key 输入框。
	[Export] public LineEdit ApiKeyInputNode { get; set; }
	// 模型名称输入框。
	[Export] public LineEdit ModelInputNode { get; set; }
	// 保存设置按钮。
	[Export] public Button SaveButtonNode { get; set; }
	// 关于 API Key 存储位置的提示标签。
	[Export] public Label HintLabelNode { get; set; }
	// 保存操作的反馈状态文字。
	[Export] public Label StatusLabelNode { get; set; }
	// 内置背景轮播选择控件。
	[Export] public BackgroundCarousel BuiltInCarouselNode { get; set; }
	// 背景模式下拉框（纯色/图片/内置）。
	[Export] public OptionButton BgModeOptionNode { get; set; }
	// 纯色背景颜色选择器。
	[Export] public ColorPickerButton BgColorPickerNode { get; set; }
	// 当前背景图片名称的只读显示框。
	[Export] public LineEdit BgImagePathInputNode { get; set; }
	// 选择背景图片按钮。
	[Export] public Button BgChooseImageButtonNode { get; set; }
	// 背景操作的反馈状态文字。
	[Export] public Label BgStatusLabelNode { get; set; }
	// 复习模式下拉框。
	[Export] public OptionButton ReviewModeOptionNode { get; set; }
	// 复习开始时间下拉框。
	[Export] public OptionButton ReviewDelayOptionNode { get; set; }
	// 自定义复习时长的行容器。
	[Export] public HBoxContainer ReviewDelayHoursRowNode { get; set; }
	// 自定义复习时长（小时）。
	[Export] public SpinBox ReviewDelayHoursNode { get; set; }
	// 每日复习上限下拉框。
	[Export] public OptionButton ReviewLimitOptionNode { get; set; }
	// 学习顺序下拉框。
	[Export] public OptionButton LearningOrderOptionNode { get; set; }
	// 是否显示英文释义说明。
	[Export] public CheckBox ShowEnglishDefinitionCheckBoxNode { get; set; }

	// ==================== 学习任务节点 ====================

	// 当前正在进行的词典名称。
	[Export] public Label CurrentDictionaryLabelNode { get; set; }
	// 学习进度文字（已学 / 总数 / 百分比）。
	[Export] public Label ProgressLabelNode { get; set; }
	// 学习进度条：只读展示百分比。
	[Export] public HSlider ProgressSliderNode { get; set; }
	// 学习时是否包含「我的词典」。
	[Export] public CheckBox IncludeMyDictionaryCheckBoxNode { get; set; }
	// 已导入词典的列表容器。
	[Export] public VBoxContainer DictionaryListContainerNode { get; set; }
	// 词典列表折叠开关：点击展开或收起列表。
	[Export] public Button DictionaryListToggleNode { get; set; }
	// 词典列表右侧的三角箭头按钮。
	[Export] public Button DictionaryChevronNode { get; set; }
	// 词典列表下拉动画的裁剪容器：通过改变高度实现展开/收起。
	[Export] public Control DictionaryListBoxNode { get; set; }
	// 词典列表内容根节点：包含当前词典摘要与所有词典行。
	[Export] public VBoxContainer DictionaryListContentNode { get; set; }
	// 折叠时显示的当前词典摘要。
	[Export] public Label CurrentDictionaryHintNode { get; set; }

	// ==================== 自动加载 ====================

	// AI 接口配置（自动加载单例）。
	private ApiConfig ApiConfigNode;
	// 外观配置（自动加载单例）。
	private AppearanceConfig AppearanceConfigNode;
	// 复习偏好配置（自动加载单例）。
	private ReviewConfig ReviewConfigNode;
	// 词典存储（自动加载单例）。
	private DictionaryStore DictionaryStoreNode;
	// 学习进度管理（自动加载单例）。
	private LearningManager LearningManagerNode;
	// 应用内玻璃对话框（自动加载单例）。
	private GlassDialog DialogNode;
	// 应用内文件选择器（自动加载单例）。
	private FilePicker FilePickerNode;

	// 词典行右侧「更多」按钮的三圆点图标。
	private static readonly Texture2D MoreIcon = GD.Load<Texture2D>("res://assets/icons/more.svg");
	// 词典列表折叠时使用的向右箭头。
	private static readonly Texture2D ChevronRightIcon = GD.Load<Texture2D>("res://assets/icons/chevron-right.svg");
	// 词典列表展开时使用的向下箭头。
	private static readonly Texture2D ChevronDownIcon = GD.Load<Texture2D>("res://assets/icons/chevron-down.svg");

	// 当前弹窗菜单正在操作的词典 Id。
	private string MenuDictionaryId = string.Empty;

	// 复习上限下拉框各档位对应的实际取值。
	private static readonly int[] ReviewLimitValues = { 10, 20, 50, ReviewConfig.Unlimited };

	// 词典列表是否处于展开状态。
	private bool DictionaryListExpanded = true;
	// 是否已根据词典数量初始化过展开状态。
	private bool DictionaryListStateInitialized;
	// 词典列表展开/收起的补间动画。
	private Tween DictionaryListTween;

	public override void _Ready()
	{
		ApiConfigNode = GetNode<ApiConfig>("/root/ApiConfig");
		AppearanceConfigNode = GetNode<AppearanceConfig>("/root/AppearanceConfig");
		ReviewConfigNode = GetNode<ReviewConfig>("/root/ReviewConfig");
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		LearningManagerNode = GetNode<LearningManager>("/root/LearningManager");
		DialogNode = GetNode<GlassDialog>("/root/GlassDialog");
		FilePickerNode = GetNode<FilePicker>("/root/FilePicker");
		HintLabelNode.Text = DefaultHint;

		SaveButtonNode.Pressed += OnSavePressed;

		ReviewModeOptionNode.AddItem("错词复习");
		ReviewModeOptionNode.AddItem("全量复习");
		ReviewModeOptionNode.ItemSelected += OnReviewModeSelected;

		ReviewDelayOptionNode.AddItem("即刻复习");
		ReviewDelayOptionNode.AddItem("半小时后");
		ReviewDelayOptionNode.AddItem("一小时后");
		ReviewDelayOptionNode.AddItem("六小时后");
		ReviewDelayOptionNode.AddItem("次日");
		ReviewDelayOptionNode.AddItem("自定义时间");
		ReviewDelayOptionNode.ItemSelected += OnReviewDelaySelected;
		ReviewDelayHoursNode.ValueChanged += OnReviewDelayHoursChanged;

		ReviewLimitOptionNode.AddItem("10 个");
		ReviewLimitOptionNode.AddItem("20 个");
		ReviewLimitOptionNode.AddItem("50 个");
		ReviewLimitOptionNode.AddItem("不限");
		ReviewLimitOptionNode.ItemSelected += OnReviewLimitSelected;

		LearningOrderOptionNode.AddItem("按顺序");
		LearningOrderOptionNode.AddItem("随机");
		LearningOrderOptionNode.ItemSelected += OnLearningOrderSelected;

		ShowEnglishDefinitionCheckBoxNode.Toggled += OnShowEnglishDefinitionToggled;

		BuiltInCarouselNode.BackgroundSelected += ApplyBuiltIn;
		BuildBuiltInList();
		BgModeOptionNode.AddItem("纯色背景");
		BgModeOptionNode.AddItem("图片背景");
		BgModeOptionNode.AddItem("内置背景");
		BgModeOptionNode.ItemSelected += OnModeSelected;
		BgColorPickerNode.ColorChanged += OnColorChanged;
		BgChooseImageButtonNode.Pressed += OnChooseImagePressed;
		IncludeMyDictionaryCheckBoxNode.Toggled += OnIncludeMyDictionaryToggled;
		DictionaryListToggleNode.Pressed += OnDictionaryListTogglePressed;
		DictionaryChevronNode.Pressed += OnDictionaryListTogglePressed;
		// 箭头颜色与图标按钮保持一致：平时淡白，悬停时提亮。
		DictionaryChevronNode.AddThemeColorOverride("icon_normal_color", new Color(1f, 1f, 1f, 0.55f));
		DictionaryChevronNode.AddThemeColorOverride("icon_hover_color", new Color(1f, 1f, 1f, 0.9f));
		DictionaryChevronNode.AddThemeColorOverride("icon_pressed_color", new Color(1f, 1f, 1f, 0.9f));
		DictionaryChevronNode.AddThemeColorOverride("icon_focus_color", new Color(1f, 1f, 1f, 0.55f));
		// 容器尺寸变化时同步内容宽度，保证下拉动画期间列表宽度正确。
		DictionaryListBoxNode.Resized += UpdateDictionaryListLayout;
	}

	private void BuildBuiltInList()
	{
		BuiltInCarouselNode.SetItems(BuiltInBackgroundOptions);
	}

	// ==================== 界面刷新 ====================

	public void Refresh()
	{
		BaseUrlInputNode.Text = ApiConfigNode.BaseUrl;
		ApiKeyInputNode.Text = ApiConfigNode.ApiKey;
		ModelInputNode.Text = ApiConfigNode.Model;
		HintLabelNode.Text = DefaultHint;
		StatusLabelNode.Text = string.Empty;
		SyncReviewMode();
		SyncReviewDelay();
		SyncReviewLimit();
		SyncLearningOrder();
		SyncShowEnglishDefinition();
		RefreshLearningTask();
		RefreshAppearance();
	}

	// ==================== 偏好设置 ====================

	private void SyncReviewMode()
	{
		ReviewModeOptionNode.Select(
			ReviewConfigNode.ReviewMode == ReviewConfig.ReviewModeFull ? 1 : 0);
	}

	private void OnReviewModeSelected(long Index)
	{
		ReviewConfigNode.SetReviewMode(
			Index == 1 ? ReviewConfig.ReviewModeFull : ReviewConfig.ReviewModeMistake);
	}

	private void SyncReviewDelay()
	{
		ReviewDelayOptionNode.Select(ReviewConfigNode.ReviewDelayMode);
		ReviewDelayHoursNode.SetValueNoSignal(ReviewConfigNode.ReviewDelayCustomHours);
		ReviewDelayHoursRowNode.Visible = ReviewConfigNode.ReviewDelayMode == ReviewConfig.DelayCustom;
	}

	private void OnReviewDelaySelected(long Index)
	{
		ReviewConfigNode.SetReviewDelay((int)Index, ReviewDelayHoursNode.Value);
		ReviewDelayHoursRowNode.Visible = Index == ReviewConfig.DelayCustom;
	}

	private void OnReviewDelayHoursChanged(double Value)
	{
		if (ReviewConfigNode.ReviewDelayMode == ReviewConfig.DelayCustom)
			ReviewConfigNode.SetReviewDelay(ReviewConfig.DelayCustom, Value);
	}

	private void SyncReviewLimit()
	{
		var Index = 1;
		for (var ValueIndex = 0; ValueIndex < ReviewLimitValues.Length; ValueIndex++)
		{
			if (ReviewLimitValues[ValueIndex] == ReviewConfigNode.DailyLimit)
				Index = ValueIndex;
		}
		ReviewLimitOptionNode.Select(Index);
	}

	private void OnReviewLimitSelected(long Index)
	{
		if (Index < 0 || Index >= ReviewLimitValues.Length)
			return;
		ReviewConfigNode.SetDailyLimit(ReviewLimitValues[Index]);
	}

	private void SyncLearningOrder()
	{
		LearningOrderOptionNode.Select(
			ReviewConfigNode.LearningOrder == ReviewConfig.LearningRandom ? 1 : 0);
	}

	private void OnLearningOrderSelected(long Index)
	{
		ReviewConfigNode.SetLearningOrder(
			Index == 1 ? ReviewConfig.LearningRandom : ReviewConfig.LearningSequential);
	}

	private void SyncShowEnglishDefinition()
	{
		ShowEnglishDefinitionCheckBoxNode.SetPressedNoSignal(ReviewConfigNode.ShowEnglishDefinition);
	}

	private void OnShowEnglishDefinitionToggled(bool Pressed)
	{
		ReviewConfigNode.SetShowEnglishDefinition(Pressed);
	}

	private void RefreshAppearance()
	{
		BgColorPickerNode.Color = AppearanceConfigNode.BackgroundColor;
		BgImagePathInputNode.Text = AppearanceConfigNode.HasImage ? AppearanceConfigNode.ImageName : string.Empty;
		BgStatusLabelNode.Text = string.Empty;
		SyncModeSelection();
		SyncBuiltInPressed();
	}

	private void SyncModeSelection()
	{
		var Index = 0;
		if (AppearanceConfigNode.Mode == AppearanceConfig.ModeImage && AppearanceConfigNode.HasImage)
			Index = 1;
		else if (AppearanceConfigNode.Mode == AppearanceConfig.ModeBuiltIn && AppearanceConfigNode.HasBuiltIn)
			Index = 2;
		BgModeOptionNode.Select(Index);
	}

	private void SyncBuiltInPressed()
	{
		var IsBuiltIn = AppearanceConfigNode.Mode == AppearanceConfig.ModeBuiltIn;
		BuiltInCarouselNode.SyncSelection(IsBuiltIn ? AppearanceConfigNode.BuiltInPath : null);
	}

	// ==================== 学习任务 ====================

	// 刷新当前词典、学习进度与词典列表。
	private void RefreshLearningTask()
	{
		var Active = DictionaryStoreNode.ActiveDictionary;
		CurrentDictionaryLabelNode.Text = Active == null ? "暂无词典，请先在「词典」页导入" : Active.Name;

		DictionaryStoreNode.GetProgress(
			Active?.Id, LearningManagerNode.IsLearned, out var Learned, out var Total);
		var Percent = Total > 0 ? Mathf.RoundToInt(Learned * 100f / Total) : 0;
		ProgressSliderNode.Value = Percent;
		ProgressSliderNode.TooltipText = $"{Learned} / {Total} 词";
		ProgressLabelNode.Text = $"{Learned} / {Total} 词 · {Percent}%";
		IncludeMyDictionaryCheckBoxNode.SetPressedNoSignal(ReviewConfigNode.IncludeMyDictionary);

		BuildDictionaryList();
		SyncDictionaryListState();
	}

	private void OnIncludeMyDictionaryToggled(bool Pressed)
	{
		ReviewConfigNode.SetIncludeMyDictionary(Pressed);
	}

	// 同步词典列表的折叠状态、箭头方向与当前词典摘要。
	private void SyncDictionaryListState(bool Animate = false)
	{
		var Count = DictionaryStoreNode.Dictionaries.Count;
		if (!DictionaryListStateInitialized)
		{
			DictionaryListStateInitialized = true;
			// 词典较多时默认折叠，减少列表过长带来的误触。
			DictionaryListExpanded = Count <= 3;
		}

		var Active = DictionaryStoreNode.ActiveDictionary;
		CurrentDictionaryHintNode.Text = Active == null
			? "当前词典：暂无"
			: $"当前词典：{Active.Name}（{Active.Words.Count} 词）";

		DictionaryListToggleNode.Text = $"导入的词典（{Count}）";
		DictionaryChevronNode.Icon = DictionaryListExpanded ? ChevronDownIcon : ChevronRightIcon;
		DictionaryChevronNode.TooltipText = DictionaryListExpanded ? "点击收起词典列表" : "点击展开全部词典";

		// 折叠时隐藏列表行的输入，避免被裁剪掉的行仍能接收点击。
		SetDictionaryRowsInput(DictionaryListContainerNode, DictionaryListExpanded);
		ApplyDictionaryListHeight(DictionaryListExpanded, Animate);
	}

	private void OnDictionaryListTogglePressed()
	{
		DictionaryListExpanded = !DictionaryListExpanded;
		SyncDictionaryListState(true);
	}

	// 递归启用或禁用词典行的鼠标输入。
	private static void SetDictionaryRowsInput(Node Root, bool Enabled)
	{
		foreach (Node Child in Root.GetChildren())
		{
			if (Child is Control Control)
				Control.MouseFilter = Enabled ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
			SetDictionaryRowsInput(Child, Enabled);
		}
	}

	// 同步内容容器尺寸：内容按自身最小高度铺满，裁剪交由外层容器处理。
	private void UpdateDictionaryListLayout()
	{
		if (DictionaryListBoxNode == null || DictionaryListContentNode == null)
			return;

		var ContentHeight = DictionaryListContentNode.GetCombinedMinimumSize().Y;
		DictionaryListContentNode.Size = new Vector2(DictionaryListBoxNode.Size.X, ContentHeight);
	}

	// 折叠时的高度：只显示当前词典摘要。
	private float GetDictionaryCollapsedHeight()
	{
		return CurrentDictionaryHintNode.GetCombinedMinimumSize().Y;
	}

	// 展开时的高度：摘要加全部词典行。
	private float GetDictionaryExpandedHeight()
	{
		return Mathf.Max(
			DictionaryListContentNode.GetCombinedMinimumSize().Y,
			GetDictionaryCollapsedHeight());
	}

	// 应用列表高度；Animate 为 true 时展开带轻微过冲回弹，收起则平滑缩短。
	private void ApplyDictionaryListHeight(bool Expanded, bool Animate)
	{
		UpdateDictionaryListLayout();
		var Target = Expanded ? GetDictionaryExpandedHeight() : GetDictionaryCollapsedHeight();

		if (DictionaryListTween != null && DictionaryListTween.IsValid())
			DictionaryListTween.Kill();
		DictionaryListTween = null;

		if (!Animate)
		{
			DictionaryListBoxNode.CustomMinimumSize = new Vector2(0, Target);
			return;
		}

		var Start = DictionaryListBoxNode.CustomMinimumSize.Y;
		var Tween = CreateTween();
		DictionaryListTween = Tween;
		if (Expanded)
		{
			// 先快速拉到略超过目标高度，再回弹一点，形成 iOS 式的弹性展开。
			var Overshoot = Mathf.Max(4f, Target * 0.03f);
			Tween.TweenMethod(Callable.From<float>(SetDictionaryListHeight), Start, Target + Overshoot, 0.26f)
				.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
			Tween.TweenMethod(Callable.From<float>(SetDictionaryListHeight), Target + Overshoot, Target, 0.14f)
				.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
		}
		else
		{
			Tween.TweenMethod(Callable.From<float>(SetDictionaryListHeight), Start, Target, 0.22f)
				.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
		}
	}

	// 动画驱动器：只改变裁剪容器的最小高度，内容会被自动裁切。
	private void SetDictionaryListHeight(float Height)
	{
		DictionaryListBoxNode.CustomMinimumSize = new Vector2(0, Mathf.Max(0f, Height));
	}

	private void BuildDictionaryList()
	{
		foreach (Node Child in DictionaryListContainerNode.GetChildren())
		{
			DictionaryListContainerNode.RemoveChild(Child);
			Child.QueueFree();
		}

		if (DictionaryStoreNode.Dictionaries.Count == 0)
		{
			var Empty = new Label { Text = "还没有导入词典。" };
			Empty.AddThemeColorOverride("font_color", Color.FromHtml("#9aa4b8"));
			Empty.AddThemeFontSizeOverride("font_size", 14);
			DictionaryListContainerNode.AddChild(Empty);
			return;
		}

		var ActiveId = DictionaryStoreNode.ActiveDictionary?.Id ?? string.Empty;
		foreach (var Record in DictionaryStoreNode.Dictionaries)
		{
			if (Record == null)
				continue;

			var IsActive = Record.Id == ActiveId;
			var DisplayName = Record.IsDefault ? $"{Record.Name}（默认）" : Record.Name;
			var DictionaryId = Record.Id;

			// 每个词典占一行：左侧是切换按钮，右侧是呼出操作菜单的「更多」按钮。
			var Row = new HBoxContainer();
			Row.AddThemeConstantOverride("separation", 8);

			var ItemButton = new Button
			{
				Text = IsActive
					? $"● {DisplayName}    {Record.Words.Count} 词"
					: $"   {DisplayName}    {Record.Words.Count} 词",
				Alignment = HorizontalAlignment.Left,
				ClipText = true,
				CustomMinimumSize = new Vector2(0, 44),
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
				TooltipText = $"{DisplayName}\n点击切换为当前词典",
			};
			ItemButton.AddThemeFontSizeOverride("font_size", 15);
			if (IsActive)
				ItemButton.AddThemeColorOverride("font_color", Color.FromHtml("#7aa2f7"));
			ItemButton.Pressed += () => SwitchActiveDictionary(DictionaryId);
			Row.AddChild(ItemButton);

			// 三圆点按钮：与星标按钮一致，使用无底色的图标样式。
			var MenuButton = new Button
			{
				Flat = true,
				FocusMode = Control.FocusModeEnum.None,
				CustomMinimumSize = new Vector2(44, 44),
				Icon = MoreIcon,
				IconAlignment = HorizontalAlignment.Center,
				TooltipText = $"词典操作：{DisplayName}",
			};
			MenuButton.AddThemeColorOverride("icon_normal_color", new Color(1f, 1f, 1f, 0.55f));
			MenuButton.AddThemeColorOverride("icon_hover_color", new Color(1f, 1f, 1f, 0.9f));
			MenuButton.AddThemeColorOverride("icon_focus_color", new Color(1f, 1f, 1f, 0.55f));
			MenuButton.AddThemeColorOverride("icon_pressed_color", new Color(1f, 1f, 1f, 0.9f));
			MenuButton.Pressed += () => OpenDictionaryMenu(DictionaryId);
			Row.AddChild(MenuButton);

			DictionaryListContainerNode.AddChild(Row);
		}
	}

	private void SwitchActiveDictionary(string DictionaryId)
	{
		if (!DictionaryStoreNode.SetActiveDictionary(DictionaryId))
			return;
		RefreshLearningTask();
	}

	private void OpenDictionaryMenu(string DictionaryId)
	{
		var Record = DictionaryStoreNode.FindDictionary(DictionaryId);
		if (Record == null)
			return;

		MenuDictionaryId = DictionaryId;
		if (Record.IsDefault)
		{
			// 默认词典不允许删除，菜单里不提供删除项。
			DialogNode.ShowActions(
				$"词典操作 · {Record.Name}",
				("重命名", () => OpenRenameDialog(Record)),
				("查看单词目录", () => ShowWordList(Record)));
			return;
		}

		DialogNode.ShowActions(
			$"词典操作 · {Record.Name}",
			("重命名", () => OpenRenameDialog(Record)),
			("查看单词目录", () => ShowWordList(Record)),
			("删除词典", () => ConfirmDeleteDictionary(Record)));
	}

	private void OpenRenameDialog(DictionaryRecord Record)
	{
		DialogNode.ShowInput("重命名词典", "输入新的词典名称：", Record.Name, "保存", OnRenameConfirmed);
	}

	private void OnRenameConfirmed(string NewName)
	{
		var Clean = (NewName ?? string.Empty).Trim();
		if (Clean.Length == 0)
			return;
		if (DictionaryStoreNode.RenameDictionary(MenuDictionaryId, Clean))
			RefreshLearningTask();
	}

	private void ConfirmDeleteDictionary(DictionaryRecord Record)
	{
		DialogNode.ShowConfirm(
			"删除词典",
			$"确定删除词典「{Record.Name}」吗？\n词条内容与学习记录都会保留，已学单词不会丢失。",
			"删除",
			OnDeleteConfirmed);
	}

	private void OnDeleteConfirmed()
	{
		if (DictionaryStoreNode.DeleteDictionary(MenuDictionaryId))
			RefreshLearningTask();
	}

	private void ShowWordList(DictionaryRecord Record)
	{
		var Learned = 0;
		var Items = new List<string>();
		foreach (var Headword in Record.Words)
		{
			if (LearningManagerNode.IsLearned(Headword))
				Learned++;
			Items.Add(Headword);
		}

		DialogNode.ShowList(
			$"单词目录 · {Record.Name}",
			$"共 {Record.Words.Count} 个单词，已学 {Learned} 个。",
			Items);
	}

	// ==================== AI 接口 ====================

	private void OnSavePressed()
	{
		var NewBaseUrl = BaseUrlInputNode.Text.Trim();
		var NewModel = ModelInputNode.Text.Trim();
		if (NewBaseUrl.Length == 0 || NewModel.Length == 0)
		{
			ShowStatus(StatusLabelNode, "接口地址和模型名称不能为空。", ColorError);
			return;
		}

		ApiConfigNode.UpdateSettings(NewBaseUrl, ApiKeyInputNode.Text, NewModel);
		ShowStatus(StatusLabelNode, "设置已保存。", ColorSuccess);
	}

	// ==================== 背景 ====================

	private void OnModeSelected(long Index)
	{
		if (Index == 1 && !AppearanceConfigNode.HasImage)
		{
			ShowStatus(BgStatusLabelNode, "还没有导入背景图片，请先点击「选择图片」。", ColorError);
			SyncModeSelection();
			return;
		}

		if (Index == 2 && !AppearanceConfigNode.HasBuiltIn)
		{
			if (BuiltInBackgroundOptions.Length == 0)
			{
				ShowStatus(BgStatusLabelNode, "没有可用的内置背景。", ColorError);
				SyncModeSelection();
				return;
			}
			ApplyBuiltIn(BuiltInBackgroundOptions[0].Path);
			return;
		}

		switch (Index)
		{
			case 1:
				AppearanceConfigNode.SetMode(AppearanceConfig.ModeImage);
				ShowStatus(BgStatusLabelNode, "已切换到图片背景。", ColorSuccess);
				break;
			case 2:
				AppearanceConfigNode.SetMode(AppearanceConfig.ModeBuiltIn);
				ShowStatus(BgStatusLabelNode, "已切换到内置背景。", ColorSuccess);
				break;
			default:
				AppearanceConfigNode.SetMode(AppearanceConfig.ModeColor);
				ShowStatus(BgStatusLabelNode, "已切换到纯色背景。", ColorSuccess);
				break;
		}
		SyncBuiltInPressed();
	}

	private void ApplyBuiltIn(string Path)
	{
		if (!AppearanceConfigNode.SetBuiltInBackground(Path))
		{
			ShowStatus(BgStatusLabelNode, "内置背景加载失败。", ColorError);
			return;
		}

		BgModeOptionNode.Select(2);
		SyncBuiltInPressed();
		ShowStatus(BgStatusLabelNode, "已应用内置背景。", ColorSuccess);
	}

	private void OnColorChanged(Color NewColor)
	{
		AppearanceConfigNode.SetColor(NewColor);
		BgModeOptionNode.Select(0);
		SyncBuiltInPressed();
		ShowStatus(BgStatusLabelNode, "已应用纯色背景。", ColorSuccess);
	}

	private void OnChooseImagePressed()
	{
		FilePickerNode.Open("选择背景图片", new[] { "png", "jpg", "jpeg", "webp" }, string.Empty, OnImageSelected);
	}

	private void OnImageSelected(string Path)
	{
		if (!AppearanceConfigNode.ImportImage(Path))
		{
			ShowStatus(BgStatusLabelNode, "图片导入失败，请换一张图片重试。", ColorError);
			return;
		}

		BgModeOptionNode.Select(1);
		SyncBuiltInPressed();
		BgImagePathInputNode.Text = AppearanceConfigNode.ImageName;
		ShowStatus(BgStatusLabelNode, "背景图片已更新。", ColorSuccess);
	}

	private static void ShowStatus(Label Target, string Text, Color TextColor)
	{
		Target.Text = Text;
		Target.AddThemeColorOverride("font_color", TextColor);
	}
}
