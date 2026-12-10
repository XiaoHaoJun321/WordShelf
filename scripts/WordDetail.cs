using System;
using System.Collections.Generic;
using Godot;

// 单词详情：单词、音标、释义、词组、例句、派生词与注释。
// 词典、学习、复习三个页面共用该预制件，右上角预留操作按钮插槽。
public partial class WordDetail : VBoxContainer
{
	// 用于动态生成释义、词组、例句等行的场景。
	private static readonly PackedScene LineScene = GD.Load<PackedScene>("res://scenes/EntryLine.tscn");

	// ==================== 节点引用（在场景中赋值） ====================

	// 单词标题标签。
	[Export] public Label HeadwordLabelNode { get; set; }
	// 音标标签：位于单词下方。
	[Export] public Label PhoneticLabelNode { get; set; }
	// 编辑按钮：位于音标行右侧，打开词条编辑对话框。
	[Export] public Button EditButtonNode { get; set; }
	// 更新按钮：位于编辑按钮右侧，确认后先查基础词库、再按需调用 AI。
	[Export] public Button UpdateButtonNode { get; set; }
	// 考试标签：显示 CET-4、考研等离线词库标签。
	[Export] public Label TagsLabelNode { get; set; }
	// 操作按钮插槽：由使用方按需放入按钮。
	[Export] public HBoxContainer ActionSlotNode { get; set; }
	// 释义列表容器。
	[Export] public VBoxContainer SensesContainerNode { get; set; }
	// “近义词”标题标签。
	[Export] public Label SynonymsTitleNode { get; set; }
	// 近义词内容标签。
	[Export] public Label SynonymsLabelNode { get; set; }
	// “词组搭配”标题标签。
	[Export] public Label PhrasesTitleNode { get; set; }
	// 词组搭配列表容器。
	[Export] public VBoxContainer PhrasesContainerNode { get; set; }
	// “例句”标题标签。
	[Export] public Label ExamplesTitleNode { get; set; }
	// 例句列表容器。
	[Export] public VBoxContainer ExamplesContainerNode { get; set; }
	// “派生词”标题标签。
	[Export] public Label DerivativesTitleNode { get; set; }
	// 派生词列表容器。
	[Export] public VBoxContainer DerivativesContainerNode { get; set; }
	// 补全提示容器：仅在更新后显示一行结果说明。
	[Export] public VBoxContainer CompletionBarNode { get; set; }
	// 补全状态提示文字。
	[Export] public Label CompletionStatusLabelNode { get; set; }
	// 注释输入框。
	[Export] public TextEdit NoteTextEditNode { get; set; }

	// ==================== 状态 ====================

	// 当前展示的词条，注释内容写回该词条。
	private DictionaryEntry CurrentEntry;
	// 程序设置注释文本时抑制回调，避免误判为用户输入。
	private bool SuppressNoteEvents;
	// 注释是否有未保存的修改。
	private bool NoteDirty;
	// 词典数据存储（自动加载单例）。
	private DictionaryStore DictionaryStoreNode;
	// 离线词库来源（自动加载单例）：为缺少标签的旧词条补标签。
	private DictionarySources DictionarySourcesNode;
	// 偏好配置（自动加载单例）：控制是否显示英文释义说明。
	private ReviewConfig ReviewConfigNode;
	// AI 词典（自动加载单例）：补全缺失信息。
	private AiDictionary AiDictionaryNode;
	// 应用内对话框（自动加载单例）：更新前确认。
	private GlassDialog DialogNode;
	// 是否正在为本词条请求补全。
	private bool IsCompleting;
	// 正在补全的词头，用于过滤其他词条的补全结果。
	private string CompletingHeadword = string.Empty;

	public override void _Ready()
	{
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		DictionarySourcesNode = GetNode<DictionarySources>("/root/DictionarySources");
		ReviewConfigNode = GetNode<ReviewConfig>("/root/ReviewConfig");
		AiDictionaryNode = GetNode<AiDictionary>("/root/AiDictionary");
		DialogNode = GetNode<GlassDialog>("/root/GlassDialog");
		ReviewConfigNode.ShowEnglishDefinitionChanged += OnShowEnglishDefinitionChanged;
		AiDictionaryNode.CompletionSucceeded += OnCompletionSucceeded;
		AiDictionaryNode.CompletionFailed += OnCompletionFailed;
		UpdateButtonNode.Pressed += OnUpdatePressed;
		EditButtonNode.Pressed += OnEditPressed;
		NoteTextEditNode.TextChanged += OnNoteTextChanged;
		NoteTextEditNode.FocusExited += OnNoteFocusExited;
	}

