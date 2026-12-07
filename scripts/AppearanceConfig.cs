using System;
using Godot;

// 保存并应用背景设置：纯色、内置图片或自定义图片。
public partial class AppearanceConfig : Node
{
	// 背景模式：纯色背景。
	public const string ModeColor = "color";
	// 背景模式：用户导入的自定义图片。
	public const string ModeImage = "image";
	// 背景模式：内置图片资源。
	public const string ModeBuiltIn = "builtin";

	// 外观配置的保存路径。
	private const string StorePath = "user://appearance.cfg";
	// 自定义背景图片的缓存路径。
	private const string ImageStorePath = "user://background.png";
	// 导入图片允许的最大宽度，超出时等比缩小。
	private const int MaxImageWidth = 3840;
	// 导入图片允许的最大高度，超出时等比缩小。
	private const int MaxImageHeight = 2160;

	// 外观设置变更时触发，供界面刷新背景。
	public event Action Changed;

	// 当前背景模式，取上面三个 Mode 常量之一。
	public string Mode { get; private set; } = ModeColor;
	// 当前纯色背景颜色，含透明度。
	public Color BackgroundColor { get; private set; } = new(0.0745098f, 0.0823529f, 0.0980392f, 0.45f);
	// 自定义背景图片的原始文件名，仅用于界面显示。
	public string ImageName { get; private set; } = string.Empty;
	// 内置背景的资源路径。
	public string BuiltInPath { get; private set; } = string.Empty;
	// 自定义背景图片缓存是否存在。
	public bool HasImage => FileAccess.FileExists(ImageStorePath);
	// 内置背景路径是否有效且资源存在。
	public bool HasBuiltIn => BuiltInPath.Length > 0 && ResourceLoader.Exists(BuiltInPath);

	public override void _Ready()
	{
		Load();
	}

	public void Load()
	{
		var Config = new ConfigFile();
		if (Config.Load(StorePath) != Error.Ok)
			return;

		Mode = Config.GetValue("appearance", "mode", ModeColor).AsString();
		BackgroundColor = Config.GetValue("appearance", "background_color", BackgroundColor).AsColor();
		ImageName = Config.GetValue("appearance", "image_name", string.Empty).AsString();
		BuiltInPath = Config.GetValue("appearance", "builtin_path", string.Empty).AsString();

		// 图片资源不存在时回退到纯色背景。
		if (Mode == ModeImage && !HasImage)
			Mode = ModeColor;
		if (Mode == ModeBuiltIn && !HasBuiltIn)
			Mode = ModeColor;
	}

	public void Save()
	{
		var Config = new ConfigFile();
		Config.SetValue("appearance", "mode", Mode);
		Config.SetValue("appearance", "background_color", BackgroundColor);
		Config.SetValue("appearance", "image_name", ImageName);
		Config.SetValue("appearance", "builtin_path", BuiltInPath);
		Config.Save(StorePath);
	}

	public void SetMode(string NewMode)
	{
		Mode = NewMode;
		Save();
		Changed?.Invoke();
	}

	public void SetColor(Color NewColor)
	{
		BackgroundColor = NewColor;
		Mode = ModeColor;
		Save();
		Changed?.Invoke();
	}

	public bool SetBuiltInBackground(string ResourcePath)
	{
		if (!ResourceLoader.Exists(ResourcePath))
			return false;

		BuiltInPath = ResourcePath;
		Mode = ModeBuiltIn;
		Save();
		Changed?.Invoke();
		return true;
	}

	public bool ImportImage(string SourcePath)
	{
		var Loaded = Image.LoadFromFile(SourcePath);
		if (Loaded == null)
			return false;

		var Width = Loaded.GetWidth();
		var Height = Loaded.GetHeight();
		var Scale = Math.Min(1.0, Math.Min((double)MaxImageWidth / Width, (double)MaxImageHeight / Height));
		if (Scale < 1.0)
			Loaded.Resize((int)(Width * Scale), (int)(Height * Scale), Image.Interpolation.Bilinear);

		if (Loaded.SavePng(ImageStorePath) != Error.Ok)
			return false;

		ImageName = SourcePath.GetFile();
		Mode = ModeImage;
		Save();
		Changed?.Invoke();
		return true;
	}

	public Texture2D LoadImageTexture()
	{
		if (Mode == ModeBuiltIn && HasBuiltIn)
			return GD.Load<Texture2D>(BuiltInPath);
		if (!HasImage)
			return null;
		var Loaded = Image.LoadFromFile(ImageStorePath);
		return Loaded == null ? null : ImageTexture.CreateFromImage(Loaded);
	}
}
