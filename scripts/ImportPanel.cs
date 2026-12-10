using System;
using System.Collections.Generic;
using Godot;

public partial class ImportPanel : Control
{
	// ==================== 常量 ====================

	// 单次 AI 转换允许的最大字符数，超过则提示用户拆分文件。
	private const int MaxAiInputChars = 30000;

	// 弱化提示文字颜色（灰色）。
	private static readonly Color ColorMuted = Color.FromHtml("#9aa4b8");
	// 强调文字颜色（蓝色），用于进行中等提示。
	private static readonly Color ColorAccent = Color.FromHtml("#7aa2f7");
	// 成功文字颜色（绿色）。
	private static readonly Color ColorSuccess = Color.FromHtml("#7fd28a");
	// 错误文字颜色（红色）。
	private static readonly Color ColorError = Color.FromHtml("#f28b82");

	// 导入格式说明文本，展示给用户参考标准 JSON 结构。
	private const string FormatRequirements = """
		支持导入 UTF-8 编码的 JSON 文件，标准结构如下：

		{
		  "entries": [
		    {
		      "headword": "apple",
		      "phonetic": "/ˈæp.əl/",
		      "senses": [
		        { "pos": "n.", "translation": "苹果", "definition": "a round fruit" }
		      ],
		      "synonyms": ["pome"],
		      "phrases": [{ "phrase": "an apple a day", "meaning": "一天一苹果" }],
		      "examples": [{ "en": "I ate an apple.", "zh": "我吃了一个苹果。" }],
		      "derivatives": [{ "word": "applelike", "meaning": "像苹果的" }]
		    }
		  ]
		}

		必填字段：headword、senses 中至少一条 translation。
		可选字段：phonetic、synonyms、phrases、examples、derivatives。
		也支持直接使用词条数组 [ ... ]，或本软件生成的 dictionary.json。
		""";

	// ==================== 节点引用（在场景中赋值） ====================

	// 格式说明文本框：显示支持导入的 JSON 结构。
	[Export] public TextEdit FormatTextNode { get; set; }
	// 文件路径输入框：显示当前选中的文件路径。
	[Export] public LineEdit FilePathInputNode { get; set; }
	// 选择文件按钮：打开文件对话框。
	[Export] public Button ChooseFileButtonNode { get; set; }
	// 状态提示标签：显示检测与导入结果。
	[Export] public Label StatusLabelNode { get; set; }
	// 直接导入按钮：检测到兼容格式时可直接导入。
	[Export] public Button DirectImportButtonNode { get; set; }
	// AI 转换按钮：格式不兼容时调用 AI 转换。
	[Export] public Button AiConvertButtonNode { get; set; }
	// 关闭按钮：关闭导入面板。
	[Export] public Button CloseButtonNode { get; set; }
	// 弹窗居中容器：控制面板宽度与左右留白。
	[Export] public MarginContainer DialogCenterNode { get; set; }
	// 遮罩层：打开与关闭时淡入淡出。
	[Export] public ColorRect ScrimNode { get; set; }
	// 弹窗面板：播放打开与关闭动画。
	[Export] public Control DialogPanelNode { get; set; }

	// ==================== 自动加载 ====================

	// 词典存储节点：负责保存与导入词条。
	private DictionaryStore DictionaryStoreNode;
	// AI 词典节点：负责调用 AI 转换格式。
	private AiDictionary AiDictionaryNode;
	// API 配置节点：判断是否已配置 AI 接口。
	private ApiConfig ApiConfigNode;
	// 应用内文件选择器（自动加载单例）。
	private FilePicker FilePickerNode;

	// ==================== 状态 ====================

	// 当前选中文件的原始文本内容。
	private string RawText = string.Empty;
	// 已成功解析出的词条列表，用于直接导入。
	private List<DictionaryEntry> ParsedEntries = new();

	public override void _Ready()
	{
		DictionaryStoreNode = GetNode<DictionaryStore>("/root/DictionaryStore");
		AiDictionaryNode = GetNode<AiDictionary>("/root/AiDictionary");
		ApiConfigNode = GetNode<ApiConfig>("/root/ApiConfig");
		FilePickerNode = GetNode<FilePicker>("/root/FilePicker");

		FormatTextNode.Text = FormatRequirements;

		ChooseFileButtonNode.Pressed += OnChooseFilePressed;
		DirectImportButtonNode.Pressed += OnDirectImportPressed;
		AiConvertButtonNode.Pressed += OnAiConvertPressed;
		CloseButtonNode.Pressed += ClosePanel;
		AiDictionaryNode.ConversionSucceeded += OnConversionSucceeded;
		AiDictionaryNode.ConversionFailed += OnConversionFailed;

		Resized += UpdateDialogMargins;
		UpdateDialogMargins();
	}

	// 窄屏铺满，宽屏限制弹窗宽度并居中。
	private void UpdateDialogMargins()
	{
		const float MaxDialogWidth = 560.0f;
		var Side = Mathf.Max(16.0f, (Size.X - MaxDialogWidth) * 0.5f);
		var Margin = (int)Side;
		DialogCenterNode.AddThemeConstantOverride("margin_left", Margin);
		DialogCenterNode.AddThemeConstantOverride("margin_right", Margin);
	}

	// ==================== 面板控制 ====================

	public void OpenPanel()
	{
		RawText = string.Empty;
		ParsedEntries = new List<DictionaryEntry>();
		FilePathInputNode.Text = string.Empty;
		DirectImportButtonNode.Visible = false;
		AiConvertButtonNode.Visible = false;
		AiConvertButtonNode.Disabled = false;
		SetStatus("选择 JSON 或文本文件后会自动检测格式。", ColorMuted);
		Visible = true;
		UiMotion.PlayPanelOpen(this, ScrimNode, DialogPanelNode);
	}

