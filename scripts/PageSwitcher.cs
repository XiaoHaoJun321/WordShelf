using System;
using Godot;

// 管理四个页面的左右滑动切换：页面平均分布在一条横向页面带上，整体平移。
public partial class PageSwitcher : Control
{
	// 承载所有页面的横向容器（页面带）。
	[Export] public Control StripNode { get; set; }
	// 页面切换动画时长（秒）。
	[Export] public float AnimationDuration { get; set; } = 0.28f;

	// 当前显示的页面索引。
	public int CurrentPage { get; private set; }
	// 是否正在播放页面切换动画。
	public bool IsAnimating { get; private set; }

	// 按顺序排列的所有页面。
	private Control[] Pages = Array.Empty<Control>();
	// 当前正在运行的切换补间动画。
	private Tween ActiveTween;

	public override void _Ready()
	{
		var PageList = new System.Collections.Generic.List<Control>();
		if (StripNode != null)
		{
			foreach (Node Child in StripNode.GetChildren())
			{
				if (Child is Control Page)
					PageList.Add(Page);
			}
		}
		Pages = PageList.ToArray();

		for (var Index = 0; Index < Pages.Length; Index++)
		{
			var Page = Pages[Index];
			Page.AnchorLeft = Index / (float)Pages.Length;
			Page.AnchorRight = (Index + 1) / (float)Pages.Length;
			Page.AnchorTop = 0f;
			Page.AnchorBottom = 1f;
			Page.OffsetLeft = 0f;
			Page.OffsetTop = 0f;
			Page.OffsetRight = 0f;
			Page.OffsetBottom = 0f;
			// 内容最小宽度超出时向右扩展，保证左侧标题与圆角不被截断。
			Page.GrowHorizontal = Control.GrowDirection.End;
			// 裁剪到页面自身区域，避免切换动画时相邻页内容渗入。
			Page.ClipContents = true;
			Page.Visible = true;
		}

		LayoutPages();
	}

	public override void _Notification(int What)
	{
		base._Notification(What);
		if (What == NotificationResized && Pages.Length > 0 && !IsAnimating)
			LayoutPages();
	}

	private void LayoutPages()
	{
		if (StripNode == null)
			return;

		StripNode.Size = new Vector2(Size.X * Pages.Length, Size.Y);
		StripNode.Position = new Vector2(-CurrentPage * Size.X, 0);

		// 非动画状态下只显示当前页，避免相邻页面（如设置面板）的阴影渗进当前页面。
		for (var Index = 0; Index < Pages.Length; Index++)
			Pages[Index].Visible = Index == CurrentPage;
	}

	public void ShowPage(int Index, bool Animate = true)
	{
		if (Pages.Length == 0)
			return;

		Index = Mathf.Clamp(Index, 0, Pages.Length - 1);
		if (Index == CurrentPage && !IsAnimating)
			return;

		StopTween();
		LayoutPages();
		if (Index == CurrentPage)
			return;

		var FromIndex = CurrentPage;
		CurrentPage = Index;
		if (!Animate || !IsInsideTree())
		{
			LayoutPages();
			return;
		}

		IsAnimating = true;
		for (var PageIndex = 0; PageIndex < Pages.Length; PageIndex++)
			Pages[PageIndex].Visible = PageIndex == FromIndex || PageIndex == CurrentPage;

		ActiveTween = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
		ActiveTween.TweenProperty(StripNode, "position:x", -Index * Size.X, AnimationDuration);
		ActiveTween.Finished += FinishAnimation;
	}

	private void FinishAnimation()
	{
		IsAnimating = false;
		ActiveTween = null;
		LayoutPages();
	}

	private void StopTween()
	{
		if (ActiveTween != null && ActiveTween.IsValid())
			ActiveTween.Kill();
		ActiveTween = null;
		IsAnimating = false;
	}

	public override void _ExitTree()
	{
		StopTween();
	}
}
