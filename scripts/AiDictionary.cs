using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Godot;

public partial class AiDictionary : Node
{
	// ==================== 事件 ====================

	// 查询成功：返回 AI 生成的词条列表。
	public event Action<List<DictionaryEntry>> LookupSucceeded;
	// 查询失败：返回错误提示文本。
	public event Action<string> LookupFailed;
	// 词典转换成功：返回从原始内容中解析出的词条列表。
	public event Action<List<DictionaryEntry>> ConversionSucceeded;
	// 词典转换失败：返回错误提示文本。
	public event Action<string> ConversionFailed;
	// 补全成功：返回被补全的词头与 AI 返回的词条。
	public event Action<string, List<DictionaryEntry>> CompletionSucceeded;
	// 补全失败：返回被补全的词头与错误提示。
	public event Action<string, string> CompletionFailed;

	// ==================== 提示词 ====================

	// 查询词条时的系统提示词，约束 AI 只输出合法 JSON。
	private const string SystemPrompt = "你是一位专业的英汉双语词典编辑。你只输出一个合法的 JSON 对象，不要输出 Markdown 代码块、注释或任何解释性文字。除英文词条、英文近义词、英文搭配与英文例句外，其余解释性内容一律使用简体中文。";

	// 词典转换时的系统提示词，要求按目标结构输出 JSON。
	private const string ConversionSystemPrompt = "你是一个词典数据转换助手。请把用户提供的任意格式的词典内容转换为指定 JSON 结构。只输出合法的 JSON 对象，不要输出 Markdown 代码块、注释或解释性文字。解释性内容使用简体中文。";

	// 词条 JSON 结构示例，随提示词一起发给 AI。
	private const string EntrySchema = """
		{
		  "entries": [
		    {
		      "headword": "英文单词或短语",
		      "phonetic": "/IPA 音标/",
		      "senses": [
		        {"pos": "n.", "translation": "中文释义", "definition": "简明英文释义"}
		      ],
		      "synonyms": ["英文近义词"],
		      "phrases": [
		        {"phrase": "英文词组搭配", "meaning": "中文含义"}
		      ],
		      "examples": [
		        {"en": "英文例句", "zh": "中文翻译"}
		      ],
		      "derivatives": [
		        {"word": "派生词", "meaning": "中文含义"}
		      ]
		    }
		  ]
		}
		""";

	// ==================== 节点引用 ====================

	// 发起网络请求的 HTTP 节点，超时时间在 _Ready 中设置。
	private HttpRequest HttpRequestNode;
	// 全局 AI 接口配置节点，提供地址、密钥与模型名。
	private ApiConfig ApiConfigNode;

	// 请求类型：查询词条、转换词典或补全词条。
	private enum RequestKind
	{
		// 查询词条。
		Lookup,
		// 转换词典。
		Convert,
		// 补全词条缺失的信息。
		Complete,
	}

	// 当前挂起的请求类型，请求完成后据此决定触发哪组事件。
	private RequestKind PendingRequest = RequestKind.Lookup;
	// 当前补全请求对应的词头。
	private string PendingHeadword = string.Empty;
	// 是否已有请求在处理，用于阻止并发重复请求。
	private bool IsRequesting;

	public override void _Ready()
	{
		ApiConfigNode = GetNode<ApiConfig>("/root/ApiConfig");
		HttpRequestNode = new HttpRequest { Timeout = 60.0 };
		AddChild(HttpRequestNode);
		HttpRequestNode.RequestCompleted += OnRequestCompleted;
	}

	public void Lookup(string Query, string Direction)
	{
		SendRequest(BuildUserPrompt(Query, Direction), RequestKind.Lookup);
	}

	public void ConvertDictionary(string RawContent)
	{
		var Prompt =
			"请把下面的原始词典内容转换为目标 JSON 格式。\n" +
			"要求：\n" +
			"1. 保留原内容中的英文词条与中文释义，不要凭空编造；\n" +
			"2. 每个词条必须有 headword 和至少一条 senses[].translation；\n" +
			"3. 原内容缺少音标、近义词、搭配、例句、派生词时，对应字段使用空数组；\n" +
			"4. 只输出 JSON，不要添加解释或 Markdown 代码块。\n" +
			"目标格式：\n" + EntrySchema + "\n原始内容：\n" + RawContent;
		SendRequest(Prompt, RequestKind.Convert);
	}