	public void ClosePanel()
	{
		UiMotion.PlayPanelClose(this, ScrimNode, DialogPanelNode, FinishClose);
	}

	// 关闭动画结束后真正隐藏面板。
	private void FinishClose()
	{
		Visible = false;
	}

	// ==================== 文件检测与导入 ====================

	private void OnChooseFilePressed()
	{
		FilePickerNode.Open("选择词典文件", new[] { "json", "txt" }, GetCurrentDirectory(), OnFileSelected);
	}

	// 上次选择过文件时，从该文件所在目录继续浏览。
	private string GetCurrentDirectory()
	{
		var Current = FilePathInputNode.Text.Trim();
		if (Current.Length == 0)
			return string.Empty;
		var Directory = System.IO.Path.GetDirectoryName(Current);
		return string.IsNullOrWhiteSpace(Directory) ? string.Empty : Directory;
	}

	private void OnFileSelected(string Path)
	{
		FilePathInputNode.Text = Path;
		RawText = string.Empty;
		ParsedEntries = new List<DictionaryEntry>();
		DirectImportButtonNode.Visible = false;
		AiConvertButtonNode.Visible = false;

		using var File = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
		if (File == null)
		{
			SetStatus($"无法打开文件（错误码 {(int)FileAccess.GetOpenError()}）。", ColorError);
			return;
		}

		RawText = File.GetAsText();
		if (string.IsNullOrWhiteSpace(RawText))
		{
			SetStatus("文件内容为空。", ColorError);
			return;
		}

		if (DictionaryStore.TryParseImport(RawText, out var Entries, out var ParseError))
		{
			ParsedEntries = Entries;
			SetStatus($"检测到 {Entries.Count} 个兼容词条，可以直接导入。", ColorSuccess);
			DirectImportButtonNode.Visible = true;
			return;
		}

		ParsedEntries = new List<DictionaryEntry>();
		if (ApiConfigNode.IsConfigured())
			SetStatus($"未检测到兼容格式：{ParseError}\n可以使用 AI 转换为标准格式后导入。", ColorError);
		else
			SetStatus($"未检测到兼容格式：{ParseError}\n请先在「AI 设置」中填写接口信息，再使用 AI 转换。", ColorError);

		AiConvertButtonNode.Visible = true;
		AiConvertButtonNode.Disabled = !ApiConfigNode.IsConfigured();
	}

	private void OnDirectImportPressed()
	{
		if (ParsedEntries.Count == 0)
			return;

		var Record = DictionaryStoreNode.ImportEntries(
			ParsedEntries, GetDictionaryName(), FilePathInputNode.Text, out var Updated, out var Skipped);
		SetStatus(BuildImportSummary("导入完成", Record, Updated, Skipped), ColorSuccess);
		DirectImportButtonNode.Visible = false;
		AiConvertButtonNode.Visible = false;
	}

	private void OnAiConvertPressed()
	{
		if (RawText.Length == 0)
		{
			SetStatus("请先选择要导入的文件。", ColorError);
			return;
		}
		if (RawText.Length > MaxAiInputChars)
		{
			SetStatus($"文件内容约 {RawText.Length} 字符，超过单次 AI 转换上限（{MaxAiInputChars} 字符），请拆分后再试。", ColorError);
			return;
		}
		if (!ApiConfigNode.IsConfigured())
		{
			SetStatus("请先在「AI 设置」中填写接口地址和模型名称。", ColorError);
			return;
		}

		DirectImportButtonNode.Visible = false;
		AiConvertButtonNode.Visible = false;
		SetStatus("正在调用 AI 转换格式，请稍候…", ColorAccent);
		AiDictionaryNode.ConvertDictionary(RawText);
	}

	private void OnConversionSucceeded(List<DictionaryEntry> Entries)
	{
		var Record = DictionaryStoreNode.ImportEntries(
			Entries, GetDictionaryName(), FilePathInputNode.Text, out var Updated, out var Skipped);
		SetStatus(BuildImportSummary("AI 转换完成", Record, Updated, Skipped), ColorSuccess);
		AiConvertButtonNode.Visible = false;
	}

	private void OnConversionFailed(string Message)
	{
		SetStatus("AI 转换失败：" + Message, ColorError);
		if (RawText.Length > 0)
		{
			AiConvertButtonNode.Visible = true;
			AiConvertButtonNode.Disabled = false;
		}
	}

	// ==================== 提示信息 ====================

	// 用文件名作为词典名称，便于在设置页识别与重命名。
	private string GetDictionaryName()
	{
		var Path = FilePathInputNode.Text.Trim();
		if (Path.Length == 0)
			return "导入词典";

		var Name = System.IO.Path.GetFileNameWithoutExtension(Path);
		return string.IsNullOrWhiteSpace(Name) ? "导入词典" : Name;
	}

	private static string BuildImportSummary(string Prefix, DictionaryRecord Record, int Updated, int Skipped)
	{
		var DictionaryName = Record?.Name ?? "未命名词典";
		var Summary = $"{Prefix}：已创建词典「{DictionaryName}」，共 {Record?.Words.Count ?? 0} 个词条";
		if (Updated > 0)
			Summary += $"，更新 {Updated} 个";
		if (Skipped > 0)
			Summary += $"，跳过 {Skipped} 个无效词条";
		return Summary + "。";
	}

	private void SetStatus(string Message, Color StatusColor)
	{
		StatusLabelNode.Text = Message;
		StatusLabelNode.AddThemeColorOverride("font_color", StatusColor);
	}
}
