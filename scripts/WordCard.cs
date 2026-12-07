using Godot;

public partial class WordCard : PanelContainer
{
	// 空心星标图标：未加入学习。
	private static readonly Texture2D StarEmpty = GD.Load<Texture2D>("res://assets/icons/star.svg");
	// 实心星标图标：已加入学习。
	private static readonly Texture2D StarFilled = GD.Load<Texture2D>("res://assets/icons/star_filled.svg");

	// 卡片内的词条详情（共用预制件）。
	[Export] public WordDetail DetailNode { get; set; }

	// 学习记录管理器（自动加载单例）。
	private LearningManager LearningManagerNode;
	// 词典数据存储（自动加载单例）。
	private DictionaryStore DictionaryStoreNode;
	// 星标按钮：切换加入学习状态。
	private Button StarButton;
	// 当前展示的单词。
	private string Headword = string.Empty;

	public override void _Ready()
	{
		LearningManagerNode = GetNode<LearningManager>("/root/LearningManager");
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		BuildStarButton();
	}

	// 创建右上角星标按钮，放入共享预制件的操作插槽。
	private void BuildStarButton()
	{
		if (DetailNode?.ActionSlotNode == null)
			return;

		StarButton = new Button
		{
			Flat = true,
			FocusMode = Control.FocusModeEnum.None,
			CustomMinimumSize = new Vector2(38, 38),
			IconAlignment = HorizontalAlignment.Center,
			Icon = StarEmpty,
		};
		StarButton.Pressed += OnStarPressed;
		DetailNode.ActionSlotNode.AddChild(StarButton);
	}

	public void Bind(DictionaryEntry Entry)
	{
		Headword = Entry.Headword;
		DetailNode.Bind(Entry);
		UpdateStar();
	}

	// 根据是否已加入「我的词典」刷新星标：未加入为空心，已加入为实心。
	private void UpdateStar()
	{
		if (StarButton == null)
			return;

		var Added = Headword.Length > 0 && DictionaryStoreNode.IsInDefaultDictionary(Headword);
		StarButton.Icon = Added ? StarFilled : StarEmpty;
		StarButton.TooltipText = Added ? "已加入「我的词典」" : "点击加入「我的词典」";

		var NormalColor = Added ? new Color(1f, 0.78f, 0.28f) : new Color(1f, 1f, 1f, 0.55f);
		var HoverColor = Added ? new Color(1f, 0.86f, 0.46f) : new Color(1f, 1f, 1f, 0.9f);
		StarButton.AddThemeColorOverride("icon_normal_color", NormalColor);
		StarButton.AddThemeColorOverride("icon_hover_color", HoverColor);
		StarButton.AddThemeColorOverride("icon_focus_color", NormalColor);
		StarButton.AddThemeColorOverride("icon_pressed_color", NormalColor);
	}

	private void OnStarPressed()
	{
		if (Headword.Length == 0 || DictionaryStoreNode.IsInDefaultDictionary(Headword))
			return;
		// 星标只会加入默认的「我的词典」，不受当前选择词典影响。
		DictionaryStoreNode.EnsureLearningWord(Headword);
		LearningManagerNode.AddWord(Headword);
		UpdateStar();
	}
}