using System;
using System.Collections.Generic;
using Godot;

// 应用内玻璃风格文件选择器：圆角面板 + 目录浏览，替代系统文件对话框。
// 通过自动加载全局使用，选择结果用回调返回。
public partial class FilePicker : CanvasLayer
{
	// ==================== 节点引用（在场景中赋值） ====================

	// 全屏遮罩层。
	[Export] public Control OverlayNode { get; set; }
	// 点击取消的黑色遮罩。
	[Export] public ColorRect ScrimNode { get; set; }
	// 居中容器：负责限制面板最大宽度。
	[Export] public MarginContainer CenterNode { get; set; }
	// 弹窗面板：播放打开与关闭动画。
	[Export] public Control DialogPanelNode { get; set; }
	// 标题标签。
	[Export] public Label TitleLabelNode { get; set; }
	// 返回上一级按钮。
	[Export] public Button UpButtonNode { get; set; }
	// 当前路径输入框，可直接输入路径跳转。
	[Export] public LineEdit PathInputNode { get; set; }
	// 目录与文件列表。
	[Export] public ItemList ItemsNode { get; set; }
	// 提示文字。
	[Export] public Label HintLabelNode { get; set; }
	// 取消按钮。
	[Export] public Button CancelButtonNode { get; set; }
	// 选择按钮。
	[Export] public Button SelectButtonNode { get; set; }

	// 面板最大宽度。
	private const float MaxDialogWidth = 560f;

	// 当前所在目录（统一使用正斜杠）。
	private string CurrentDirectory = string.Empty;
	// 当前允许选择的扩展名（不含点，小写）。
	private string[] Extensions = Array.Empty<string>();
	// 选择文件后的回调。
	private Action<string> SelectedAction;
	// 是否正在播放关闭动画：期间忽略重复选择，避免回调触发两次。
	private bool IsClosing;

	public override void _Ready()
	{
		ScrimNode.GuiInput += OnScrimInput;
		CancelButtonNode.Pressed += Close;
		SelectButtonNode.Pressed += OnSelectPressed;
		UpButtonNode.Pressed += OnUpPressed;
		PathInputNode.TextSubmitted += OnPathSubmitted;
		ItemsNode.ItemActivated += OnItemActivated;
		OverlayNode.Resized += UpdateLayout;
		UpdateLayout();
		Visible = false;
	}

	// ==================== 对外接口 ====================

	// 打开文件选择器。InitialDirectory 为空时从「文档」目录开始。
	public void Open(string Title, string[] AllowedExtensions, string InitialDirectory, Action<string> OnSelected)
	{
		SelectedAction = OnSelected;
		Extensions = NormalizeExtensions(AllowedExtensions);
		TitleLabelNode.Text = Title;
		HintLabelNode.Text = BuildHint();

		var Start = NormalizePath(InitialDirectory);
		if (Start.Length == 0 || !DirAccess.DirExistsAbsolute(Start))
			Start = NormalizePath(OS.GetSystemDir(OS.SystemDir.Documents));
		if (!DirAccess.DirExistsAbsolute(Start))
			Start = NormalizePath(ProjectSettings.GlobalizePath("user://"));

		CurrentDirectory = Start;
		IsClosing = false;
		Visible = true;
		UpdateLayout();
		RefreshList();
		UiMotion.PlayPanelOpen(this, ScrimNode, DialogPanelNode);
		PathInputNode.GrabFocus();
	}

	private void Close()
	{
		if (IsClosing)
			return;

		IsClosing = true;
		UiMotion.PlayPanelClose(this, ScrimNode, DialogPanelNode, FinishClose);
	}

	// 关闭动画结束后真正隐藏面板并清空回调。
	private void FinishClose()
	{
		IsClosing = false;
		Visible = false;
		SelectedAction = null;
	}

	// ==================== 目录浏览 ====================

	private void RefreshList()
	{
		ItemsNode.Clear();
		PathInputNode.Text = CurrentDirectory;

		using var Dir = DirAccess.Open(CurrentDirectory);
		if (Dir == null)
		{
			HintLabelNode.Text = "无法打开目录，请手动输入路径。";
			return;
		}

		var Directories = new List<string>();
		var Files = new List<string>();
		Dir.ListDirBegin();
		var Name = Dir.GetNext();
		while (!string.IsNullOrEmpty(Name))
		{
			if (Name != "." && Name != ".." && !Name.StartsWith('.'))
			{
				if (Dir.CurrentIsDir())
					Directories.Add(Name);
				else if (MatchesExtension(Name))
					Files.Add(Name);
			}
			Name = Dir.GetNext();
		}
		Dir.ListDirEnd();

		Directories.Sort(StringComparer.OrdinalIgnoreCase);
		Files.Sort(StringComparer.OrdinalIgnoreCase);

		foreach (var Directory in Directories)
		{
			var Index = ItemsNode.AddItem("[目录] " + Directory);
			ItemsNode.SetItemMetadata(Index, JoinPath(CurrentDirectory, Directory));
		}
		foreach (var FileName in Files)
		{
			var Index = ItemsNode.AddItem(FileName);
			ItemsNode.SetItemMetadata(Index, JoinPath(CurrentDirectory, FileName));
		}

		HintLabelNode.Text = BuildHint();
	}

