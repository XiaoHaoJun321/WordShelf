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

	// 长按判定阈值（毫秒）。
	private const ulong LongPressMs = 600;

	// 当前被按下的词典 Id。
	private string PressedDictionaryId = string.Empty;
	// 长按计时版本号：松手或重新按下时递增，用于取消上一次计时。
	private long PressVersion;
	// 长按菜单当前操作的词典 Id。
	private string MenuDictionaryId = string.Empty;

	// 复习上限下拉框各档位对应的实际取值。
	private static readonly int[] ReviewLimitValues = { 10, 20, 50, ReviewConfig.Unlimited };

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
	}

	private void OnIncludeMyDictionaryToggled(bool Pressed)
	{
		ReviewConfigNode.SetIncludeMyDictionary(Pressed);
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
			var Row = new Button
			{
				Text = IsActive
					? $"● {DisplayName}    {Record.Words.Count} 词"
					: $"   {DisplayName}    {Record.Words.Count} 词",
				Alignment = HorizontalAlignment.Left,
				ClipText = true,
				CustomMinimumSize = new Vector2(0, 44),
				TooltipText = Record.IsDefault
					? $"{DisplayName}\n默认词典不可删除，点击切换为当前词典"
					: $"{DisplayName}\n点击切换为当前词典，长按可重命名 / 查看单词目录 / 删除",
			};
			Row.AddThemeFontSizeOverride("font_size", 15);
			if (IsActive)
				Row.AddThemeColorOverride("font_color", Color.FromHtml("#7aa2f7"));

			var DictionaryId = Record.Id;
			Row.ButtonDown += () => BeginDictionaryPress(DictionaryId);
			Row.ButtonUp += () => EndDictionaryPress(DictionaryId);
			DictionaryListContainerNode.AddChild(Row);
		}
	}

	private void BeginDictionaryPress(string DictionaryId)
	{
		PressedDictionaryId = DictionaryId;
		var Token = ++PressVersion;
		WaitForLongPress(DictionaryId, Token);
	}

	// 按住达到阈值立即弹出菜单，不需要等松手。
	private async void WaitForLongPress(string DictionaryId, long Token)
	{
		await ToSignal(GetTree().CreateTimer(LongPressMs / 1000f), SceneTreeTimer.SignalName.Timeout);
		if (Token != PressVersion || PressedDictionaryId != DictionaryId)
			return;

		PressedDictionaryId = string.Empty;
		PressVersion++;
		if (IsVisibleInTree())
			OpenDictionaryMenu(DictionaryId);
	}

	// 短按切换当前词典；长按已在计时器触发时处理，这里只负责未满阈值的点击。
	private void EndDictionaryPress(string DictionaryId)
	{
		if (PressedDictionaryId != DictionaryId)
			return;
		PressedDictionaryId = string.Empty;
		PressVersion++;
		SwitchActiveDictionary(DictionaryId);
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