	// 请求 AI 补全词条缺失的信息，并校对离线词库可能出错的音标与释义。
	public void CompleteEntry(string Headword, string Translation)
	{
		var Clean = (Headword ?? string.Empty).Trim();
		if (Clean.Length == 0)
			return;

		var Meaning = string.IsNullOrWhiteSpace(Translation) ? "（无）" : Translation.Trim();
		var Prompt =
			"请为下面的英文单词补充词典数据。\n" +
			$"单词：{Clean}\n" +
			$"已知中文释义：{Meaning}\n" +
			"要求：\n" +
			"1. headword 保持原单词，phonetic 提供准确的 IPA 音标，若已知音标有误请直接纠正；\n" +
			"2. senses 至少 1 条，translation 填写准确的中文释义，若已知释义有误请纠正，" +
			"definition 填写简明英文释义；\n" +
			"3. synonyms 至少 1 个英文近义词；phrases 至少 1 条常用搭配（含中文 meaning）；\n" +
			"4. examples 至少 1 条例句（含中文 zh）；derivatives 要完整列出该词的常见派生词，" +
			"覆盖名词、动词、形容词、副词等不同词性形式，不要遗漏，确实没有时可为空数组；\n" +
			"5. 只输出 JSON，不要添加解释或 Markdown 代码块。\n" +
			"目标格式：\n" + EntrySchema;
		SendRequest(Prompt, RequestKind.Complete, Clean);
	}

	private void SendRequest(string UserPrompt, RequestKind Kind, string Headword = "")
	{
		if (IsRequesting)
		{
			FailCurrent(Kind, "正在处理上一个请求，请稍候。", Headword);
			return;
		}
		if (!ApiConfigNode.IsConfigured())
		{
			FailCurrent(Kind, "请先在「AI 设置」中填写接口地址和模型名称。", Headword);
			return;
		}

		IsRequesting = true;
		PendingRequest = Kind;
		PendingHeadword = Headword;

		var Headers = new List<string> { "Content-Type: application/json" };
		if (!string.IsNullOrEmpty(ApiConfigNode.ApiKey))
			Headers.Add("Authorization: Bearer " + ApiConfigNode.ApiKey);

		var SystemContent = Kind == RequestKind.Convert ? ConversionSystemPrompt : SystemPrompt;
		var Payload = new
		{
			model = ApiConfigNode.Model,
			temperature = 0.2,
			messages = new object[]
			{
				new { role = "system", content = SystemContent },
				new { role = "user", content = UserPrompt },
			},
		};
		var RequestBody = JsonSerializer.Serialize(Payload);

		var ErrorCode = HttpRequestNode.Request(
			BuildUrl(ApiConfigNode.BaseUrl),
			Headers.ToArray(),
			HttpClient.Method.Post,
			RequestBody);
		if (ErrorCode != Error.Ok)
		{
			IsRequesting = false;
			FailCurrent(Kind, $"无法发起网络请求（错误码 {(int)ErrorCode}）。");
		}
	}

	private void FailCurrent(RequestKind Kind, string Message, string Headword = "")
	{
		// 请求过程中的失败没有额外传词头时，使用当前挂起的补全词头。
		if (Kind == RequestKind.Complete && Headword.Length == 0)
			Headword = PendingHeadword;

		switch (Kind)
		{
			case RequestKind.Convert:
				ConversionFailed?.Invoke(Message);
				break;
			case RequestKind.Complete:
				CompletionFailed?.Invoke(Headword, Message);
				break;
			default:
				LookupFailed?.Invoke(Message);
				break;
		}
	}

	public static string BuildUrl(string BaseUrl)
	{
		var Url = BaseUrl.Trim().TrimEnd('/');
		if (Url.EndsWith("/chat/completions", StringComparison.Ordinal))
			return Url;
		return Url + "/chat/completions";
	}

