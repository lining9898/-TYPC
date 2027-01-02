using CadDrawingNumber;
using CadDrawingNumber.UI;
internal static class TypcMenuChecks
{
    internal static int Run()
    {
        int n=0;
        CalculatorChecks.Run(Test);
        void Test(bool ok,string message){if(!ok)throw new Exception(message);n++;}
        {
            foreach(int total in new[]{1,21,200}){
                int prior=0;
                for(int i=0;i<=total;i++){
                    int pc=PlotCompletion.Percent(1,total,i,0,false);
                    Test(pc>=prior&&pc<=90,"render progress "+total);
                    prior=pc;
                }
                for(int i=0;i<=total;i++){
                    int pc=PlotCompletion.Percent(1,total,total,i,false);
                    Test(pc>=prior&&pc<100,"merge progress "+total);
                    prior=pc;
                }
                Test(prior==99&&PlotCompletion.Percent(1,total,total,total,true)==100,"PDF complete only after save");
            }
            Test(PlotCompletion.Percent(0,21,7,0,false)==33&&PlotCompletion.Percent(2,21,21,0,false)==99,"separate PDF and printer");
        }
        Test(TypcToolCatalog.Search("图元减块").Single().Code=="SUBBLK","extract tool");
        Test(TypcToolCatalog.Search("DELBLK").Single().Label=="块内删图元","delete members");
        Test(TypcToolCatalog.Search("BLDL").Single().Label=="块内删图层","delete layer label");
        Test(TypcToolCatalog.Search("图块减块").Single().Code=="SUBBLOCK","child block command");
        Test(BeamNestedLayer.FirstChild(new[]{1,2,3},out int child)&&child==2,"move B with C");
        Test(BeamNestedLayer.FirstChild(new[]{1,4},out child)&&child==4,"direct child");
        Test(!BeamNestedLayer.FirstChild(new[]{1},out child),"ignore direct line");
        var zero=TypcToolCatalog.Roots.Single(t=>t.Group=="图层处理" && t.Code=="TQ0");
        Test(zero.Label=="切到0层" && zero.Area=="通用工具" && TypcToolCatalog.Search("默认图层").Contains(zero),"default layer action");
        var commands=TypcToolCatalog.All.Select(x=>x.Code).ToArray();
        Test(commands.Distinct(StringComparer.OrdinalIgnoreCase).Count()==commands.Length,"one real command per catalog entry");
        Test(TypcToolCatalog.Areas().SequenceEqual(new[]{"通用工具","图纸校审","计算工具","构件深化"}),"no empty future feature in top level");
        Test(TypcToolCatalog.Groups("通用工具").SequenceEqual(new[]{"图纸编号","批量打印","图块处理","图层处理","文字处理","线型管理"}),"drafting has stable second-level groups");
        Test(TypcToolCatalog.SidebarAreas().SequenceEqual(new[]{"通用工具","图纸校审","计算工具","构件深化","AI 助手"}),"sidebar sections");
        Test(TypcToolCatalog.Search("计算工具").Single().Code=="TYJSQ"&&TypcToolCatalog.Search("构件深化").Single().Code=="YZLT","stair tool is discoverable");
        Test(TypcToolCatalog.Groups("构件深化").Single()=="预制楼梯" && TypcToolCatalog.Search("YZLT").Single().Label=="预制楼梯（测试中）","stair tool remains in testing");
        Test(TypcToolCatalog.Search("  ljjsdb ").Single().Label=="梁宽校审","case-insensitive search by command");
        Test(TypcToolCatalog.Search("线型").Count(t=>t.Group=="线型管理")==3 && TypcToolCatalog.Search("图层特性").Single().Code=="XJTC","search finds related tools");
        Test(TypcToolCatalog.Search(" ").Length==0,"empty search does not flood results");
        Test(TypcToolCatalog.All.Any(x=>x.Code=="LJJSFH"&&x.Group=="梁校审"),"manual point review is discoverable");
        Test(TypcToolCatalog.DefaultFavorites.All(code=>commands.Contains(code)),"home defaults contain only implemented tools");
        Test(TypcToolCatalog.DefaultFavorites.Distinct().Count()==6,"six distinct default home tiles");
        Test(TypcToolCatalog.DefaultFavorites.Select(TypcToolCatalog.Glyph).Distinct().Count()==6,"default tiles use meaningful distinct glyphs");
        Test(TypcToolCatalog.Roots.Where(x=>x.Area=="图纸校审").Select(x=>x.Code).SequenceEqual(new[]{"LJJSDB","DHBLK","TYPZ","TYPZS"}),"review roots");
        Test(TypcToolCatalog.Search("云线批注").Single().Code=="TYPZ","cloud note tool");
        Test(TypcToolCatalog.SlabActions.Select(x=>x.Code).SequenceEqual(new[]{"DHBLK","DHBLKCLEAR"}),"slab actions");
        Test(TypcToolCatalog.WidthActions.Select(x=>x.Code).SequenceEqual(new[]{"LJJSDB","LJJSJG","LJJSFH","LJJSSZ","LJJSQF","LJJSQC"}),"six width actions");
        Test(TypcToolCatalog.Roots.Where(x=>x.Area=="通用工具").GroupBy(x=>x.Group).Select(g=>g.Count()).SequenceEqual(new[]{1,2,7,2,1,3}),"group actions");
        Test(TypcToolCatalog.Roots.Where(t=>t.Area=="通用工具" && t.Group=="图层处理").Select(t=>t.Code).SequenceEqual(new[]{"TQ0","XJTC"}),"layer command order");
        Test(TypcToolCatalog.Search("新建图层").Single().Code=="XJTC" && TypcToolCatalog.Search("xjtc").Single().Label=="新建图层","new layer search");
        Test(TypcToolCatalog.Roots.Where(x=>x.Group=="图块处理").Select(x=>x.Code).SequenceEqual(new[]{"BBLK","ADDBLK","SUBBLK","SUBBLOCK","DELBLK","BLDL","SELBLK"}),"block command order");
        ColumnOutline Column(string layer,double x,double y,double w)=>new ColumnOutline(layer,new[]{
            new BeamEdge(x,y,x+w,y),new BeamEdge(x+w,y,x+w,y+w),new BeamEdge(x+w,y+w,x,y+w),new BeamEdge(x,y+w,x,y)});
        var col=Column("柱",1000,2000,500);
        var rotated=new ColumnOutline("旋转柱",new[]{new BeamEdge(-2,0,0,2),new BeamEdge(0,2,2,0),new BeamEdge(2,0,0,-2),new BeamEdge(0,-2,-2,0)});
        Test(SlabDepth.Measure(new BeamEdge(-2,-0.5,0,1.5),0,rotated.Edges,1500) is {} rotatedHit&&Math.Abs(rotatedHit.Depth-0.5/Math.Sqrt(2))<1e-6,"rotated column depth");
        Test(SlabDepth.Measure(new BeamEdge(900,2015,1600,2015),-1,col.Edges,1500)!.Depth==15,"single column depth");
        var corner=Column("柱",0,0,600);
        foreach(int offset in new[]{110,160,210})
        {
            var endEdge=new BeamEdge(-1000,offset,10,offset);
            Test(SlabDepth.Measure(endEdge,-1,corner.Edges,1500)!.Depth==offset,"reproduce side measurement "+offset);
            var endHit=corner.Measure(endEdge,-1,1500)!;
            Test(endHit.Segment.X==0&&endHit.Segment.Y==offset&&endHit.Segment.Length==10,"highlight only the end inside column");
            Test(endHit.AtEnd&&endHit.Depth==10&&endHit.X==5&&!endHit.Exceeds(11),"short end "+offset);
            Test(corner.Measure(new BeamEdge(10,offset,-1000,offset),1,1500)!.Depth==10,"reversed end");
            Test(corner.Measure(new BeamEdge(offset,10,offset,-1000),-1,1500)!.Depth==10,"vertical end");
            Test(corner.Measure(endEdge,-1,1500,true,false)!.Depth==offset,"clipped end");
        }
        Test(corner.Measure(new BeamEdge(-1000,210,15,210),-1,1500) is {Depth:15,AtEnd:true} real&&real.Exceeds(11),"true end violation");
        Test(corner.Measure(new BeamEdge(-1000,210,1000,210),-1,1500) is {Depth:210,AtEnd:false},"through column");
        Test(corner.Measure(new BeamEdge(-1000,12,310,12),-1,1500) is {Depth:12,AtEnd:false},"long side");
        Test(SlabDepth.Measure(new BeamEdge(-1000,210,10,210),-1,new[]{new BeamEdge(-1000,190,0,190),new BeamEdge(-1000,390,0,390)},1500)!.Depth==20,"independent beam violation");
        var crossingEdge=new BeamEdge(-100,200,800,200);
        BeamEdge Upright(double x)=>new BeamEdge(x,0,x,600);
        Test(SlabCrossings.Continues(new BeamEdge(0,0,100,0),new BeamEdge(100,0,300,0)),"straight split");
        Test(!SlabCrossings.Continues(new BeamEdge(0,0,100,0),new BeamEdge(100,0,0,0)),"keep reversal");
        Test(!SlabCrossings.Continues(new BeamEdge(0,0,100,0),new BeamEdge(100,0,100,200)),"keep corner");
        var through=SlabCrossings.Column(crossingEdge,corner).Single();
        Test(through.Segment.X==0&&through.Segment.Y==200&&through.Segment.Length==600,"column crossing highlight");
        var multiple=SlabCrossings.Beams(crossingEdge,new[]{Upright(0),Upright(200),Upright(400),Upright(600)},1500).ToArray();
        Test(multiple[0].Segment.X==0&&multiple[1].Segment.X==400&&multiple[1].Segment.Length==200,"separate crossing highlights");
        Test(through.Crossing&&through.Depth==600&&through.X==300&&through.Y==200,"column crossing midpoint");
        Test(!SlabCrossings.Column(new BeamEdge(-50,210,10,210),corner).Any(),"short corner is not through");
        Test(!SlabCrossings.Column(new BeamEdge(-50,0,650,0),corner).Any(),"along boundary");
        Test(!SlabCrossings.Column(new BeamEdge(-50,50,50,-50),corner).Any(),"tangent vertex");
        Test(!SlabCrossings.Column(new BeamEdge(-50,70,70,-50),corner).Any(),"adjacent corner faces");
        Test(SlabCrossings.Column(new BeamEdge(-50,-50,650,650),corner).Count()==1,"diagonal vertex crossing");
        Test(SlabCrossings.Column(new BeamEdge(300,700,300,-100),corner).Single().Y==300,"vertical crossing");
        SlabDepth[] Cross(params BeamEdge[] faces)=>SlabCrossings.Beams(crossingEdge,faces,1500).ToArray();
        Test(Cross(Upright(0),Upright(200)).Single() is {Crossing:true,Depth:200,X:100},"two beam faces");
        Test(Cross(Upright(0),Upright(200),Upright(200),Upright(400),Upright(600)).Length==2,"two beams with duplicate face");
        Test(Cross(Upright(0),Upright(5)).Single().Depth==5,"crossing independent of limit");
        Test(Cross(Upright(0),new BeamEdge(200,210,200,600)).Length==0,"do not extend short face");
        Test(Cross(Upright(0),Upright(800)).Length==0,"stops at far edge");
        Test(Cross(Upright(0),Upright(805)).Length==0,"only enters");
        Test(!SlabCrossings.Beams(crossingEdge,new[]{Upright(0),Upright(200)},150).Any(),"maximum support width");
        Test(Math.Abs(SlabCrossings.Beams(new BeamEdge(-100,0,400,500),new[]{Upright(0),Upright(200)},250).Single().Depth-200*Math.Sqrt(2))<1e-6,"oblique beam");
        var previewIndex=new LayerPreviewIndex<int>();
        var blockPath=new List<int>{8,12};
        for(int i=0;i<10000;i++)previewIndex.Add(1,blockPath,i,new[]{Upright(i)});
        blockPath.Clear();
        Test(previewIndex.Counts[1]==10000&&previewIndex.Objects(1).Count()==10000,"all in-window objects highlighted");
        Test(previewIndex.Objects(1).First().Path.SequenceEqual(new[]{8,12,0})&&!previewIndex.Objects(2).Any(),"nested path copy");
        for(int i=0;i<242;i++)previewIndex.Add(2,new List<int>{9,11,i},7,new[]{Upright(100+i)});
        previewIndex.Add(2,blockPath,7,Array.Empty<BeamEdge>());
        Test(previewIndex.Counts[2]==242&&previewIndex.Objects(2).Last().Edges[0].X==341,"242 separate inserts with shared leaf");
        Test(previewIndex.Objects(2).Select(e=>e.Path[2]).Distinct().Count()==242,"all instance paths retained");
        var cols=new[]{new BeamEdge(0,0,500,0),new BeamEdge(500,0,500,500),new BeamEdge(500,500,0,500),new BeamEdge(0,500,0,0)};
        string KeyOf(BeamEdge[] sides)=>new ColumnOutline("COLU",sides).GeometryKey();
        Test(KeyOf(cols)==KeyOf(cols.Reverse().Select(e=>new BeamEdge(e.X+e.Length*e.U,e.Y+e.Length*e.V,e.X,e.Y)).ToArray()),"same mirrored column");
        Test(KeyOf(cols)!=KeyOf(new[]{cols[0],cols[1],new BeamEdge(500,500,0,0)}),"different outline, same bounds");
        var db11=new BeamEdge(0,200,4800,200);
        var nearby=new[]{Upright(-150),Upright(500),Upright(800),Upright(4790),Upright(5090)};
        var local=SlabCrossings.Beams(db11,nearby,1500).Single();
        Test(local.X==650&&local.Depth==300,"DB-11 ignores extensions and far end");
        Test(SlabCrossings.Beams(new BeamEdge(4800,200,0,200),nearby,1500).Single().X==650,"DB-11 reverse direction");
        Test(Cross(Upright(-101),Upright(0),Upright(200)).Single().Depth==200,"outside face must not steal a crossing");
        Test(Cross(new BeamEdge(0,0,0,200),new BeamEdge(0,600,0,200),Upright(200)).Length==1,"split wall at contour");
        Test(Cross(Upright(600),Upright(750),Upright(801)).Single().Depth==150,"outside face after slab end");
        Test(Cross(new BeamEdge(0,0,0,200),new BeamEdge(0,200,0,0),Upright(200)).Length==0,"touching twice on same side");
        SlabDepth[] Inspect(params BeamEdge[] faces)=>SlabCrossings.Beams(crossingEdge,faces,1500,true).ToArray();
        var tilted=new BeamEdge(200,0,201,600);
        Test(Inspect(Upright(0),tilted).Single().ReviewReason=="","small skew confirmed");
        Test(Inspect(Upright(0),new BeamEdge(200,0,240,600)).Single().ReviewReason!="","skewed two intersections pending");
        Test(Inspect(new BeamEdge(0,0,0,200),new BeamEdge(200,0,200,200)).Single().ReviewReason!="","support ends pending");
        Test(Inspect(Upright(0),Upright(0.005)).Length==0,"deduplicate near-coincident cuts");
        Test(Inspect(Upright(0),Upright(800)).Length==0,"slab endpoint excluded from pending");
        Test(Inspect(Upright(0),Upright(200),Upright(400),Upright(600)).Length==2,"no phantom gaps");
        var cuts=new List<SlabCrossings.Cut>();
        var inspected=SlabCrossings.Beams(crossingEdge,new[]{Upright(-200),Upright(-100),Upright(0),Upright(200),Upright(800)},1500,true,cuts).ToArray();
        Test(cuts.Count==4&&inspected.Length==1&&inspected[0].X==100,"probe includes endpoints but excludes extensions");
        Test(Inspect(Upright(500)).Length==0,"one point insufficient");
        var rect=new[]{new BeamEdge(0,0,5400,0),new BeamEdge(5400,0,5400,1800),
            new BeamEdge(5400,1800,0,1800),new BeamEdge(0,1800,0,0)};
        BeamEdge VerticalFace(double x,double lo=-500,double hi=2400)=>new BeamEdge(x,lo,x,hi);
        SlabDepth[] Panel(params BeamEdge[] f)=>SlabPanelCheck.Find(rect,f,1500).ToArray();
        var frame=new[]{VerticalFace(1000),VerticalFace(1300),VerticalFace(5400),VerticalFace(5700)};
        var full=Panel(frame);
        const string secondary="bound$0$S-BEAM-SECD-DASH";
        Test(SlabLayerPolicy.Initial(secondary,0,false)==3&&SlabLayerPolicy.Initial("X|S-BEAM-DASH",0,false)==3,"nested primary and secondary beam layers");
        Test(SlabLayerPolicy.Initial(secondary,0,true)==0&&SlabLayerPolicy.Initial(secondary,2,false)==2,"respect edited roles");
        Test(!SlabLayerPolicy.Beam("S-BEAM-TEXT")&&!SlabLayerPolicy.Beam("C-GRID"),"reject annotation layers");
        Test(SlabLayerPolicy.Readable("MLINE")&&SlabLayerPolicy.Readable("INSERT")&&SlabLayerPolicy.Readable("LINE"),"slab input filters");
        Test(SlabPanelCheck.Support(rect,secondary,frame,250).Count(h=>h.ReviewReason.Contains("上限"))==2,"review narrow width setting");
        Test(SlabPanelCheck.Support(rect,"other",frame,250).Count()==0,"other layer retains limit");
        Test(full.Length==2&&full.All(h=>h.Depth==300&&h.X==1150&&h.ReviewReason==""),"panel across two sides with beam at right boundary");
        var other=new Dictionary<string,BeamEdge[]>{{"次梁",new[]{VerticalFace(1000),VerticalFace(1300)}},
            {"轴线",new[]{VerticalFace(1150)}},{"边梁",new[]{VerticalFace(5400),VerticalFace(5700)}}};
        var hints=SlabPanelCheck.Candidates(rect,other,1500).ToArray();
        Test(hints.Length==2&&hints.All(h=>h.ReviewReason.Contains("次梁")&&h.Depth==300&&h.X==1150),"unassigned pair across board");
        other.Remove("次梁");
        Test(!SlabPanelCheck.Candidates(rect,other,1500).Any(),"no axis or boundary hints");
        other["孤线"]=new[]{VerticalFace(1300)};
        Test(!SlabPanelCheck.Candidates(rect,other,1500).Any(),"no hints across layers");
        Test(Panel(VerticalFace(1000)).Length==0,"single axis");
        Test(Panel(VerticalFace(5400),VerticalFace(5700)).Length==0,"adjacent beam only");
        Test(Panel(VerticalFace(1000,2,1798),VerticalFace(1300,2,1798)).Count(h=>h.ReviewReason.Contains("2 mm"))==2,"panel near end warning");
        Test(Panel(VerticalFace(1000,0,1800),VerticalFace(1300,0,1800)).Length==2,"beam ends flush");
        Test(Panel(VerticalFace(1000,0,500),VerticalFace(1300,0,500)).Length==0,"partial beam");
        Test(Panel(VerticalFace(1000,0,900),VerticalFace(1000,900,1800),VerticalFace(1300)).Count(h=>h.ReviewReason=="")==2,"split interior");
        Test(Panel(VerticalFace(1000,0,900),VerticalFace(1000,915,1800),VerticalFace(1300)).Count(h=>h.ReviewReason!="")==2,"internal interruption");
        Test(Panel(VerticalFace(1000,0,900),VerticalFace(1000,921,1800),VerticalFace(1300)).Length==0,"large interruption");
        Test(Panel(VerticalFace(1000),VerticalFace(1000),VerticalFace(1300)).Length==2,"duplicate linework");
        Test(Panel(VerticalFace(1000),VerticalFace(3000)).Length==0,"excessive separation");
        BeamEdge RotatePanelEdge(BeamEdge e){
            double u=e.X+e.U*e.Length,v=e.Y+e.V*e.Length;
            return new BeamEdge(0.6*e.X-0.8*e.Y,0.8*e.X+0.6*e.Y,0.6*u-0.8*v,0.8*u+0.6*v);}
        Test(SlabPanelCheck.Find(rect.Select(RotatePanelEdge).ToArray(),frame.Select(RotatePanelEdge).ToArray(),1500).Count()==2,"rotated panel");
        var contour=new BeamEdge(0,0,1000,0);
        BeamEdge Face(double y,double start=0,double end=1000)=>new BeamEdge(start,y,end,y);
        SlabDepth? Depth(params BeamEdge[] faces)=>SlabDepth.Measure(contour,0,faces,1500);
        Test(Depth(Face(0),Face(-200))!.Depth==0,"flush edge");
        Test(SlabDepth.Measure(contour,1,new[]{Face(0),Face(200)},1500)!.Depth==200,"far face");
        Test(!Depth(Face(10),Face(-190))!.Exceeds(10),"at limit");
        Test(!Depth(Face(-2),Face(198))!.Exceeds(10),"below limit");
        Test(Depth(Face(11),Face(-189))!.Exceeds(10),"over limit");
        Test(!Depth(Face(11),Face(-189))!.Exceeds(12),"custom limit");
        Test(Depth(Face(12))==null&&Depth(Face(10),Face(210))==null,"one face or outside");
        Test(Depth(Face(12,0,500),Face(-188,500,1000))==null,"no shared span");
        var worst=Depth(Face(5,0,500),Face(20,1000,500),Face(-180))!;
        Test(worst.Segment.X==500&&worst.Segment.Length==500&&worst.FaceX==750&&worst.FaceY==20,"highlight actual overlap and face");
        var reversed=SlabDepth.Measure(new BeamEdge(1000,0,0,0),1,new[]{Face(180),Face(-20)},1500)!;
        Test(reversed.FaceX==500&&reversed.FaceY==-20,"reversed face direction");
        var far=SlabDepth.Measure(contour,1,new[]{Face(0),Face(200)},1500)!;
        Test(far.FaceY==200,"far face witness");
        var slope=SlabDepth.Measure(new BeamEdge(0,0,300,400),0,new[]{new BeamEdge(-12,9,288,409),new BeamEdge(148,-111,448,289)},1500)!;
        Test(Math.Abs(slope.FaceX-138)<1e-6&&Math.Abs(slope.FaceY-209)<1e-6,"oblique witness point");
        Test(Depth(Face(5,0,500),Face(20,1000,500),Face(-180))!.X==750,"split support worst span");
        Test(Depth(Face(100),Face(-1600))==null,"maximum width");
        Test(Depth(Face(210),Face(410),Face(-210),Face(-410))==null,"gap between supports");
        Test(SlabDepth.Measure(contour,1,new[]{Face(180),Face(-20)},1500)!.Depth==180,"inside direction");
        Test(SlabDepth.Measure(new BeamEdge(1000,0,0,0),-1,new[]{Face(180),Face(-20)},1500)!.Depth==180,"mirrored direction");
        Test(SlabDepth.Measure(new BeamEdge(0,0,300,400),0,new[]{new BeamEdge(-12,9,288,409),new BeamEdge(148,-111,448,289)},1500)!.Exceeds(10),"oblique edge");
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
        var namedInvalid=new PrintSheet("图框",0,0,800,400){Number="A",Title="图纸"};
        var validInner=new PrintSheet("inner",12,510,309,720);
        var duplicate=new PrintSheet("矩形 · 外框",0,500,420,797);
        var scope=PrintSheet.InWindow(new[]{inner,misc,a,b,c,namedInvalid,validInner,duplicate},920,798,0,0);
        Test(scope.Count==3&&scope.Contains(a)&&scope.Contains(b)&&scope.Contains(c),"only complete standard outer frames");
        Test(PrintSheet.InWindow(new[]{namedInvalid},0,0,1000,1000).Count==0,"name or attribute cannot qualify wrong size");
        Test(PrintSheet.InWindow(pages,0,500,420,797).Single()==a,"single frame does not expand selection");
        Test(PrintSheet.InWindow(pages,1,500,420,797).Count==0,"reject partial frame");
        var longFrame=new PrintSheet("PL",0,0,105100,59400);
        Test(PrintSheet.InWindow(new[]{longFrame},105100,0,0,59400).Single()==longFrame,"extended inside reversed window");
        Test(PrintSheet.InWindow(new[]{a,b,c},0,0,920,798).Count==3,"keep adjacent sheets");
        Test(new PrintSheet("demo",0,0,420,297){Subproject="楼栋",Number="01"}.NamedPdf("[子项]_[图号]","",1)=="楼栋_01.pdf","subproject filename");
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
        Test(extended.Paper=="A1+1/4"&&extended.FrameScale=="1:100","automatic extended size and scale");
        Test(extended.IndexRow(1)[3]=="1:100"&&extended.NamedPdf("[比例]","",1)=="1_100.pdf","calculated scale output");
        Test(extended.OutputScale("ISO_A3_(420.00_x_297.00_MM)")=="1:250.24","fit by limiting edge");
        var ambiguous=new PrintSheet("同名",0,0,84100,29700);
        PrintSheet.DetectFormats(new[]{ambiguous,extended});
        Test(ambiguous.Paper=="A3+1"&&ambiguous.NeedsChoice,"batch scale estimate");
        ambiguous.DrawingScale="1：50";
        PrintSheet.DetectFormats(new[]{ambiguous});
        Test(ambiguous.Paper=="A1+1"&&!ambiguous.NeedsChoice,"explicit scale resolves tie");
        ambiguous.TitlePaper="A3+1";
        PrintSheet.DetectFormats(new[]{ambiguous});
        Test(ambiguous.Paper=="A3+1"&&ambiguous.FrameScale=="1:100"&&ambiguous.EffectiveScale=="1：50","preserve title scale");
        var settings=new PlotMemory(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        {
            Test(PlotStyleOptions.Read(settings)==null,"existing preferences keep model flags");
            settings.Set("styleOptions","0001");
            Test(PlotStyleOptions.Read(settings)==null,"invalid options ignored");
            for(int mask=0;mask<8;mask++){
                var opt=new PlotStyleOptions((mask&1)!=0,(mask&2)!=0,(mask&4)!=0);
                settings.Set("styleOptions",opt.Encode());
                var restored=PlotStyleOptions.Read(settings);
                Test(restored!=null&&restored.Encode()==opt.Encode()&&restored.PrintWeights==((mask&3)!=0),
                    "style options and linked lineweights "+mask);
            }
            string root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try{
                foreach(string ext in new[]{".ctb",".STB",".txt"}){
                    string table="构件图"+ext;
                    string target=Path.Combine(root,table);
                    File.WriteAllText(target,"");
                    try{
                        Test(PlotStyleOptions.TablePath(" ;"+root,table)==(ext==".txt"?"":target),"CAD table lookup "+ext);
                        Test(PlotStyleOptions.TablePath(root,target)=="","reject absolute style path "+ext);
                    }finally{File.Delete(target);}
                }
            }finally{Directory.Delete(root);}
        }
        settings.StoreRegions(regular,new[]{PlotMemory.Box(regular,780,20,800,40)});
        var enlarged=new PrintSheet("A1",0,0,84100,59400);
        Test(enlarged.Paper=="A1"&&enlarged.NeedsChoice,"A1 exact with alternate A3");
        {
            var page=new PrintSheet("A1",0,0,84100,59400){Number="附图PC5#-13"};
            const string a1="ISO_full_bleed_A1_(841.00_x_594.00_MM)";
            var trace=new PlotPageTrace{Sheet=page,Page=1,Medium=a1.ToLowerInvariant(),
                Device="DWG To PDF.pc3",Style="monochrome.ctb"};
            Test(trace.MatchMedium(new[]{"ISO_A3",a1})==a1,"retain canonical spelling after refresh");
            bool rejected=false;
            try{trace.MatchMedium(new[]{"ISO_A3"});}catch(InvalidOperationException){rejected=true;}
            Test(rejected&&trace.Step=="核对设备纸张","no silent media substitution");
            string calls="";
            trace.SetWindow(-500,-40,83600,59360,()=>calls+="W",()=>calls+="A",_=>true);
            Test(calls=="WA","normal window order");
            calls="";
            trace.SetWindow(-500,-40,83600,59360,()=>{
                calls+="W";if(calls.Length==1)throw new ArgumentException();
            },()=>calls+="A",ex=>ex is ArgumentException);
            Test(calls=="WAW","seed bounds only on rejected window type");
            calls="";rejected=false;
            try{trace.SetWindow(0,0,84,59,()=>{calls+="W";throw new InvalidOperationException();},
                ()=>calls+="A",ex=>ex is ArgumentException);}
            catch(InvalidOperationException){rejected=true;}
            Test(rejected&&calls=="W","no retry on unrelated failures");
            foreach(var max in new[]{0d,-1,double.NaN,double.PositiveInfinity}){
                rejected=false;
                try{trace.SetWindow(0,0,max,10,()=>calls+="W",()=>calls+="A",_=>true);}
                catch(InvalidOperationException){rejected=true;}
                Test(rejected&&calls=="W","reject bad bounds before driver "+max);
            }
            calls="";
            try{trace.SetWindow(0,0,84100,59400,()=>calls+="W",()=>{
                calls+="A";throw new ArgumentException("eInvalidInput");
            },_=>true);}
            catch(ArgumentException ex){
                string reason=trace.Describe(ex);
                Test(new[]{"附图PC5#-13","A1","设置窗口范围","eInvalidInput","84100","DWG To PDF.pc3","monochrome.ctb"}.All(reason.Contains),
                    "retain error, failing step, drawing, window, device and style");
            }
            Test(calls=="WA","bad area should never start another plot");
        }
        var reduced=enlarged.Candidates.Single(f=>f.Label=="A3");
        enlarged.ChooseFormat(reduced,settings);
        Test(enlarged.FrameScale=="1:200"&&!enlarged.NeedsChoice,"manual A3 output");
        var portrait=new PrintSheet("other",0,0,59400,84100);
        portrait.RestoreFormat(settings);PrintSheet.DetectFormats(new[]{portrait});
        Test(portrait.SameSize(enlarged)&&portrait.Paper=="A3"&&portrait.NeedsChoice,"suggest saved size across rotations");
        portrait.TitlePaper="A1";PrintSheet.DetectFormats(new[]{portrait});
        Test(portrait.Paper=="A1"&&!portrait.NeedsChoice,"title overrides memory");
        enlarged.ChooseFormat(null,settings);PrintSheet.DetectFormats(new[]{enlarged});
        Test(enlarged.Paper=="A1"&&enlarged.NeedsChoice,"restore automatic");
        var saved=settings.Region(enlarged,0,out _);
        Test(saved!=null&&saved(enlarged,new TitleLabel(79100,3000,"当前","0","",0)),"remember geometry across scale");
        Test(settings.Region(extended,0,out _)==null,"different frames never reuse regions");
        var history=new ReviewHistory();
        var ev=new ReviewEvidence(new DrawingSource("Line","S-BEAM","1/2"),"梁","不一致","集中",1,2,210,"标注",200,1);
        history.Store(new ReviewBatch("梁宽","",new[]{ev}));
        history.Store(new ReviewBatch("叠合板","",new ReviewEvidence[0]));
        history.Store(new ReviewBatch("梁宽","复测",new[]{ev}));
        Test(history.Read().Length==2&&history.Read().Single(b=>b.Module=="梁宽").Summary=="复测","latest per module");
        Test(ev.Description().Contains("S-BEAM")&&ev.Description().Contains("210")&&ev.Description().Contains("1/2"),"measurement source");
        for(int i=0;i<ModelProfile.Providers.Length;i++)
        {
            Test(new Uri(ModelProfile.Portal(i)).Scheme=="https","HTTPS developer console");
            Test(new Uri(ModelProfile.ChatSite(i)).Scheme=="https"&&ModelProfile.ChatSite(i)!=ModelProfile.Portal(i),"separate web chat");
        }
        var profile=new ModelProfile(settings,0){Model="example",Endpoint="https://example.com/v1"};
        Test(profile.Validate()=="","offline config valid");
        profile.Store(settings);
        Test(new ModelProfile(settings,0).Model=="example"&&new ModelProfile(settings,1).Model=="","independent profiles");
        profile.Endpoint="https://example.com/?key=example";
        Test(profile.Validate()!="","reject query strings");
        Test(TypcToolCatalog.All.Single(t=>t.Code=="TYAI").Area=="AI 助手","embedded AI");
        Test(TypcToolCatalog.All.Where(t=>t.Area=="AI 助手").Select(t=>t.Code).SequenceEqual(new[]{"TYAI","TYMCP","TYAIREV","TYAICFG"})&&
            TypcToolCatalog.Search("WorkBuddy").Length==0&&TypcToolCatalog.Search("TYWB").Length==0,"AI menu and search without WorkBuddy");
        Test(TypcToolCatalog.Search("TYMCP").Single().Area=="AI 助手","MCP connection menu");
        Test(TypcToolCatalog.Search("TYAIREV").Single().Label=="校审记录","review entry");
        return n;
    }
}
