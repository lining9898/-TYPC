using System;
using System.Linq;

namespace CadDrawingNumber.UI;

internal sealed class TypcTool
{
    internal readonly string Area, Group, Label, Code, Hint;
    internal TypcTool(string area,string group,string label,string code,string hint)
    { Area=area; Group=group; Label=label; Code=code; Hint=hint; }
    internal bool Matches(string query) => (Area+" "+Group+" "+Label+" "+Code+" "+Hint)
        .IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0;
}

internal static class TypcToolCatalog
{
    // Add feature metadata here. UI renders the resulting hierarchy, not hard-coded button grids.
    internal static readonly TypcTool[] All = {
        new("通用工具","图纸编号","批量图号","THBH","框选范围，顺序编排图号"),
        new("通用工具","批量打印","批量打印","PLDY","模型空间图框、矩形批量出图，单张或合并 PDF、打印机"),
        new("通用工具","批量打印","生成图纸目录","TZML","模型空间生成 CAD 表格和 Excel 图纸目录"),
        new("通用工具","图块处理","分堆成块","BBLK","按聚簇距离自动分组"),
        new("通用工具","图块处理","图元加块","ADDBLK","把图元加入已有图块"),
        new("通用工具","图块处理","图元减块","SUBBLK","选择父块，再点选要原位移出的图元，支持嵌套和 Shift 框选取消"),
        new("通用工具","图块处理","图块减块","SUBBLOCK","选父块后点选内部图元，将第一级子块整体原位移出"),
        new("通用工具","图块处理","块内删图元","DELBLK","点选图元或点空白处框选，W 强制框选，支持嵌套、Shift 取消和 S 同名同步"),
        new("通用工具","图块处理","块内删图层","BLDL","选父块，可扩选当前空间同名父块，S 切换范围。点选取层，高亮各级子块，回车确认，U 撤回"),
        new("通用工具","图块处理","同名选择","SELBLK","选中相同名称的图块"),
        new("通用工具","图层处理","切到0层","TQ0","切回默认图层，不改变已有图元"),
        new("通用工具","图层处理","新建图层","XJTC","设置图层特性，选择颜色、线型、线宽及打印状态"),
        new("通用工具","文字处理","批量前后缀","WZQF","为文字或图块属性增添前后缀"),
        new("通用工具","线型管理","文字线型","WZXX","创建带文字的自定义线型"),
        new("通用工具","线型管理","图案线型","TAXX","创建点线及常用图案线型"),
        new("通用工具","线型管理","线型管理","LINETYPE","打开 CAD 线型管理器"),
        new("图纸校审","梁校审","梁宽校审","LJJSDB","选层、抽测和标记梁宽差异"),
        new("图纸校审","叠合板","叠合板轮廓检查","DHBLK","检查叠合板、后浇带伸入梁墙支座的深度"),
        new("图纸校审","批注","云线批注","TYPZ","矩形、菱形、椭圆或多边形云线，S 设置打印、颜色、作者与时间"),
        new("图纸校审","批注","批注设置","TYPZS","设置批注外形、半径、抖动、线宽、图层、打印和作者"),
        new("图纸校审","叠合板","清除标记","DHBLKCLEAR","框选或清除当前空间的叠合板问题粗轮廓"),
        new("图纸校审","梁校审","结果定位","LJJSJG","查看、定位和导出校审结果"),
        new("图纸校审","梁校审","单点复核","LJJSFH","手动选两侧梁边，复核一个测点"),
        new("图纸校审","梁校审","梁宽校审设置","LJJSSZ","单位、找边范围及偏差容差"),
        new("图纸校审","梁校审","框选清除标记","LJJSQF","只清除框内校审标记"),
        new("图纸校审","梁校审","清除当前空间标记","LJJSQC","仅清除当前空间校审标记"),
        new("计算工具","常用计算","计算器","TYJSQ","四则运算、括号、百分数、平方、开方、复制结果和计算历史"),
        new("构件深化","预制楼梯","预制楼梯（测试中）","YZLT","预制楼梯深化、楼梯参数、预留预埋、配筋和出图"),
        new("AI 助手","本机","AI 对话","TYAI","网页对话、智能助手、自由聊天和图纸查询，支持 DeepSeek、通义千问、豆包、Kimi、智谱 GLM、腾讯混元、OpenAI、Claude、Gemini 或 Grok"),
        new("AI 助手","本机","连接 MCP","TYMCP","允许本机外部助手 访问当前图纸，再次点击断开"),
        new("AI 助手","本机","校审记录","TYAIREV","查看当前空间最近的梁宽及叠合板测量依据"),
        new("AI 助手","本机","模型设置","TYAICFG","配置 AI 平台、模型、接口网址和加密密钥"),
    };
    internal static readonly TypcTool[] WidthActions = All
        .Where(t=>t.Area=="图纸校审" && t.Group=="梁校审").ToArray();
    internal static readonly TypcTool[] SlabActions = All.Where(t=>t.Group=="叠合板").ToArray();
    internal static readonly TypcTool[] Roots = All
        .Where(t=>t.Code=="LJJSDB" || (!WidthActions.Contains(t)&&t.Code!="DHBLKCLEAR")).ToArray();

    internal static string ActionLabel(TypcTool tool) => tool.Code switch
    {
        "LJJSDB" => "开始校审",
        "DHBLK" => "开始检查",
        "LJJSSZ" => "校审设置",
        "LJJSQC" => "清当前空间标记",
        _ => tool.Label
    };

    internal static readonly string[] DefaultFavorites={"LJJSDB","LJJSJG","THBH","BBLK","WZQF","WZXX"};
    internal static int FavoriteOrder(string code)
    {
        int index=Array.IndexOf(DefaultFavorites,code);
        return index<0?DefaultFavorites.Length:index;
    }

    internal static string Glyph(string code) => code switch
    {
        "LJJSDB" or "LJJSFH" => "ruler", "LJJSJG" => "target", "THBH" or "PLDY" or "TZML" => "pages",
        "TQ0" or "XJTC" => "layers", "YZLT" => "block",
        "TYJSQ" => "calculator", "TYPZS" => "settings", "TYPZ" => "cloud", "TYMCP" or "TYAI" => "assistant", "TYAIREV" => "review", "TYAICFG" => "settings",
        "DHBLK" or "DHBLKCLEAR" => "slab", "SUBBLK" or "SUBBLOCK" or "DELBLK" or "BLDL" or "BBLK" or "ADDBLK" or "SELBLK" => "block", "WZQF" => "text",
        "WZXX" or "TAXX" or "LINETYPE" => "line", _ => "command"
    };

    internal static string[] Areas() => All.Select(x=>x.Area).Where(a=>a!="AI 助手").Distinct().ToArray();
    internal static string[] SidebarAreas() =>
        Areas().Concat(new[]{"AI 助手"}).ToArray();
    internal static string[] Groups(string area) =>
        All.Where(x=>x.Area==area).Select(x=>x.Group).Distinct().ToArray();
    internal static TypcTool[] Search(string? query) {
        string q=(query??"").Trim();
        return q.Length==0?new TypcTool[0]:All.Where(x=>x.Matches(q)).ToArray();
    }
}