	public void Bind(DictionaryEntry Entry)
	{
		// 切换词条前先保存上一条未提交的注释。
		FlushNote();
		CurrentEntry = Entry;
		HeadwordLabelNode.Text = Entry.Headword ?? string.Empty;

		var Phonetic = (Entry.Phonetic ?? string.Empty).Trim();
		PhoneticLabelNode.Text = Phonetic;
		PhoneticLabelNode.Visible = Phonetic.Length > 0;

		// 已导入或早期缓存下来的词条没有考试标签：按需从离线词库补一次。
		if ((Entry.Tags == null || Entry.Tags.Count == 0) && DictionarySourcesNode != null)
			DictionarySourcesNode.EnrichTags(Entry);

		// 考试标签：只对带标签的词条显示。
		var TagLabels = new List<string>();
		foreach (var Code in Entry.Tags ?? new List<string>())
		{
			if (!string.IsNullOrWhiteSpace(Code))
				TagLabels.Add(DictionaryTags.ToLabel(Code));
		}
		TagsLabelNode.Text = string.Join(" · ", TagLabels);
		TagsLabelNode.Visible = TagLabels.Count > 0;

		SuppressNoteEvents = true;
		NoteTextEditNode.Text = Entry.Note ?? string.Empty;
		SuppressNoteEvents = false;
		NoteDirty = false;

		// 释义：英文释义说明可在设置中关闭。
		var ShowDefinition = ReviewConfigNode != null && ReviewConfigNode.ShowEnglishDefinition;
		ClearContainer(SensesContainerNode);
		foreach (var Sense in Entry.Senses ?? new List<DictionarySense>())
		{
			if (Sense == null)
				continue;
			var Primary = $"{Sense.Pos} {Sense.Translation}".Trim();
			AddLine(SensesContainerNode, Primary, ShowDefinition ? Sense.Definition : string.Empty, 18, 15);
		}

		// 近义词
		var Synonyms = Entry.Synonyms ?? new List<string>();
		SynonymsTitleNode.Visible = Synonyms.Count > 0;
		SynonymsLabelNode.Visible = Synonyms.Count > 0;
		SynonymsLabelNode.Text = string.Join(" · ", Synonyms);

		// 词组搭配
		var Phrases = Entry.Phrases ?? new List<DictionaryPhrase>();
		PhrasesTitleNode.Visible = Phrases.Count > 0;
		ClearContainer(PhrasesContainerNode);
		foreach (var Phrase in Phrases)
		{
			if (Phrase == null)
				continue;
			AddLine(PhrasesContainerNode, $"{Phrase.Phrase} — {Phrase.Meaning}", string.Empty, 16, 15);
		}

		// 例句
		var Examples = Entry.Examples ?? new List<DictionaryExample>();
		ExamplesTitleNode.Visible = Examples.Count > 0;
		ClearContainer(ExamplesContainerNode);
		foreach (var Example in Examples)
		{
			if (Example == null)
				continue;
			AddLine(ExamplesContainerNode, Example.En, Example.Zh, 16, 15);
		}

		// 派生词
		var Derivatives = Entry.Derivatives ?? new List<DictionaryDerivative>();
		DerivativesTitleNode.Visible = Derivatives.Count > 0;
		ClearContainer(DerivativesContainerNode);
		foreach (var Derivative in Derivatives)
		{
			if (Derivative == null)
				continue;
			AddLine(DerivativesContainerNode, $"{Derivative.Word} — {Derivative.Meaning}", string.Empty, 16, 15);
		}

		CompletionStatusLabelNode.Text = string.Empty;
		CompletionBarNode.Visible = false;
		UpdateCompletionBar();
	}

	// ==================== 编辑词条 ====================

	// 打开词条编辑对话框，保存后刷新当前词条展示。
	private void OnEditPressed()
	{
		if (CurrentEntry == null)
			return;
		var Dialog = GetNodeOrNull<EntryEditDialog>("/root/EntryEditDialog");
		Dialog?.Open(CurrentEntry, () => Bind(CurrentEntry));
	}

	// ==================== 更新词条 ====================

