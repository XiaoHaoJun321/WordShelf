using System;
using System.Collections.Generic;
using Godot;

// 内置背景的横向翻页选择器：每页若干张缩略图，支持箭头、滑动翻页。
public partial class BackgroundCarousel : Control
{
	// 可视裁剪区域节点，决定每页尺寸与可见范围。
	[Export] public Control ClipNode { get; set; }
	// 承载所有页面缩略图的横向容器。
	[Export] public HBoxContainer TrackNode { get; set; }
	// 上一页按钮。
	[Export] public Button PrevButtonNode { get; set; }
	// 下一页按钮。
	[Export] public Button NextButtonNode { get; set; }
	// 页码标签，显示当前页与总页数。
	[Export] public Label PageLabelNode { get; set; }
	// 每页显示的缩略图数量。
	[Export] public int ItemsPerPage { get; set; } = 3;
	// 翻页动画时长（秒）。
	[Export] public float AnimationDuration { get; set; } = 0.24f;

	// 选中某个背景时触发，参数为背景资源路径。
	public event Action<string> BackgroundSelected;

	// 缩略图按钮与对应背景路径的列表。
	private readonly List<(Button Button, string Path)> ItemEntries = new();
	// 背景项总数。
	private int ItemCount;
	// 当前所在页码，从 0 开始。
	private int CurrentPage;
	// 正在播放的翻页补间，用于打断上一次动画。
	private Tween ActiveTween;
	// 是否正在拖拽翻页。
	private bool Dragging;
	// 拖拽累计的水平距离，用于判断翻页方向。
	private float DragDistance;

	// 总页数，至少为 1。
	private int PageCount => Mathf.Max(1, Mathf.CeilToInt(ItemCount / (float)ItemsPerPage));

	public override void _Ready()
	{
		PrevButtonNode.Pressed += () => GoTo(CurrentPage - 1);
		NextButtonNode.Pressed += () => GoTo(CurrentPage + 1);
		Resized += ApplyLayout;
		ClipNode.Resized += ApplyLayout;
		ApplyLayout();
	}

	public override void _Input(InputEvent Event)
	{
		if (ClipNode == null)
			return;

		if (Event is InputEventScreenTouch Touch)
		{
			if (Touch.Pressed)
				BeginDrag(Touch.Position);
			else
				FinishDrag();
			return;
		}

		if (Event is InputEventScreenDrag ScreenDrag)
		{
			TrackDrag(ScreenDrag.Relative);
			return;
		}

		if (Event is InputEventMouseButton MouseEvent && MouseEvent.ButtonIndex == Godot.MouseButton.Left)
		{
			if (MouseEvent.Pressed)
				BeginDrag(MouseEvent.Position);
			else
				FinishDrag();
			return;
		}

		if (Event is InputEventMouseMotion MotionEvent && (MotionEvent.ButtonMask & MouseButtonMask.Left) != 0)
			TrackDrag(MotionEvent.Relative);
	}

	public bool ContainsGlobalPoint(Vector2 Point)
	{
		return ClipNode != null && ClipNode.GetGlobalRect().HasPoint(Point);
	}

	public void SetItems(IEnumerable<(string Path, string Name)> Source)
	{
		foreach (Node Child in TrackNode.GetChildren())
		{
			TrackNode.RemoveChild(Child);
			Child.QueueFree();
		}
		ItemEntries.Clear();
		ItemCount = 0;
		CurrentPage = 0;

		var Group = new ButtonGroup();
		var Items = new List<(string Path, string Name)>(Source);
		ItemCount = Items.Count;

		for (var PageIndex = 0; PageIndex < PageCount; PageIndex++)
		{
			var PageBox = new HBoxContainer
			{
				SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
			};
			PageBox.AddThemeConstantOverride("separation", 10);

			for (var Slot = 0; Slot < ItemsPerPage; Slot++)
			{
				var ItemIndex = PageIndex * ItemsPerPage + Slot;
				if (ItemIndex >= Items.Count)
					break;

				var (Path, Name) = Items[ItemIndex];
				var Thumbnail = GD.Load<Texture2D>(Path);
				if (Thumbnail == null)
					continue;

				var Item = new Button
				{
					ToggleMode = true,
					ButtonGroup = Group,
					ExpandIcon = true,
					Icon = Thumbnail,
					IconAlignment = HorizontalAlignment.Center,
					VerticalIconAlignment = VerticalAlignment.Center,
					CustomMinimumSize = new Vector2(0, 170),
					SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
					SizeFlagsVertical = Control.SizeFlags.ExpandFill,
					ClipText = true,
					TooltipText = Name,
					FocusMode = Control.FocusModeEnum.None,
				};
				Item.AddThemeStyleboxOverride("pressed", CreateSelectedStyle());
				Item.Pressed += () => BackgroundSelected?.Invoke(Path);

				PageBox.AddChild(Item);
				ItemEntries.Add((Item, Path));
			}

			TrackNode.AddChild(PageBox);
		}

		ApplyLayout();
		SyncSelection(null);
		SyncButtons();
	}

