using Godot;

// 限制内容最大宽度并居中：窄屏保留固定留白，宽屏避免内容被拉得过长。
public partial class MaxWidthContainer : Container
{
	// 内容区域最大宽度，宽屏时超过该值即居中留白。
	[Export] public float MaxContentWidth { get; set; } = 760.0f;
	// 左右两侧最小留白（像素）。
	[Export] public float SideMargin { get; set; } = 16.0f;
	// 上下两侧留白（像素）。
	[Export] public float VerticalMargin { get; set; } = 20.0f;

	public override Vector2 _GetMinimumSize()
	{
		var Min = Vector2.Zero;
		foreach (Node Child in GetChildren())
		{
			if (Child is Control ChildControl && !ChildControl.TopLevel)
				Min = Min.Max(ChildControl.GetCombinedMinimumSize());
		}
		return Min + new Vector2(SideMargin * 2, VerticalMargin * 2);
	}

	public override void _Notification(int What)
	{
		base._Notification(What);
		if (What != NotificationSortChildren)
			return;

		var Available = Mathf.Max(Size.X - SideMargin * 2, 0);
		var Width = Mathf.Min(Available, MaxContentWidth);
		var Height = Mathf.Max(Size.Y - VerticalMargin * 2, 0);
		var Target = new Rect2((Size.X - Width) * 0.5f, VerticalMargin, Width, Height);

		foreach (Node Child in GetChildren())
		{
			if (Child is Control ChildControl && !ChildControl.TopLevel)
				FitChildInRect(ChildControl, Target);
		}
	}
}
