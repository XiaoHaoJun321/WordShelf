using System;
using System.Collections.Generic;
using Godot;

// 词条编辑对话框：应用内玻璃弹窗，修改音标、释义、近义词、词组、例句与派生词。
// 由 WordDetail 在音标行的铅笔按钮触发，保存后写回词典文件。
public partial class EntryEditDialog : CanvasLayer
{
	// ==================== 节点引用（在场景中赋值） ====================

	[Export] public Control OverlayNode { get; set; }
	[Export] public ColorRect ScrimNode { get; set; }
	[Export] public MarginContainer CenterNode { get; set; }
	// 弹窗面板：播放打开与关闭动画。
	[Export] public Control DialogPanelNode { get; set; }
	[Export] public Label TitleLabelNode { get; set; }
	[Export] public LineEdit PhoneticInputNode { get; set; }
	[Export] public TextEdit SensesInputNode { get; set; }
	[Export] public LineEdit SynonymsInputNode { get; set; }
	[Export] public TextEdit PhrasesInputNode { get; set; }
	[Export] public TextEdit ExamplesInputNode { get; set; }
	[Export] public TextEdit DerivativesInputNode { get; set; }
	[Export] public Button CancelButtonNode { get; set; }
	[Export] public Button SaveButtonNode { get; set; }

	// 面板最大宽度。
	private const float MaxDialogWidth = 460f;

	// 词典数据存储（自动加载单例）。
	private DictionaryStore DictionaryStoreNode;
	// 当前正在编辑的词条。
	private DictionaryEntry CurrentEntry;
	// 保存成功后的回调（用于刷新详情展示）。
	private Action SavedAction;

	public override void _Ready()
	{
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		ScrimNode.GuiInput += OnScrimInput;
		CancelButtonNode.Pressed += Close;
		SaveButtonNode.Pressed += OnSavePressed;
		OverlayNode.Resized += UpdateLayout;
		UpdateLayout();
		Visible = false;
	}

	// ==================== 对外接口 ====================

	// 打开编辑器并载入词条内容。
	public void Open(DictionaryEntry Entry, Action OnSaved = null)
	{
		if (Entry == null)
			return;

		CurrentEntry = Entry;
		SavedAction = OnSaved;
		TitleLabelNode.Text = $"编辑词条 · {Entry.Headword}";

		PhoneticInputNode.Text = Entry.Phonetic ?? string.Empty;
		SensesInputNode.Text = JoinSenses(Entry.Senses);
		SynonymsInputNode.Text = string.Join(", ", Entry.Synonyms ?? new List<string>());
		PhrasesInputNode.Text = JoinPairs(Entry.Phrases, Pair => Pair.Phrase, Pair => Pair.Meaning);
		ExamplesInputNode.Text = JoinPairs(Entry.Examples, Pair => Pair.En, Pair => Pair.Zh);
		DerivativesInputNode.Text = JoinPairs(Entry.Derivatives, Pair => Pair.Word, Pair => Pair.Meaning);

		Visible = true;
		UpdateLayout();
		UiMotion.PlayPanelOpen(this, ScrimNode, DialogPanelNode);
	}

	// ==================== 保存与关闭 ====================

	private void OnSavePressed()
	{
		if (CurrentEntry == null)
		{
			Close();
			return;
		}

		CurrentEntry.Phonetic = PhoneticInputNode.Text.Trim();
		CurrentEntry.Senses = ParseSenses(SensesInputNode.Text);
		CurrentEntry.Synonyms = ParseSynonyms(SynonymsInputNode.Text);
		CurrentEntry.Phrases = ParsePhrases(PhrasesInputNode.Text);
		CurrentEntry.Examples = ParseExamples(ExamplesInputNode.Text);
		CurrentEntry.Derivatives = ParseDerivatives(DerivativesInputNode.Text);
		// 手动编辑过的词条不再让 AI 补全覆盖其音标与释义。
		CurrentEntry.Source = "user";

		DictionaryStoreNode?.SaveStore();

		var Callback = SavedAction;
		Close();
		Callback?.Invoke();
	}

	private void Close()
	{
		// 立即清空编辑状态，避免关闭动画期间重复保存；隐藏放到动画结束后。
		CurrentEntry = null;
		SavedAction = null;
		UiMotion.PlayPanelClose(this, ScrimNode, DialogPanelNode, FinishClose);
	}

	// 关闭动画结束后真正隐藏编辑器。
	private void FinishClose()
	{
		Visible = false;
	}

	private void OnScrimInput(InputEvent Event)
	{
		if (Event is InputEventMouseButton MouseEvent
			&& MouseEvent.ButtonIndex == MouseButton.Left
			&& MouseEvent.Pressed)
		{
			Close();
		}
	}

	public override void _UnhandledInput(InputEvent Event)
	{
		if (!Visible)
			return;
		if (Event.IsActionPressed("ui_cancel"))
		{
			Close();
			GetViewport().SetInputAsHandled();
		}
	}

