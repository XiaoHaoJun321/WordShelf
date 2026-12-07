using System;
using System.Runtime.InteropServices;
using Godot;

// 为 Windows 窗口启用亚克力模糊、深色标题栏与圆角；非 Windows 平台自动跳过。
public partial class WindowEffects : Node
{
	// 窗口强调（模糊）效果的状态取值。
	private enum AccentState
	{
		// 禁用强调效果。
		Disabled = 0,
		// 渐变效果。
		Gradient = 1,
		// 背景模糊。
		BlurBehind = 3,
		// 亚克力模糊。
		AcrylicBlurBehind = 4,
	}

	// 传递给系统的强调策略结构。
	[StructLayout(LayoutKind.Sequential)]
	private struct AccentPolicy
	{
		// 强调效果状态。
		public AccentState AccentState;
		// 效果标志位。
		public int AccentFlags;
		// 渐变底色，格式为 AABBGGRR。
		public uint GradientColor;
		// 动画标识。
		public int AnimationId;
	}

	// 窗口合成属性数据，用于向系统描述要设置的属性。
	[StructLayout(LayoutKind.Sequential)]
	private struct WindowCompositionAttributeData
	{
		// 要设置的窗口属性类型。
		public int Attribute;
		// 属性数据的内存指针。
		public IntPtr Data;
		// 属性数据的字节大小。
		public int SizeOfData;
	}

	// Win32 接口：设置窗口合成属性（用于启用亚克力模糊）。
	[DllImport("user32.dll")]
	private static extern int SetWindowCompositionAttribute(IntPtr Hwnd, ref WindowCompositionAttributeData Data);

	// Win32 接口：设置窗口的 DWM 属性（深色标题栏、圆角）。
	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr Hwnd, int Attribute, ref int Value, int Size);

	// 强调策略属性的编号。
	private const int WcaAccentPolicy = 19;
	// 深色标题栏属性的编号。
	private const int DwmUseImmersiveDarkMode = 20;
	// 窗口圆角偏好属性的编号。
	private const int DwmWindowCornerPreference = 33;

	public override void _Ready()
	{
		if (!OperatingSystem.IsWindows())
			return;

		var RootWindow = GetWindow();
		RootWindow.Transparent = true;
		GetTree().Root.TransparentBg = true;

		var Handle = (IntPtr)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, RootWindow.GetWindowId());
		if (Handle == IntPtr.Zero)
			return;

		ApplyAcrylic(Handle);
		ApplyWindowLook(Handle);
	}

	private static void ApplyAcrylic(IntPtr Handle)
	{
		var Policy = new AccentPolicy
		{
			AccentState = AccentState.AcrylicBlurBehind,
			AccentFlags = 2,
			// AABBGGRR，半透明深蓝灰底色
			GradientColor = 0x80211B18,
		};
		var PolicySize = Marshal.SizeOf<AccentPolicy>();
		var PolicyPointer = Marshal.AllocHGlobal(PolicySize);
		try
		{
			Marshal.StructureToPtr(Policy, PolicyPointer, false);
			var Data = new WindowCompositionAttributeData
			{
				Attribute = WcaAccentPolicy,
				Data = PolicyPointer,
				SizeOfData = PolicySize,
			};
			SetWindowCompositionAttribute(Handle, ref Data);
		}
		finally
		{
			Marshal.FreeHGlobal(PolicyPointer);
		}
	}

	private static void ApplyWindowLook(IntPtr Handle)
	{
		// 1 表示启用深色标题栏。
		var DarkMode = 1;
		DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref DarkMode, sizeof(int));

		// 2 表示启用圆角。
		var Rounded = 2;
		DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref Rounded, sizeof(int));
	}
}
