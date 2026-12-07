using Godot;

public partial class ApiConfig : Node
{
	// ==================== 配置文件 ====================

	// 配置文件路径：保存接口地址、密钥和模型名。
	private const string ConfigPath = "user://settings.cfg";

	// ==================== 当前设置 ====================

	// 接口基础地址，默认 OpenAI 官方地址。
	public string BaseUrl { get; private set; } = "https://api.openai.com/v1";
	// 接口密钥，部分本地接口留空即可。
	public string ApiKey { get; private set; } = string.Empty;
	// 调用的模型名称，默认 gpt-4o-mini。
	public string Model { get; private set; } = "gpt-4o-mini";

	public override void _Ready()
	{
		LoadSettings();
	}

	public void LoadSettings()
	{
		var Config = new ConfigFile();
		if (Config.Load(ConfigPath) != Error.Ok)
			return;

		BaseUrl = Config.GetValue("api", "base_url", BaseUrl).AsString();
		ApiKey = Config.GetValue("api", "api_key", ApiKey).AsString();
		Model = Config.GetValue("api", "model", Model).AsString();
	}

	public void SaveSettings()
	{
		var Config = new ConfigFile();
		Config.SetValue("api", "base_url", BaseUrl);
		Config.SetValue("api", "api_key", ApiKey);
		Config.SetValue("api", "model", Model);
		Config.Save(ConfigPath);
	}

	public void UpdateSettings(string NewBaseUrl, string NewApiKey, string NewModel)
	{
		BaseUrl = NewBaseUrl.Trim();
		ApiKey = NewApiKey.Trim();
		Model = NewModel.Trim();
		SaveSettings();
	}

	public bool IsConfigured()
	{
		return !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(Model);
	}
}
