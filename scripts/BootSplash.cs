using Godot;

// 开屏覆盖层：引擎开屏只画纯色底（见 boot_splash 设置），
// 本层在其之上绘制开屏图，并负责 Logo 的淡入、停留与淡出动画。
public partial class BootSplash : CanvasLayer
{
	// ==================== 可调参数 ====================

	// Logo 淡入时长（秒）。
	[Export(PropertyHint.Range, "0,2,0.05")] public float FadeInSeconds { get; set; } = 0.35f;
	// 淡出开始前的停留时长（秒）。
	[Export(PropertyHint.Range, "0,5,0.1")] public float HoldSeconds { get; set; } = 1.2f;
	// 淡出动画时长（秒）：时间差不多时整体逐渐变透明。
	[Export(PropertyHint.Range, "0.1,3,0.1")] public float FadeOutSeconds { get; set; } = 0.8f;

	// ==================== 节点引用（在场景中赋值） ====================

	// 根节点：承载底色与开屏图，淡入淡出通过它的透明度实现。
	[Export] public Control RootNode { get; set; }

	public override void _Ready()
	{
		// 初始完全透明，让首帧与引擎开屏的纯色底完全一致，避免出现跳变。
		RootNode.Modulate = new Color(1f, 1f, 1f, 0f);

		Tween SplashTween = CreateTween();
		SplashTween.TweenProperty(RootNode, "modulate:a", 1f, FadeInSeconds)
			.SetTrans(Tween.TransitionType.Sine)
			.SetEase(Tween.EaseType.Out);
		SplashTween.TweenInterval(HoldSeconds);
		SplashTween.TweenProperty(RootNode, "modulate:a", 0f, FadeOutSeconds)
			.SetTrans(Tween.TransitionType.Sine)
			.SetEase(Tween.EaseType.InOut);
		// 淡出结束后销毁整个覆盖层，释放对输入的拦截。
		SplashTween.TweenCallback(Callable.From(QueueFree));
	}
}