	public static string BuildUserPrompt(string Query, string Direction)
	{
		var Task = Direction == "zh_en"
			? "请把中文「" + Query + "」翻译成 1~3 个最常用、最自然的英文单词或短语，并为每个英文词条生成完整词典数据。\n"
			: "请为英文单词或短语「" + Query + "」生成完整词典数据。如果输入是中文，请先给出对应英文词条。\n";

		var Requirement = """
			请遵守以下要求：
			1. headword：英文单词或短语；
			2. phonetic：IPA 音标，放在斜杠内；
			3. senses：至少 1 条，包含词性 pos、中文释义 translation、简明英文释义 definition；
			4. synonyms：至少 1 个英文近义词，有多个时尽量列全；
			5. phrases：至少 1 条常用词组搭配，包含英文 phrase 和中文 meaning；
			6. examples：至少 1 条例句，包含英文 en 和中文 zh；
			7. derivatives：完整列出该词的常见派生词，覆盖名词、动词、形容词、副词等不同词性形式，不要遗漏；确实没有派生词时可为空数组。
			如果无法识别输入内容，请返回 {"entries": [], "error": "具体原因"}。
			严格按以下 JSON 结构输出，不要添加其他字段或说明文字：
			""";
		return Task + Requirement + EntrySchema;
	}

	private void OnRequestCompleted(long Result, long ResponseCode, string[] Headers, byte[] Body)
	{
		IsRequesting = false;
		var Kind = PendingRequest;

		if (Result != (long)HttpRequest.Result.Success)
		{
			FailCurrent(Kind, $"网络请求失败（结果码 {Result}），请检查网络或接口地址。");
			return;
		}

		var ResponseText = Encoding.UTF8.GetString(Body);
		if (ResponseCode < 200 || ResponseCode >= 300)
		{
			FailCurrent(Kind, $"接口请求失败（HTTP {ResponseCode}）：{ExtractApiError(ResponseText)}");
			return;
		}

		var Content = ExtractContent(ResponseText);
		if (string.IsNullOrWhiteSpace(Content))
		{
			FailCurrent(Kind, "AI 返回内容为空，请稍后重试。");
			return;
		}

		DictionaryResponse Parsed;
		try
		{
			Parsed = JsonSerializer.Deserialize<DictionaryResponse>(ParseJsonText(Content), JsonDefaults.Options);
		}
		catch (JsonException)
		{
			FailCurrent(Kind, "AI 返回内容不是有效 JSON，请重试。");
			return;
		}

		var Entries = NormalizeEntries(Parsed?.Entries);
		if (Entries.Count == 0)
		{
			var ErrorText = (Parsed?.Error ?? string.Empty).Trim();
			if (ErrorText.Length == 0)
			{
				ErrorText = Kind == RequestKind.Convert
					? "AI 未能从文件中转换出有效词条，请检查内容或换一个文件。"
					: "没有查询到相关词条，换个写法试试。";
			}
			FailCurrent(Kind, ErrorText);
			return;
		}

		if (Kind == RequestKind.Convert)
			ConversionSucceeded?.Invoke(Entries);
		else if (Kind == RequestKind.Complete)
			CompletionSucceeded?.Invoke(PendingHeadword, Entries);
		else
			LookupSucceeded?.Invoke(Entries);
	}

	// ==================== 响应解析 ====================

	private static string ExtractContent(string ResponseText)
	{
		try
		{
			using var Document = JsonDocument.Parse(ResponseText);
			var Root = Document.RootElement;
			if (!Root.TryGetProperty("choices", out var Choices)
				|| Choices.ValueKind != JsonValueKind.Array
				|| Choices.GetArrayLength() == 0)
				return string.Empty;

			var Choice = Choices[0];
			if (!Choice.TryGetProperty("message", out var Message))
				return string.Empty;
			if (!Message.TryGetProperty("content", out var ContentElement))
				return string.Empty;
			return ContentElement.ValueKind == JsonValueKind.String
				? ContentElement.GetString() ?? string.Empty
				: string.Empty;
		}
		catch (JsonException)
		{
			return string.Empty;
		}
	}

	private static string ExtractApiError(string ResponseText)
	{
		try
		{
			using var Document = JsonDocument.Parse(ResponseText);
			if (Document.RootElement.TryGetProperty("error", out var ErrorElement))
			{
				if (ErrorElement.ValueKind == JsonValueKind.Object
					&& ErrorElement.TryGetProperty("message", out var MessageElement)
					&& MessageElement.ValueKind == JsonValueKind.String)
					return MessageElement.GetString() ?? "未知错误";
				return ErrorElement.ToString();
			}
		}
		catch (JsonException)
		{
			// 非 JSON 内容走下面的截断逻辑。
		}

		var Trimmed = ResponseText.Trim();
		return Trimmed.Length > 200 ? Trimmed.Substring(0, 200) : Trimmed;
	}