	// 更新按钮状态：有缺失内容时图标转琥珀色，tooltip 里说明缺什么、上次何时更新。
	private void UpdateCompletionBar()
	{
		if (UpdateButtonNode == null)
			return;

		if (CurrentEntry == null)
		{
			UpdateButtonNode.Disabled = false;
			UpdateButtonNode.Modulate = Colors.White;
			UpdateButtonNode.TooltipText = "更新词条信息";
			return;
		}

		var Missing = DescribeMissing(CurrentEntry);
		UpdateButtonNode.Disabled = IsCompleting;
		UpdateButtonNode.TooltipText = Missing.Length == 0
			? $"更新词条信息（上次更新：{FormatUpdatedAt(CurrentEntry.UpdatedAt)}）"
			: $"更新词条信息（缺：{Missing}）";
		UpdateButtonNode.Modulate = Missing.Length == 0
			? Colors.White
			: new Color(1f, 0.82f, 0.45f);
	}

	// 列出词条缺失的内容；音标为旧式转写时也算缺失，因为显示出来就是错的。
	private static string DescribeMissing(DictionaryEntry Entry)
	{
		var Parts = new List<string>();
		if (DictionarySources.IsLegacyPhonetic(Entry.Phonetic))
			Parts.Add("音标");
		if ((Entry.Synonyms?.Count ?? 0) == 0)
			Parts.Add("近义词");
		if ((Entry.Phrases?.Count ?? 0) == 0)
			Parts.Add("词组");
		if ((Entry.Examples?.Count ?? 0) == 0)
			Parts.Add("例句");
		if ((Entry.Derivatives?.Count ?? 0) == 0)
			Parts.Add("派生词");
		return string.Join("、", Parts);
	}