	// 宽屏时限制面板宽度并居中，窄屏保留固定留白。
	private void UpdateLayout()
	{
		var Side = Mathf.Max(16f, (OverlayNode.Size.X - MaxDialogWidth) * 0.5f);
		CenterNode.AddThemeConstantOverride("margin_left", (int)Side);
		CenterNode.AddThemeConstantOverride("margin_right", (int)Side);
	}

	// ==================== 文本与数据互转 ====================

	private static string JoinSenses(List<DictionarySense> Senses)
	{
		if (Senses == null)
			return string.Empty;

		var Lines = new List<string>();
		foreach (var Sense in Senses)
		{
			if (Sense == null)
				continue;
			var Parts = new List<string>
			{
				(Sense.Pos ?? string.Empty).Trim(),
				(Sense.Translation ?? string.Empty).Trim(),
				(Sense.Definition ?? string.Empty).Trim(),
			};
			while (Parts.Count > 1 && Parts[^1].Length == 0)
				Parts.RemoveAt(Parts.Count - 1);
			if (Parts.Count == 0)
				continue;
			Lines.Add(string.Join("|", Parts));
		}
		return string.Join("\n", Lines);
	}

	private static string JoinPairs<T>(List<T> Items, Func<T, string> First, Func<T, string> Second)
		where T : class
	{
		if (Items == null)
			return string.Empty;

		var Lines = new List<string>();
		foreach (var Item in Items)
		{
			if (Item == null)
				continue;
			var A = (First(Item) ?? string.Empty).Trim();
			var B = (Second(Item) ?? string.Empty).Trim();
			if (A.Length == 0 && B.Length == 0)
				continue;
			Lines.Add(B.Length > 0 ? $"{A}|{B}" : A);
		}
		return string.Join("\n", Lines);
	}

	private static List<DictionarySense> ParseSenses(string Text)
	{
		var Result = new List<DictionarySense>();
		foreach (var Line in SplitLines(Text))
		{
			var Parts = SplitParts(Line);
			if (Parts.Count == 0)
				continue;

			var Sense = new DictionarySense();
			if (Parts.Count == 1)
			{
				Sense.Translation = Parts[0];
			}
			else
			{
				Sense.Pos = Parts[0];
				Sense.Translation = Parts[1];
				if (Parts.Count > 2)
					Sense.Definition = Parts[2];
			}

			if (Sense.Pos.Length + Sense.Translation.Length + Sense.Definition.Length == 0)
				continue;
			Result.Add(Sense);
		}
		return Result;
	}

	private static List<string> ParseSynonyms(string Text)
	{
		var Result = new List<string>();
		var Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var Raw in (Text ?? string.Empty).Split(new[] { ',', '，', '、', ';', '；' }))
		{
			var Item = Raw.Trim();
			if (Item.Length > 0 && Seen.Add(Item))
				Result.Add(Item);
		}
		return Result;
	}

	private static List<DictionaryPhrase> ParsePhrases(string Text)
	{
		var Result = new List<DictionaryPhrase>();
		foreach (var Line in SplitLines(Text))
		{
			var Parts = SplitParts(Line);
			if (Parts.Count == 0)
				continue;
			var Phrase = Parts[0];
			var Meaning = Parts.Count > 1 ? Parts[1] : string.Empty;
			if (Phrase.Length == 0 && Meaning.Length == 0)
				continue;
			Result.Add(new DictionaryPhrase { Phrase = Phrase, Meaning = Meaning });
		}
		return Result;
	}

	private static List<DictionaryExample> ParseExamples(string Text)
	{
		var Result = new List<DictionaryExample>();
		foreach (var Line in SplitLines(Text))
		{
			var Parts = SplitParts(Line);
			if (Parts.Count == 0)
				continue;
			var En = Parts[0];
			var Zh = Parts.Count > 1 ? Parts[1] : string.Empty;
			if (En.Length == 0 && Zh.Length == 0)
				continue;
			Result.Add(new DictionaryExample { En = En, Zh = Zh });
		}
		return Result;
	}

	private static List<DictionaryDerivative> ParseDerivatives(string Text)
	{
		var Result = new List<DictionaryDerivative>();
		foreach (var Line in SplitLines(Text))
		{
			var Parts = SplitParts(Line);
			if (Parts.Count == 0)
				continue;
			var Word = Parts[0];
			var Meaning = Parts.Count > 1 ? Parts[1] : string.Empty;
			if (Word.Length == 0 && Meaning.Length == 0)
				continue;
			Result.Add(new DictionaryDerivative { Word = Word, Meaning = Meaning });
		}
		return Result;
	}

	private static List<string> SplitLines(string Text)
	{
		var Result = new List<string>();
		foreach (var Raw in (Text ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
		{
			var Line = Raw.Trim();
			if (Line.Length > 0)
				Result.Add(Line);
		}
		return Result;
	}

	// 支持半角与全角分隔符；保留中间的空白列，只裁掉末尾空列。
	private static List<string> SplitParts(string Line)
	{
		var Result = new List<string>();
		foreach (var Raw in (Line ?? string.Empty).Replace('｜', '|').Split('|'))
			Result.Add(Raw.Trim());
		while (Result.Count > 0 && Result[^1].Length == 0)
			Result.RemoveAt(Result.Count - 1);
		return Result;
	}
}