	private void OnItemActivated(long Index)
	{
		var Path = GetItemPath((int)Index);
		if (Path.Length == 0)
			return;

		if (DirAccess.DirExistsAbsolute(Path))
			NavigateTo(Path);
		else
			ConfirmSelection(Path);
	}

	private void OnSelectPressed()
	{
		var Selected = ItemsNode.GetSelectedItems();
		if (Selected.Length == 0)
		{
			HintLabelNode.Text = "请先选择一个文件，或双击文件夹进入。";
			return;
		}

		var Path = GetItemPath(Selected[0]);
		if (DirAccess.DirExistsAbsolute(Path))
		{
			NavigateTo(Path);
			return;
		}
		ConfirmSelection(Path);
	}

	private void OnUpPressed()
	{
		// 已到盘符根目录（如 C:/）或系统根目录时不再向上。
		var Clean = CurrentDirectory.TrimEnd('/');
		if (Clean.Length <= 2)
			return;
		NavigateTo(Clean.GetBaseDir());
	}

	private void OnPathSubmitted(string Submitted)
	{
		var Path = NormalizePath(Submitted);
		if (Path.Length == 0)
			return;

		if (DirAccess.DirExistsAbsolute(Path))
		{
			NavigateTo(Path);
			return;
		}

		if (FileAccess.FileExists(Path))
		{
			ConfirmSelection(Path);
			return;
		}

		HintLabelNode.Text = "路径不存在：" + Path;
	}

	private void NavigateTo(string Path)
	{
		var Target = NormalizePath(Path);
		if (Target.Length == 0 || !DirAccess.DirExistsAbsolute(Target))
		{
			HintLabelNode.Text = "目录不存在：" + Path;
			return;
		}
		CurrentDirectory = Target;
		RefreshList();
	}

	private void ConfirmSelection(string Path)
	{
		if (IsClosing)
			return;

		if (!FileAccess.FileExists(Path))
		{
			HintLabelNode.Text = "文件不存在：" + Path;
			return;
		}

		var Callback = SelectedAction;
		Close();
		Callback?.Invoke(Path);
	}

	// ==================== 辅助方法 ====================

	private string GetItemPath(int Index)
	{
		if (Index < 0 || Index >= ItemsNode.ItemCount)
			return string.Empty;
		return ItemsNode.GetItemMetadata(Index).AsString();
	}

	private bool MatchesExtension(string FileName)
	{
		if (Extensions.Length == 0)
			return true;
		var Suffix = System.IO.Path.GetExtension(FileName).TrimStart('.').ToLowerInvariant();
		foreach (var Extension in Extensions)
		{
			if (Suffix == Extension)
				return true;
		}
		return false;
	}

	private string BuildHint()
	{
		if (Extensions.Length == 0)
			return "双击文件夹进入，双击文件或点「选择」完成。";
		var Names = new List<string>();
		foreach (var Extension in Extensions)
			Names.Add("." + Extension);
		return $"只显示 {string.Join(" / ", Names)} 文件，双击文件夹进入，双击文件或点「选择」完成。";
	}

	private static string[] NormalizeExtensions(string[] Raw)
	{
		var Result = new List<string>();
		foreach (var Item in Raw ?? Array.Empty<string>())
		{
			var Clean = (Item ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
			if (Clean.Length > 0)
				Result.Add(Clean);
		}
		return Result.ToArray();
	}

	private static string NormalizePath(string Path)
	{
		var Clean = (Path ?? string.Empty).Trim().Replace('\\', '/');
		while (Clean.Length > 3 && Clean.EndsWith('/'))
			Clean = Clean[..^1];
		return Clean;
	}

	private static string JoinPath(string Directory, string Name)
	{
		return Directory.EndsWith('/') ? Directory + Name : Directory + "/" + Name;
	}

	// 宽屏时限制面板宽度并居中，窄屏保留固定留白。
	private void UpdateLayout()
	{
		var Side = Mathf.Max(16f, (OverlayNode.Size.X - MaxDialogWidth) * 0.5f);
		CenterNode.AddThemeConstantOverride("margin_left", (int)Side);
		CenterNode.AddThemeConstantOverride("margin_right", (int)Side);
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
}