	private static string ParseJsonText(string Text)
	{
		var Clean = Text.Trim();

		var FenceStart = Clean.IndexOf("```", StringComparison.Ordinal);
		if (FenceStart >= 0)
		{
			var FenceEnd = Clean.IndexOf("```", FenceStart + 3, StringComparison.Ordinal);
			if (FenceEnd > FenceStart)
			{
				Clean = Clean.Substring(FenceStart + 3, FenceEnd - FenceStart - 3).Trim();
				if (Clean.StartsWith("json", StringComparison.OrdinalIgnoreCase))
					Clean = Clean.Substring(4).Trim();
			}
		}

		var Start = Clean.IndexOf('{');
		var End = Clean.LastIndexOf('}');
		if (Start < 0 || End <= Start)
			return Clean;
		return Clean.Substring(Start, End - Start + 1);
	}

	private static List<DictionaryEntry> NormalizeEntries(List<DictionaryEntry> RawEntries)
	{
		var Result = new List<DictionaryEntry>();
		if (RawEntries == null)
			return Result;

		foreach (var Raw in RawEntries)
		{
			if (Raw == null)
				continue;
			var Headword = (Raw.Headword ?? string.Empty).Trim();
			if (Headword.Length == 0)
				continue;

			Result.Add(new DictionaryEntry
			{
				Headword = Headword,
				Phonetic = (Raw.Phonetic ?? string.Empty).Trim(),
				Senses = NormalizeSenses(Raw.Senses),
				Synonyms = NormalizeStrings(Raw.Synonyms),
				Phrases = NormalizePhrases(Raw.Phrases),
				Examples = NormalizeExamples(Raw.Examples),
				Derivatives = NormalizeDerivatives(Raw.Derivatives),
			});
		}
		return Result;
	}

	private static List<string> NormalizeStrings(List<string> Raw)
	{
		var Result = new List<string>();
		if (Raw == null)
			return Result;
		foreach (var Item in Raw)
		{
			var Text = (Item ?? string.Empty).Trim();
			if (Text.Length > 0)
				Result.Add(Text);
		}
		return Result;
	}

	private static List<DictionarySense> NormalizeSenses(List<DictionarySense> Raw)
	{
		var Result = new List<DictionarySense>();
		if (Raw == null)
			return Result;
		foreach (var Item in Raw)
		{
			if (Item == null)
				continue;
			Result.Add(new DictionarySense
			{
				Pos = (Item.Pos ?? string.Empty).Trim(),
				Translation = (Item.Translation ?? string.Empty).Trim(),
				Definition = (Item.Definition ?? string.Empty).Trim(),
			});
		}
		return Result;
	}

	private static List<DictionaryPhrase> NormalizePhrases(List<DictionaryPhrase> Raw)
	{
		var Result = new List<DictionaryPhrase>();
		if (Raw == null)
			return Result;
		foreach (var Item in Raw)
		{
			if (Item == null)
				continue;
			Result.Add(new DictionaryPhrase
			{
				Phrase = (Item.Phrase ?? string.Empty).Trim(),
				Meaning = (Item.Meaning ?? string.Empty).Trim(),
			});
		}
		return Result;
	}

	private static List<DictionaryExample> NormalizeExamples(List<DictionaryExample> Raw)
	{
		var Result = new List<DictionaryExample>();
		if (Raw == null)
			return Result;
		foreach (var Item in Raw)
		{
			if (Item == null)
				continue;
			Result.Add(new DictionaryExample
			{
				En = (Item.En ?? string.Empty).Trim(),
				Zh = (Item.Zh ?? string.Empty).Trim(),
			});
		}
		return Result;
	}

	private static List<DictionaryDerivative> NormalizeDerivatives(List<DictionaryDerivative> Raw)
	{
		var Result = new List<DictionaryDerivative>();
		if (Raw == null)
			return Result;
		foreach (var Item in Raw)
		{
			if (Item == null)
				continue;
			Result.Add(new DictionaryDerivative
			{
				Word = (Item.Word ?? string.Empty).Trim(),
				Meaning = (Item.Meaning ?? string.Empty).Trim(),
			});
		}
		return Result;
	}
}
