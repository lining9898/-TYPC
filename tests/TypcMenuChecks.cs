using CadDrawingNumber.UI;
internal static class TypcMenuChecks
{
    internal static int Run()
    {
        int n=0;
        void Test(bool ok,string message){if(!ok)throw new Exception(message);n++;}
        var commands=TypcToolCatalog.All.Select(x=>x.Code).ToArray();
        Test(commands.Distinct(StringComparer.OrdinalIgnoreCase).Count()==commands.Length,"one real command per catalog entry");
        Test(TypcToolCatalog.Areas().SequenceEqual(new[]{"通用工具","图纸校审"}),"no empty future feature in top level");
        Test(TypcToolCatalog.Groups("通用工具").SequenceEqual(new[]{"图纸编号","图块处理","文字处理","线型管理"}),"drafting has stable second-level groups");
        Test(TypcToolCatalog.Groups("构件深化").Length==0,"future modules can register later and are not shown as disabled commands");
        Test(TypcToolCatalog.Search("  ljjsdb ").Single().Label=="梁宽校审","case-insensitive search by command");
        Test(TypcToolCatalog.Search("线型").Length==3,"search finds related tools");
        Test(TypcToolCatalog.Search(" ").Length==0,"empty search does not flood results");
        Test(TypcToolCatalog.All.Any(x=>x.Code=="LJJSFH"&&x.Group=="梁校审"),"manual point review is discoverable");
        Test(TypcToolCatalog.DefaultFavorites.All(code=>commands.Contains(code)),"home defaults contain only implemented tools");
        Test(TypcToolCatalog.DefaultFavorites.Distinct().Count()==6,"six distinct default home tiles");
        Test(TypcToolCatalog.DefaultFavorites.Select(TypcToolCatalog.Glyph).Distinct().Count()==6,"default tiles use meaningful distinct glyphs");
        Test(TypcToolCatalog.Roots.Where(x=>x.Area=="图纸校审").Single().Code=="LJJSDB","only width entry at review root");
        Test(TypcToolCatalog.WidthActions.Select(x=>x.Code).SequenceEqual(new[]{"LJJSDB","LJJSJG","LJJSFH","LJJSSZ","LJJSQF","LJJSQC"}),"six width actions");
        Test(TypcToolCatalog.Roots.Where(x=>x.Area=="通用工具").GroupBy(x=>x.Group).Select(g=>g.Count()).SequenceEqual(new[]{1,3,1,3}),"group actions");
        return n;
    }
}