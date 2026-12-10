using System;
using Godot;

// 通用界面动效：弹窗面板的打开/关闭、控件淡入、答错抖动与选项高亮。
// 风格参考 iOS：遮罩快速淡入，面板带轻微回弹的缩放，关闭时整体快速淡出。
public static class UiMotion
{
	// ==================== 弹窗面板 ====================

	// 面板打开时的起始缩放。
	private const float PanelStartScale = 0.92f;
	// 面板关闭时的结束缩放。
	private const float PanelEndScale = 0.96f;
	// 面板打开动画时长（秒）。
	private const float PanelOpenSeconds = 0.32f;
	// 面板关闭动画时长（秒）。
	private const float PanelCloseSeconds = 0.18f;
	// 遮罩淡入时长（秒）。
	private const float ScrimSeconds = 0.22f;

	// 记录在面板上的元数据键：正在运行的补间、版本号、是否已挂钩尺寸变化。
	private const string MetaPanelTween = "motion_panel_tween";
	private const string MetaPanelVersion = "motion_panel_version";
	private const string MetaPivotHooked = "motion_pivot_hooked";

	// 播放弹窗打开动画：遮罩淡入，面板从略小回弹到原始大小。
	public static void PlayPanelOpen(Node Owner, CanvasItem Scrim, Control Panel)
	{
		KillPanelTween(Panel);
		BumpPanelVersion(Panel);
		EnsurePivot(Panel);

		Panel.Scale = new Vector2(PanelStartScale, PanelStartScale);
		Panel.Modulate = new Color(1f, 1f, 1f, 0f);
		Scrim.Modulate = new Color(1f, 1f, 1f, 0f);

		var Tween = Owner.CreateTween().SetParallel(true);
		Tween.TweenProperty(Scrim, "modulate:a", 1f, ScrimSeconds)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
		Tween.TweenProperty(Panel, "modulate:a", 1f, PanelOpenSeconds * 0.6f)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
		Tween.TweenProperty(Panel, "scale", Vector2.One, PanelOpenSeconds)
			.SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
		Panel.SetMeta(MetaPanelTween, Tween);
	}

	// 播放弹窗关闭动画：整体快速淡出并略微缩小，结束后再执行收尾动作。
	// 动画期间如果面板被重新打开，收尾动作会被取消，避免误关新弹窗。
	public static void PlayPanelClose(Node Owner, CanvasItem Scrim, Control Panel, Action OnClosed)
	{
		KillPanelTween(Panel);
		var Version = BumpPanelVersion(Panel);

		var Tween = Owner.CreateTween().SetParallel(true);
		Tween.TweenProperty(Scrim, "modulate:a", 0f, PanelCloseSeconds)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
		Tween.TweenProperty(Panel, "modulate:a", 0f, PanelCloseSeconds)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
		Tween.TweenProperty(Panel, "scale", new Vector2(PanelEndScale, PanelEndScale), PanelCloseSeconds)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
		Tween.Chain().TweenCallback(Callable.From(() =>
		{
			if (GetPanelVersion(Panel) != Version)
				return;

			Panel.Scale = Vector2.One;
			Panel.Modulate = Colors.White;
			Scrim.Modulate = Colors.White;
			OnClosed?.Invoke();
		}));
		Panel.SetMeta(MetaPanelTween, Tween);
	}

	// 立即停止面板动画并恢复原始外观，用于需要直接切换的场景。
	public static void ResetPanel(CanvasItem Scrim, Control Panel)
	{
		KillPanelTween(Panel);
		BumpPanelVersion(Panel);
		Panel.Scale = Vector2.One;
		Panel.Rotation = 0f;
		Panel.Modulate = Colors.White;
		Scrim.Modulate = Colors.White;
	}

	private static void KillPanelTween(Control Panel)
	{
		if (!Panel.HasMeta(MetaPanelTween))
			return;

		var Old = Panel.GetMeta(MetaPanelTween).AsGodotObject() as Tween;
		if (Old != null && Old.IsValid())
			Old.Kill();
		Panel.RemoveMeta(MetaPanelTween);
	}

	private static int BumpPanelVersion(Control Panel)
	{
		var Version = GetPanelVersion(Panel) + 1;
		Panel.SetMeta(MetaPanelVersion, Version);
		return Version;
	}

	private static int GetPanelVersion(Control Panel)
	{
		return Panel.HasMeta(MetaPanelVersion) ? (int)Panel.GetMeta(MetaPanelVersion) : 0;
	}

	// ==================== 淡入与抖动 ====================

	// 记录在控件上的元数据键：正在运行的淡入补间。
	private const string MetaFadeTween = "motion_fade_tween";

