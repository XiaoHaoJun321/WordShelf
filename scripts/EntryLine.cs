using Godot;

public partial class EntryLine : VBoxContainer
{
	// 主文本颜色：词条或主要内容的浅色字色。
	private static readonly Color ColorText = Color.FromHtml("#e8ecf4");
	// 次要文本颜色：译文、补充说明等弱化字色。
	private static readonly Color ColorMuted = Color.FromHtml("#9aa4b8");

	// ==================== 节点引用（在场景中赋值） ====================

	// 主标签节点：显示主文本（如单词或词条名）。
	[Export] public Label PrimaryLabelNode { get; set; }
	// 次标签节点：显示副文本（如释义或补充说明）。
	[Export] public Label SecondaryLabelNode { get; set; }

	public void SetContent(string Primary, string Secondary, int PrimarySize = 16, int SecondarySize = 15)
	{
		PrimaryLabelNode.Text = Primary;
		PrimaryLabelNode.AddThemeFontSizeOverride("font_size", PrimarySize);
		PrimaryLabelNode.AddThemeColorOverride("font_color", ColorText);

		SecondaryLabelNode.Text = Secondary;
		SecondaryLabelNode.AddThemeFontSizeOverride("font_size", SecondarySize);
		SecondaryLabelNode.AddThemeColorOverride("font_color", ColorMuted);
		SecondaryLabelNode.Visible = !string.IsNullOrWhiteSpace(Secondary);
	}
}
