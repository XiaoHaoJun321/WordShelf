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
	// 补全提示容器：词条缺失信息时显示。
	[Export] public VBoxContainer CompletionBarNode { get; set; }
	// 补全按钮：点击后请求 AI 补全缺失信息。
	[Export] public Button CompleteButtonNode { get; set; }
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
	// 偏好配置（自动加载单例）：控制是否显示英文释义说明。
	private ReviewConfig ReviewConfigNode;
	// AI 词典（自动加载单例）：补全缺失信息。
	private AiDictionary AiDictionaryNode;
	// 是否正在为本词条请求补全。
	private bool IsCompleting;
	// 正在补全的词头，用于过滤其他词条的补全结果。
	private string CompletingHeadword = string.Empty;

	public override void _Ready()
	{
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		ReviewConfigNode = GetNode<ReviewConfig>("/root/ReviewConfig");
		AiDictionaryNode = GetNode<AiDictionary>("/root/AiDictionary");
		ReviewConfigNode.ShowEnglishDefinitionChanged += OnShowEnglishDefinitionChanged;
		AiDictionaryNode.CompletionSucceeded += OnCompletionSucceeded;
		AiDictionaryNode.CompletionFailed += OnCompletionFailed;
		CompleteButtonNode.Pressed += OnCompletePressed;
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

	// ==================== AI 补全 ====================
	// 缺少近义词、词组、例句或派生词时显示补全入口。
	private void UpdateCompletionBar()
	{
		if (CurrentEntry == null)
		{
			CompletionBarNode.Visible = false;
			return;
		}

		CompletionBarNode.Visible = HasMissingSections(CurrentEntry);

		var CompletingThis = IsCompleting
			&& string.Equals(CompletingHeadword, CurrentEntry.Headword, StringComparison.OrdinalIgnoreCase);
		CompleteButtonNode.Disabled = IsCompleting;
		CompleteButtonNode.Text = CompletingThis
			? "正在补全…"
			: "补全缺失信息（例句 / 词组 / 近义词 / 派生词）";
	}

	private static bool HasMissingSections(DictionaryEntry Entry)
	{
		return (Entry.Synonyms?.Count ?? 0) == 0
			|| (Entry.Phrases?.Count ?? 0) == 0
			|| (Entry.Examples?.Count ?? 0) == 0
			|| (Entry.Derivatives?.Count ?? 0) == 0;
	}

	private void OnCompletePressed()
	{
		if (CurrentEntry == null || IsCompleting || !HasMissingSections(CurrentEntry))
			return;

		IsCompleting = true;
		CompletingHeadword = CurrentEntry.Headword;
		CompletionStatusLabelNode.Text = string.Empty;
		UpdateCompletionBar();
		AiDictionaryNode.CompleteEntry(CurrentEntry.Headword, GetPrimaryTranslation(CurrentEntry));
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
		CompletionStatusLabelNode.Text = Changed
			? "已补全缺失的信息。"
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