using CadDrawingNumber;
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
        Test(TypcToolCatalog.Groups("通用工具").SequenceEqual(new[]{"图纸编号","批量打印","图块处理","文字处理","线型管理"}),"drafting has stable second-level groups");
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
        Test(TypcToolCatalog.Roots.Where(x=>x.Area=="通用工具").GroupBy(x=>x.Group).Select(g=>g.Count()).SequenceEqual(new[]{1,2,3,1,3}),"group actions");
        var a=new PrintSheet("A",0,500,420,797){Number="001",Title="结构&<图>"};
        var b=new PrintSheet("B",500,501,920,798);
        var c=new PrintSheet("C",0,0,420,297);
        var pages=new[]{b,c,a};
        Test(a.Paper=="A3"&&new PrintSheet("x",0,0,59400,84100).Paper=="A1","landscape and scaled portrait");
        Test(new PrintSheet("x",0,0,800,400).Paper=="","nonstandard needs review");
        Test(PrintSheet.Sort(pages,0).SequenceEqual(new[]{a,b,c}),"tolerant row sorting");
        Test(PrintSheet.Sort(pages,1).SequenceEqual(new[]{b,a,c}),"reverse row sorting");
        Test(PrintSheet.Sort(pages,2).SequenceEqual(new[]{a,c,b}),"column sorting");
        Test(PrintSheet.Sort(pages,3).SequenceEqual(new[]{c,a,b}),"reverse column sorting");
        Test(!PrintSheet.ValidPrefix("../x")&&a.OutputName("图",1)=="图-001-001-结构&_图_.pdf","file naming");
        var inner=new PrintSheet("图框",20,520,400,780);
        var misc=new PrintSheet("家具",720,610,820,711);
        PrintSheet.Suggest(new List<PrintSheet>{inner,misc,a,b,c});
        Test(a.Selected&&b.Selected&&c.Selected&&!inner.Selected&&!misc.Selected,"outer frame suggestions");
        using var stream=new MemoryStream();
        DrawingIndex.WriteExcel(stream,pages);
        stream.Position=0;
        using var zip=new System.IO.Compression.ZipArchive(stream);
        using var sheet=zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml=System.Xml.Linq.XDocument.Load(sheet);
        Test(xml.Root!.Value.Contains("001结构&<图>"),"literal Excel text and leading zeroes");
        return n;
    }
}