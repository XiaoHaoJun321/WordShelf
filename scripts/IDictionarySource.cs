using System.Collections.Generic;

// 只读词典来源接口：内置离线词库与后续扩展的词库都实现这一层，
// 查询流程只依赖 DictionaryEntry，不关心底层格式。
public interface IDictionarySource
{
	// 来源唯一标识。
	string Id { get; }
	// 显示名称。
	string DisplayName { get; }
	// 是否支持前缀联想。
	bool SupportsPrefixSearch { get; }
	// 是否支持按考试标签筛选。
	bool SupportsTags { get; }

	// 精确查词，未找到返回 null。
	DictionaryEntry Lookup(string Headword);
	// 前缀联想，返回候选词头。
	List<string> Suggest(string Prefix, int Limit);
	// 按标签取词，标签使用 ECDICT 代码（cet4、cet6、ky 等）。
	List<DictionaryEntry> QueryByTag(string Tag, int Limit);
	// 遍历全部词条，供导入使用。
	IEnumerable<DictionaryEntry> Enumerate();
}