	public void SyncSelection(string Path)
	{
		foreach (var Entry in ItemEntries)
		{
			var IsSelected = !string.IsNullOrEmpty(Path) && Entry.Path == Path;
			Entry.Button.ButtonPressed = IsSelected;
			Entry.Button.Modulate = IsSelected ? Colors.White : new Color(1f, 1f, 1f, 0.78f);
		}
	}

	private static StyleBoxFlat CreateSelectedStyle()
	{
		var Style = new StyleBoxFlat
		{
			BgColor = new Color(0.478431f, 0.635294f, 0.968627f, 0.16f),
			BorderColor = new Color(0.478431f, 0.635294f, 0.968627f, 1f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 10,
			CornerRadiusTopRight = 10,
			CornerRadiusBottomRight = 10,
			CornerRadiusBottomLeft = 10,
		};
		return Style;
	}

	private void ApplyLayout()
	{
		if (ClipNode == null || TrackNode == null)
			return;

		StopTween();
		var Width = Mathf.Max(ClipNode.Size.X, 1f);
		var Height = Mathf.Max(ClipNode.Size.Y, 1f);

		foreach (Node Child in TrackNode.GetChildren())
		{
			if (Child is Control PageBox)
				PageBox.CustomMinimumSize = new Vector2(Width, Height);
		}

		TrackNode.Size = new Vector2(Width * PageCount, Height);
		TrackNode.Position = new Vector2(-CurrentPage * Width, 0);
		SyncButtons();
	}

	private void GoTo(int Index)
	{
		Index = Mathf.Clamp(Index, 0, PageCount - 1);
		if (Index == CurrentPage)
		{
			SyncButtons();
			return;
		}

		CurrentPage = Index;
		SyncButtons();

		var Width = Mathf.Max(ClipNode.Size.X, 1f);
		var Target = -Index * Width;
		StopTween();
		if (Mathf.IsEqualApprox(TrackNode.Position.X, Target))
			return;

		ActiveTween = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		ActiveTween.TweenProperty(TrackNode, "position:x", Target, AnimationDuration);
	}

	private void SyncButtons()
	{
		PrevButtonNode.Disabled = CurrentPage <= 0;
		NextButtonNode.Disabled = CurrentPage >= PageCount - 1;
		PageLabelNode.Text = $"第 {CurrentPage + 1} / {PageCount} 页";
	}

	private void BeginDrag(Vector2 Position)
	{
		if (!ContainsGlobalPoint(Position))
		{
			Dragging = false;
			return;
		}
		Dragging = true;
		DragDistance = 0f;
	}

	private void TrackDrag(Vector2 Relative)
	{
		if (Dragging)
			DragDistance += Relative.X;
	}

	private void FinishDrag()
	{
		if (!Dragging)
			return;
		Dragging = false;
		if (Mathf.Abs(DragDistance) < 40f)
			return;
		GoTo(DragDistance < 0f ? CurrentPage + 1 : CurrentPage - 1);
	}

	private void StopTween()
	{
		if (ActiveTween != null && ActiveTween.IsValid())
			ActiveTween.Kill();
		ActiveTween = null;
	}

	public override void _ExitTree()
	{
		StopTween();
	}
}