	// 时间戳转成本地时间文本；0 表示从来没更新过。
	private static string FormatUpdatedAt(long Seconds)
	{
		if (Seconds <= 0)
			return "从未更新";
		return DateTimeOffset.FromUnixTimeSeconds(Seconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
	}

	// 更新按钮：先弹确认框说明现状与费用，确认后才真正发起更新。
	private void OnUpdatePressed()
	{
		if (CurrentEntry == null || IsCompleting)
			return;

		var Missing = DescribeMissing(CurrentEntry);
		var Known = DictionarySourcesNode != null
			&& DictionarySourcesNode.LookupAny(CurrentEntry.Headword) != null;

		var Lines = new List<string>
		{
			CurrentEntry.Headword,
			$"上次更新：{FormatUpdatedAt(CurrentEntry.UpdatedAt)}",
			Missing.Length == 0 ? "当前内容完整，更新会让 AI 重新校对音标与释义。" : $"缺少内容：{Missing}",
			string.Empty,
			Known
				? "会先查内置离线词库（不产生费用），未被覆盖的内容再调用 AI。"
				: "内置离线词库未收录该词，将直接调用 AI 接口，可能产生费用。",
		};

		DialogNode.ShowConfirm("更新词条信息", string.Join("\n", Lines), "更新", RunUpdate);
	}

	// 执行更新：先走内置离线词库（基础词库 → 全量 ECDICT），仍有缺口才交给 AI。
	private void RunUpdate()
	{
		if (CurrentEntry == null)
			return;

		CompletionBarNode.Visible = true;
		CompletionStatusLabelNode.Text = string.Empty;
		IsCompleting = true;
		CompletingHeadword = CurrentEntry.Headword;

		if (TryCompleteOffline())
		{
			IsCompleting = false;
			CompletingHeadword = string.Empty;
			UpdateCompletionBar();
			return;
		}

		CompletionStatusLabelNode.Text = "正在调用 AI 更新…";
		UpdateCompletionBar();
		AiDictionaryNode.CompleteEntry(CurrentEntry.Headword, GetPrimaryTranslation(CurrentEntry));
	}

	// 用内置离线词库更新当前词条；命中并真的补上内容时返回 true。
	private bool TryCompleteOffline()
	{
		if (CurrentEntry == null || DictionarySourcesNode == null)
			return false;

		var Hit = DictionarySourcesNode.LookupAny(CurrentEntry.Headword);
		if (Hit == null)
			return false;

		if (!DictionaryStoreNode.ApplyBaseCompletion(CurrentEntry.Headword, Hit))
			return false;

		Bind(CurrentEntry);
		CompletionBarNode.Visible = true;
		CompletionStatusLabelNode.Text = "已用内置离线词库更新（未调用 AI）。";
		return true;
	}

	private void OnCompletionSucceeded(string Headword, List<DictionaryEntry> Entries)
	{
		if (!IsCompleting
			|| CurrentEntry == null
			|| !string.Equals(Headword, CurrentEntry.Headword, StringComparison.OrdinalIgnoreCase))
			return;

		IsCompleting = false;
		CompletingHeadword = string.Empty;

		var Completion = PickCompletion(Headword, Entries);
		var Changed = Completion != null && DictionaryStoreNode.ApplyCompletion(CurrentEntry.Headword, Completion);

		Bind(CurrentEntry);
		CompletionBarNode.Visible = true;
		CompletionStatusLabelNode.Text = Changed
			? $"已更新词条信息（{FormatUpdatedAt(CurrentEntry.UpdatedAt)}）。"
			: "AI 没有返回新的内容，请稍后再试。";
	}

	private void OnCompletionFailed(string Headword, string Message)
	{
		if (!IsCompleting
			|| CurrentEntry == null
			|| !string.Equals(Headword, CurrentEntry.Headword, StringComparison.OrdinalIgnoreCase))
			return;

		IsCompleting = false;
		CompletingHeadword = string.Empty;
		CompletionBarNode.Visible = true;
		CompletionStatusLabelNode.Text = Message;
		UpdateCompletionBar();
	}

	// 从 AI 返回的词条里挑选与当前词头一致的一条；没有匹配时退回第一条。
	private static DictionaryEntry PickCompletion(string Headword, List<DictionaryEntry> Entries)
	{
		if (Entries == null || Entries.Count == 0)
			return null;
		foreach (var Entry in Entries)
		{
			if (Entry != null && string.Equals(Entry.Headword, Headword, StringComparison.OrdinalIgnoreCase))
				return Entry;
		}
		return Entries[0];
	}

	private static string GetPrimaryTranslation(DictionaryEntry Entry)
	{
		foreach (var Sense in Entry?.Senses ?? new List<DictionarySense>())
		{
			if (Sense != null && !string.IsNullOrWhiteSpace(Sense.Translation))
				return Sense.Translation.Trim();
		}
		return string.Empty;
	}

	private static void AddLine(VBoxContainer Parent, string Primary, string Secondary, int PrimarySize, int SecondarySize)
	{
		if (string.IsNullOrWhiteSpace(Primary) && string.IsNullOrWhiteSpace(Secondary))
			return;
		var Line = LineScene.Instantiate<EntryLine>();
		Parent.AddChild(Line);
		Line.SetContent(Primary, Secondary, PrimarySize, SecondarySize);
	}

	private static void ClearContainer(VBoxContainer Container)
	{
		foreach (Node Child in Container.GetChildren())
		{
			Container.RemoveChild(Child);
			Child.QueueFree();
		}
	}

	// 注释内容变化时写回词条，等待失焦后统一保存。
	private void OnNoteTextChanged()
	{
		if (SuppressNoteEvents || CurrentEntry == null)
			return;
		CurrentEntry.Note = NoteTextEditNode.Text;
		// 基础词条一旦写入注释就变成用户数据，否则保存时会被过滤掉。
		if (string.Equals(CurrentEntry.Source, "base", StringComparison.OrdinalIgnoreCase))
			CurrentEntry.Source = "user";
		NoteDirty = true;
	}

	// 注释框失去焦点时保存词典，避免每次按键都写文件。
	private void OnNoteFocusExited()
	{
		FlushNote();
	}

	// 把未保存的注释写回词典文件。
	private void FlushNote()
	{
		if (!NoteDirty)
			return;
		NoteDirty = false;
		if (DictionaryStoreNode != null && IsInstanceValid(DictionaryStoreNode))
			DictionaryStoreNode.SaveStore();
	}

	// 显示开关变化后重新绑定当前词条，让已打开的详情立即更新。
	private void OnShowEnglishDefinitionChanged()
	{
		if (CurrentEntry != null)
			Bind(CurrentEntry);
	}

	// 详情被销毁前补一次保存，避免刚输入就切换页面导致注释丢失。
	public override void _ExitTree()
	{
		if (ReviewConfigNode != null && IsInstanceValid(ReviewConfigNode))
			ReviewConfigNode.ShowEnglishDefinitionChanged -= OnShowEnglishDefinitionChanged;
		if (AiDictionaryNode != null && IsInstanceValid(AiDictionaryNode))
		{
			AiDictionaryNode.CompletionSucceeded -= OnCompletionSucceeded;
			AiDictionaryNode.CompletionFailed -= OnCompletionFailed;
		}
		FlushNote();
	}
}