	// 让控件淡入，可选延迟与起始缩放；同一控件重复调用时覆盖上一次的淡入。
	public static void FadeIn(Control Target, float Duration = 0.22f, float Delay = 0f, float StartScale = 1f)
	{
		if (Target == null || !Target.IsInsideTree())
			return;

		KillFade(Target);
		Target.Modulate = new Color(1f, 1f, 1f, 0f);

		if (StartScale == 1f)
		{
			Target.Scale = Vector2.One;
		}
		else
		{
			EnsurePivot(Target);
			Target.Scale = new Vector2(StartScale, StartScale);
		}

		var Tween = Target.CreateTween();
		if (Delay > 0f)
			Tween.TweenInterval(Delay);
		Tween.SetParallel(true);
		Tween.TweenProperty(Target, "modulate:a", 1f, Duration)
			.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
		if (StartScale != 1f)
			Tween.TweenProperty(Target, "scale", Vector2.One, Duration)
				.SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
		Target.SetMeta(MetaFadeTween, Tween);
	}

	private static void KillFade(Control Target)
	{
		if (!Target.HasMeta(MetaFadeTween))
			return;

		var Old = Target.GetMeta(MetaFadeTween).AsGodotObject() as Tween;
		if (Old != null && Old.IsValid())
			Old.Kill();
		Target.RemoveMeta(MetaFadeTween);
	}

	// 答错时的轻微左右抖动：绕中心点小幅旋转，不会与容器布局冲突。
	public static void Shake(Control Target)
	{
		if (Target == null || !Target.IsInsideTree())
			return;

		EnsurePivot(Target);
		var Tween = Target.CreateTween();
		Tween.TweenProperty(Target, "rotation", 0.03f, 0.05f);
		Tween.TweenProperty(Target, "rotation", -0.026f, 0.06f);
		Tween.TweenProperty(Target, "rotation", 0.016f, 0.06f);
		Tween.TweenProperty(Target, "rotation", 0f, 0.06f);
	}

	// ==================== 选项高亮 ====================

	// 正确选项的绿色与错误选项的红色。
	private static readonly Color ColorCorrect = Color.FromHtml("#7fd28a");
	private static readonly Color ColorWrong = Color.FromHtml("#f28b82");

	// 需要覆盖的按钮样式状态。
	private static readonly string[] AnswerStyleStates = { "normal", "hover", "pressed", "disabled", "focus" };
	// 需要覆盖的按钮文字颜色。
	private static readonly string[] AnswerFontColors =
	{
		"font_color", "font_hover_color", "font_pressed_color", "font_disabled_color", "font_focus_color",
	};

	// 作答后给选项按钮整体上色：正确为绿色、错误为红色。
	public static void MarkAnswer(Button Target, bool Correct)
	{
		if (Target == null)
			return;

		var Tint = Correct ? ColorCorrect : ColorWrong;
		foreach (var State in AnswerStyleStates)
			Target.AddThemeStyleboxOverride(State, CreateAnswerStyle(Tint));
		foreach (var ColorName in AnswerFontColors)
			Target.AddThemeColorOverride(ColorName, Tint);
	}

	// 清除选项按钮的作答高亮，恢复主题默认样式。
	public static void ResetAnswer(Button Target)
	{
		if (Target == null)
			return;

		foreach (var State in AnswerStyleStates)
			Target.RemoveThemeStyleboxOverride(State);
		foreach (var ColorName in AnswerFontColors)
			Target.RemoveThemeColorOverride(ColorName);
	}

	// 作答高亮样式：与主题按钮相同的圆角与内边距，底色与描边换成提示色。
	private static StyleBoxFlat CreateAnswerStyle(Color Tint)
	{
		return new StyleBoxFlat
		{
			BgColor = new Color(Tint.R, Tint.G, Tint.B, 0.16f),
			BorderColor = new Color(Tint.R, Tint.G, Tint.B, 0.6f),
			BorderWidthLeft = 1,
			BorderWidthTop = 1,
			BorderWidthRight = 1,
			BorderWidthBottom = 1,
			CornerRadiusTopLeft = 10,
			CornerRadiusTopRight = 10,
			CornerRadiusBottomLeft = 10,
			CornerRadiusBottomRight = 10,
			ContentMarginLeft = 14f,
			ContentMarginTop = 7f,
			ContentMarginRight = 14f,
			ContentMarginBottom = 7f,
		};
	}

	// ==================== 缩放中心 ====================

	// 保证控件以自身中心为缩放/旋转中心：首次调用时挂钩尺寸变化，之后随尺寸自动更新。
	private static void EnsurePivot(Control Target)
	{
		if (!Target.HasMeta(MetaPivotHooked))
		{
			Target.SetMeta(MetaPivotHooked, true);
			Target.Resized += () => Target.PivotOffset = Target.Size * 0.5f;
		}
		Target.PivotOffset = Target.Size * 0.5f;
	}
}
