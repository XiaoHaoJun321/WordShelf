using System;
using System.Collections.Generic;
using Godot;

// 应用内玻璃风格对话框：圆角面板 + 遮罩，替代系统窗口式弹窗。
// 支持确认、文本输入、列表查看与操作菜单，由任意脚本通过自动加载调用。
public partial class GlassDialog : CanvasLayer
{
	// ==================== 节点引用（在场景中赋值） ====================

	// 全屏遮罩层。
	[Export] public Control OverlayNode { get; set; }
	// 点击关闭对话框的黑色遮罩。
	[Export] public ColorRect ScrimNode { get; set; }
	// 居中容器：负责限制面板最大宽度。
	[Export] public MarginContainer CenterNode { get; set; }
	// 弹窗面板：播放打开与关闭动画。
	[Export] public Control DialogPanelNode { get; set; }
	// 标题标签。
	[Export] public Label TitleLabelNode { get; set; }
	// 说明文字标签。
	[Export] public Label MessageLabelNode { get; set; }
	// 文本输入框（重命名时使用）。
	[Export] public LineEdit InputNode { get; set; }
	// 列表（查看单词目录时使用）。
	[Export] public ItemList ListItemsNode { get; set; }
	// 操作按钮容器（长按菜单时使用）。
	[Export] public VBoxContainer OptionsNode { get; set; }
	// 取消按钮。
	[Export] public Button CancelButtonNode { get; set; }
	// 主按钮：确认 / 保存 / 关闭。
	[Export] public Button PrimaryButtonNode { get; set; }

	// 面板最大宽度。
	private const float MaxDialogWidth = 460f;

	// 主按钮点击后执行的动作。
	private Action PrimaryAction;
	// 输入框确认后执行的动作。
	private Action<string> InputAction;
	// 是否正在播放关闭动画：期间忽略重复点击，避免动作执行两次。
	private bool IsClosing;

	public override void _Ready()
	{
		ScrimNode.GuiInput += OnScrimInput;
		CancelButtonNode.Pressed += Close;
		PrimaryButtonNode.Pressed += OnPrimaryPressed;
		InputNode.TextSubmitted += _ => OnPrimaryPressed();
		OverlayNode.Resized += UpdateLayout;
		UpdateLayout();
		Visible = false;
	}

	// ==================== 对外接口 ====================

	// 确认对话框：显示说明文字，点主按钮执行动作。
	public void ShowConfirm(string Title, string Message, string ConfirmText, Action OnConfirm)
	{
		ResetContent();
		TitleLabelNode.Text = Title;
		SetMessage(Message);
		CancelButtonNode.Visible = true;
		PrimaryButtonNode.Visible = true;
		PrimaryButtonNode.Text = ConfirmText;
		PrimaryAction = OnConfirm;
		Open();
	}

	// 输入对话框：带文本框，确认时回传输入内容。
	public void ShowInput(string Title, string Message, string InitialText, string ConfirmText, Action<string> OnConfirm)
	{
		ResetContent();
		TitleLabelNode.Text = Title;
		SetMessage(Message);
		InputNode.Text = InitialText ?? string.Empty;
		InputNode.Visible = true;
		CancelButtonNode.Visible = true;
		PrimaryButtonNode.Visible = true;
		PrimaryButtonNode.Text = ConfirmText;
		InputAction = OnConfirm;
		Open();
		InputNode.GrabFocus();
		InputNode.SelectAll();
	}

	// 列表对话框：展示一组只读条目。
	public void ShowList(string Title, string Message, IReadOnlyList<string> Items, string CloseText = "关闭")
	{
		ResetContent();
		TitleLabelNode.Text = Title;
		SetMessage(Message);
		ListItemsNode.Clear();
		foreach (var Item in Items)
			ListItemsNode.AddItem(Item ?? string.Empty);
		ListItemsNode.Visible = true;
		CancelButtonNode.Visible = false;
		PrimaryButtonNode.Visible = true;
		PrimaryButtonNode.Text = CloseText;
		Open();
	}

	// 操作菜单：把一组选项显示成整行按钮。
	public void ShowActions(string Title, params (string Label, Action Action)[] Actions)
	{
		ResetContent();
		TitleLabelNode.Text = Title;
		MessageLabelNode.Visible = false;
		OptionsNode.Visible = true;
		CancelButtonNode.Visible = true;
		PrimaryButtonNode.Visible = false;

		foreach (var Item in Actions)
		{
			var ButtonNode = new Button
			{
				Text = Item.Label,
				CustomMinimumSize = new Vector2(0, 44),
				SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			};
			var Callback = Item.Action;
			ButtonNode.Pressed += () =>
			{
				if (IsClosing)
					return;

				Close();
				Callback?.Invoke();
			};
			OptionsNode.AddChild(ButtonNode);
		}
		Open();
	}

	// ==================== 内部逻辑 ====================

	private void Open()
	{
		IsClosing = false;
		Visible = true;
		UpdateLayout();
		UiMotion.PlayPanelOpen(this, ScrimNode, DialogPanelNode);
	}

	private void Close()
	{
		if (IsClosing)
			return;

		IsClosing = true;
		UiMotion.PlayPanelClose(this, ScrimNode, DialogPanelNode, FinishClose);
	}

	// 关闭动画结束后真正隐藏对话框并清空内容。
	private void FinishClose()
	{
		IsClosing = false;
		Visible = false;
		ResetContent();
	}

	private void OnPrimaryPressed()
	{
		if (IsClosing)
			return;

		var InputCallback = InputAction;
		var ConfirmCallback = PrimaryAction;
		var Text = InputNode.Text;
		Close();

		if (InputCallback != null)
			InputCallback(Text);
		else
			ConfirmCallback?.Invoke();
	}

	private void SetMessage(string Message)
	{
		var Text = (Message ?? string.Empty).Trim();
		MessageLabelNode.Text = Text;
		MessageLabelNode.Visible = Text.Length > 0;
	}

	// 每次打开前清空上一次的内容与回调。
	private void ResetContent()
	{
		PrimaryAction = null;
		InputAction = null;
		InputNode.Visible = false;
		ListItemsNode.Visible = false;
		ListItemsNode.Clear();
		OptionsNode.Visible = false;
		foreach (Node Child in OptionsNode.GetChildren())
		{
			OptionsNode.RemoveChild(Child);
			Child.QueueFree();
		}
		MessageLabelNode.Visible = false;
		CancelButtonNode.Visible = true;
		PrimaryButtonNode.Visible = true;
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