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
        foreach(var f in SheetFormat.Formats)
            Test(SheetFormat.Matches(f.Long*100,f.Short*100).Contains(f) && SheetFormat.Matches(f.Short,f.Long).Contains(f),"GB/T "+f.Label);
        Test(SheetFormat.Identify(105100,59400)?.Label=="A1+1/4","A1 quarter extension");
        Test(SheetFormat.Identify(594,841)?.Match(new[]{"ISO_A1_(594.00_x_841.00_MM)"})=="ISO_A1_(594.00_x_841.00_MM)","size match");
        Test(SheetFormat.Identify(594,1051)?.Match(new[]{"ISO_A1_(594.00_x_841.00_MM)"})=="","no standard downgrade");
        Test(a.NamedPdf("[图号]_[图名]","",5)=="001_结构&_图.pdf","name template");
        Test(new PrintSheet("混合",0,0,84100,29700).NeedsChoice,"ambiguous expanded size");
        Test(PrintSheet.Sort(new[]{new PrintSheet("图",0,0,1,1){Number="S-10"},new PrintSheet("图",0,0,1,1){Number="S-2"}},5)[0].Number=="S-2","natural sheet order");
        a.DrawingScale="1:50";
        Test(a.IndexRow(11).SequenceEqual(new[]{"11","001","结构&<图>","1:50","A3"}),"title scale independent of paper");
        using var stream=new MemoryStream();
        DrawingIndex.WriteExcel(stream,pages);
        stream.Position=0;
        using var zip=new System.IO.Compression.ZipArchive(stream);
        using var sheet=zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml=System.Xml.Linq.XDocument.Load(sheet);
        Test(xml.Root!.Value.Contains("001结构&<图>"),"literal Excel text and leading zeroes");
        var rules=new TitleRules{Mode=3};
        rules.Layers[0]="图号|项目编号";
        var labels=new[]{new TitleLabel(822,30,"001","0","DWG_NO",1),
            new TitleLabel(804,30,"002","项目编号","",0),new TitleLabel(790,30,"003","0","",0)};
        Test(rules.Resolve(0,labels,t=>t.Text=="003")=="001","attribute priority");
        rules.Depth=0;
        Test(rules.Resolve(0,labels,t=>t.Text=="003")=="002","layer fallback");
        rules.Layers[0]="other";
        Test(rules.Resolve(0,labels,t=>t.Text=="003")=="003","window fallback");
        rules.Mode=1;
        Test(rules.Resolve(0,labels,t=>true)=="","no nested text when disabled");
        rules.Mode=2;rules.Layers[0]="项目编号";
        Test(rules.Resolve(0,labels,null)=="002","layer selection");
        var regular=new PrintSheet("A1",0,0,841,594);
        var extended=new PrintSheet("A1加长",0,0,105100,59400);
        var box=TitleRules.Region(regular,780,20,800,40);
        Test(box(extended,new TitleLabel(100000,3000,"图号","0","",0)),"anchor on extended sheet");
        Test(!box(extended,new TitleLabel(85000,3000,"其他","0","",0)),"exclude unrelated text");
        Test(regular.SameFrame(new PrintSheet("A1",10,10,84110,59410)),"matching scaled same-name frame");
        Test(!regular.SameFrame(new PrintSheet("A1",0,0,841,594){Orientation="mirror"}),"exclude mirror");
        Test(!regular.SameFrame(new PrintSheet("A1",0,0,594,841)),"exclude rotated");
        Test(!regular.SameFrame(new PrintSheet("other",0,0,841,594)),"exclude other frame");
        Test(!new PrintSheet("矩形 · 01",0,0,841,594).SameFrame(new PrintSheet("矩形 · 01",0,0,1682,1188)),"same layer rectangle size check");
        return n;
    }
}