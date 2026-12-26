using System.Text;

static int Rank(string query, string name, int id = 137) =>
    new GmCatalogTextSearch(query.Trim().Normalize(NormalizationForm.FormKC)).Rank(id, name);
int passed = 0;
void Check(string label, int expected, int actual)
{
    if(actual != expected) throw new Exception($"{label}: expected {expected}, got {actual}");
    Console.WriteLine("PASS " + label);
    passed++;
}
Check("编号精确优先", 0, Rank("#137", "中文测试"));
Check("编号前缀优先", 1, Rank("13", "中文测试"));
Check("全角编号保持原归一化", 0, Rank("＃１３７", "中文测试"));
Check("原名完全匹配优先", 2, Rank("BlueSky", "bluesky"));
Check("原名前缀优先", 3, Rank("Blue", "BlueSky"));
Check("全部原词包含", 4, Rank("色 天", "蓝色天空"));
Check("中文首拼前缀", 5, Rank("zwcs", "中文测试"));
Check("中文首拼内含", 6, Rank("wcs", "中文测试"));
Check("全角首拼查询", 5, Rank("ＺＷＣＳ", "中文测试"));
Check("英文 camelCase", 5, Rank("bs", "BlueSky"));
Check("英文空白标点", 5, Rank("bs", "Blue-Sky"));
Check("跳过前导标点但不是原名开头", 6, Rank("bs", "-BlueSky"));
Check("数字不能跨接", -1, Rank("zw", "中1文"));
Check("未知扩展字不能跨接", -1, Rank("zw", "中龘文"));
Check("未知字之后仍可搜索", 6, Rank("zw", "龘中文"));
Check("非 BMP 字不拼接", -1, Rank("zw", "中😀文"));
Check("重叠候选仍匹配", 6, Rank("zzw", "中中中文"));
Check("单字母不启用", -1, Rank("z", "中文"));
Check("普通英文包含不降级", 4, Rank("sky", "BlueSky"));
Check("非 ASCII 查询不启用", -1, Rank("z文", "中文"));
Check("连续大写词不猜新词", -1, Rank("bs", "BLUESKY"));
Console.WriteLine($"GM_CATALOG_TEXT_SEARCH_PASS {passed}");
