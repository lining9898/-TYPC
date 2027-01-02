using CadDrawingNumber;
using System.Text.Json;

int checks = 0;
{
    var s=StairSpec.NewFlight();
    var top=s.Bars.Single(b=>b.编号=="5");
    var lower=s.Bars.Single(b=>b.编号=="7");
    var longitudinal=s.Bars.Single(b=>b.编号=="4");
    top.直径=10;
    AssertRole("auto R25 and 100 at d10",s.Check()==""&&top.StandardHoop&&top.折弯半径==25&&top.弯脚长==100,true);
    AssertRole("end spacing uses updated R on first check",longitudinal.Layout.Start==s.保护层+30,true);
    AssertRole("opposite end unchanged",lower.折弯半径==20&&lower.弯脚长==80,true);
    var dims=s.BendDimensions(top);
    var expected=2*(dims[0]+dims[1])-8*(25+5)+3*Math.PI*25+200;
    AssertRole("d10 cut includes two straight tails plus 540 degrees",Math.Abs(expected-s.BendLength(top))<1e-6&&top.料表单长==Math.Round(expected),true);
    AssertRole("schedule d10 callout",new StairSheet(s).Marks.Any(m=>m.Bar==top&&m.Text=="钩 2×100  R25"),true);
    top.直径=6;
    AssertRole("75mm minimum",s.Check()==""&&top.折弯半径==15&&top.弯脚长==75,true);
    longitudinal.直径=26;
    AssertRole("inner dia accommodates longitudinal",s.HoopDefaults(top).radius==16,true);
    longitudinal.直径=12;
    top.等级="HPB300";
    AssertRole("round up to whole mm",s.HoopDefaults(top).radius==11,true);
    top.等级="HRB500E";top.直径=8;
    AssertRole("500 grade",s.Check()==""&&top.折弯半径==28&&top.弯脚长==80,true);
    top.直径=28;
    AssertRole("500 grade threshold",s.HoopDefaults(top).radius==112,true);
    top.直径=12;top.等级="HRB400";
    AssertRole("do not silently shorten hook",s.Check().Contains("弯钩超出")&&top.弯脚长==120,true);
    top.直径=8;top.等级="待核";
    AssertRole("unsupported grade requires input",s.Check().Contains("暂无自动弯折规则"),true);
    top.箍筋取值="手填";top.折弯半径=22;top.弯脚长=85;
    AssertRole("manual dimensions",s.Check()==""&&top.折弯半径==22&&top.弯脚长==85,true);
    top.等级="HRB400";top.直径=10;
    AssertRole("manual below reference is flagged",s.Check()==""&&s.Review().Any(msg=>msg.Contains("R25")&&msg.Contains("100")),true);
    var ser=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));
    using var mem=new MemoryStream();ser.Serialize(mem,s);mem.Position=0;
    var copy=(StairSpec)ser.Deserialize(mem)!;
    copy.Bars[6].直径=10;
    AssertRole("manual and automatic XML reload",copy.Check()==""&&!copy.Bars[4].StandardHoop&&copy.Bars[4].折弯半径==22&&copy.Bars[4].弯脚长==85&&copy.Bars[6].折弯半径==25,true);
    var old=StairSpec.ForSchedule();
    old.Bars[4].中心线公式="矩形箍";old.Bars[4].公式参数="360+140+32";
    AssertRole("upgrade keeps independent formula",old.ApplyHoopDefaults()==1&&old.Check()==""&&old.Bars[6].StandardHoop&&old.Bars[4].长度方式=="顶部箍筋",true);
}
{
    var flight=StairSpec.NewFlight();
    AssertRole("new stair valid",flight.Check()=="",true);
    var sheetDefault=new StairSheet(flight);
    AssertRole("omit optional detail rows by default",!flight.加强筋详图&&!flight.埋件详图&&
        !sheetDefault.Marks.Any(m=>m.Layer is "预制楼梯_加强筋定位" or "预制楼梯_加强筋详图"||m.Text.Contains("通用示意")),true);
    AssertRole("single plan with positioning",sheetDefault.Inserts.Count(item=>item.key=="DH-LM")==2&&
        sheetDefault.Inserts.Count(item=>item.key=="DJ-PM")==4&&sheetDefault.Inserts.Count(item=>item.key=="DH-PM")==2&&
        !sheetDefault.Marks.Any(m=>m.Text.Contains("吊筋平面定位图")),true);
    var model=new StairScene(flight);
    AssertRole("all default bars have geometry",model.BarCount==102&&model.BarCount==flight.Bars.Sum(r=>r.根数)&&model.Unplaced.Count==0,true);
    foreach(var r in flight.Bars.Where(r=>r.部位.Contains("箍"))){
        var axis=flight.HoopAxis(r);
        AssertRole("new stirrup uses bent length "+r.编号,r.长度方式=="双钩箍筋"&&
            r.单长==Math.Round(flight.BendLength(r),MidpointRounding.AwayFromZero),true);
        var outline=sheetDefault.Marks.Single(m=>m.Bar==r&&m.Closed&&m.Layer=="预制楼梯_加强筋");
        AssertRole("one round corner double hook outline "+r.编号,axis.Length>100&&outline.Points.Length==axis.Length*2&&
            Math.Abs(Math.Sqrt(Math.Pow(outline.Points[0].X-outline.Points[^1].X,2)+Math.Pow(outline.Points[0].Y-outline.Points[^1].Y,2))-r.直径)<.005,true);
        AssertRole("both 135 degree hook legs "+r.编号,Math.Abs(axis[1].x-axis[0].x-r.弯脚长/Math.Sqrt(2))<.001&&
            Math.Abs(axis[1].y-axis[0].y-r.弯脚长/Math.Sqrt(2))<.001&&
            Math.Abs(axis[^2].x-axis[^1].x-r.弯脚长/Math.Sqrt(2))<.001&&
            Math.Abs(axis[^2].y-axis[^1].y-r.弯脚长/Math.Sqrt(2))<.001,true);
        AssertRole("3D and schedule follow the same hooks "+r.编号,
            model.Lines.Count(l=>l.bar==r)==(axis.Length-1)*r.根数&&
            sheetDefault.Marks.Any(m=>m.Bar==r&&m.Text=="钩 2×80  R20"),true);
    }
    AssertRole("anchored counts",flight.Bars.Where(r=>!r.Regular).Select(r=>flight.AnchoredCount(r)).SequenceEqual(new[]{4,4,8,2}),true);
    foreach(var sampleHook in new[]{StairSpec.NewFlight(),StairSpec.Tb1()}){
        var bend=sampleHook.Bars.Single(v=>v.编号=="9");
        AssertRole("hook profile cover",Math.Abs(sampleHook.HookProfileCover(bend)-20)<1e-6,true);
        sampleHook.Parts[0].居中=false;sampleHook.Parts[0].L1=90;
        sampleHook.Parts[0].立面偏移=5;
        var path=sampleHook.LocalAxes(bend).First();
        var tread=sampleHook.N-sampleHook.Parts[0].踏步;
        var corner=sampleHook.b1+tread*sampleHook.b;
        AssertRole("hook cover independent of anchor",path.Any(pt=>Math.Abs(corner-pt.X-bend.直径/2-20)<1e-6)&&
            path.Any(pt=>Math.Abs(sampleHook.Level(tread)-pt.Z-bend.直径/2-20)<1e-6),true);
        bend.弯筋定位="手填纵偏";
        AssertRole("manual hook offset",Math.Abs(sampleHook.LocalAxes(bend).First()[0].X-path[0].X)>1,true);
    }
    var oldHook=StairSpec.NewFlight();
    oldHook.Bars[9].分段="120+370+264.1681+120";oldHook.Bars[9].单长=859;
    AssertRole("short cover warning",oldHook.Review().Any(msg=>msg.Contains("最小净距")),true);
    AssertRole("new hook clears soffit",flight.Bars.Skip(7).Take(4).Select(r=>r.单长).SequenceEqual(new[]{694d,710,847,1165}),true);
    AssertRole("legacy unplaced kept",StairSpec.ForSchedule().Bars.Count(r=>!r.Regular&&r.局部定位=="未定位")==4,true);
    var hit=StairClashes.Check(flight,model).First(h=>h.First=="1 号筋"&&h.Second=="顶左销键孔");
    AssertRole("hole conflict uses actual station",hit.Depth>0&&hit.At.X==flight.J1&&hit.Bar==flight.Bars[0],true);
    AssertRole("highlight only implicated bars",model.Members.Count(r=>hit.Contains(r.start))==1,true);
    var p=new StairPoint(0,0,0);var q=new StairPoint(10,0,0);
    AssertRole("axes skew",StairClashes.Closest(p,q,new(5,-5,3),new(5,5,3),out var at)==3&&at.X==5&&at.Z==1.5,true);
    AssertRole("axes parallel",StairClashes.Closest(p,q,new(5,2,0),new(12,2,0),out _)==2,true);
    AssertRole("finite segment end",StairClashes.Closest(p,q,new(13,4,0),new(13,4,0),out _)==5,true);
    AssertRole("crossing segments",StairClashes.Closest(p,q,new(5,-1,0),new(5,1,0),out _)==0,true);
    foreach(var sample in new[]{flight,StairSpec.Tb1()}){
        AssertRole("full model check",sample.Check()=="",true);
        foreach(bool split in new[]{false,true})foreach(int scale in new[]{15,20,25,40}){
            sample.分图=split;sample.比例=scale;
            var sheet=new StairSheet(sample);
            var edges=sheet.Marks.Where(m=>m.Layer=="构件_图框").SelectMany(m=>m.Points).ToArray();
            AssertRole("frame extents "+sample.编号+" "+split+" "+scale,
                sheet.Marks.SelectMany(m=>m.Points).All(z=>z.X>=-.01&&z.X<=edges.Max(t=>t.X)+.01&&z.Y>=edges.Min(t=>t.Y)-.01&&z.Y<=edges.Max(t=>t.Y)+.01),true);
            var bubbles=sheet.Marks.Where(m=>m.Layer=="预制楼梯_钢筋引线"&&m.Radius>sample.字高*scale*.8).ToArray();
            AssertRole("leader bubbles separated "+scale,bubbles.Length==2*sample.Bars.Count&&bubbles.SelectMany((a,i)=>bubbles.Skip(i+1).Select(b=>
                Math.Pow(a.Points[0].X-b.Points[0].X,2)+Math.Pow(a.Points[0].Y-b.Points[0].Y,2)>Math.Pow(a.Radius+b.Radius,2))).All(clear=>clear),true);
        }
    }
    flight.Parts[0].镜像=false;
    AssertRole("anchor mismatch caught",flight.Check().Contains("定位需要")&&flight.AnchoredCount(flight.Bars[9])==6,true);
}
{
    var s=StairSpec.ForSchedule();
    AssertRole("note defaults",s.Check()==""&&s.布置说明&&StairNotes.Lines(s).Count()==4,true);
    var full=new StairSheet(s);
    AssertRole("compact schedule fields",new[]{"构件信息表","砼等级","构件尺寸","附件用量清单表","附件类型"}
        .All(label=>full.Marks.Any(m=>m.Text==label))&&!full.Marks.Any(m=>m.Text.StartsWith("待复核 ")||
        m.Text.StartsWith("示意图，")||m.Text.StartsWith("保护层 ")||m.Text.StartsWith("顶孔 ")||
        m.Text=="距顶端 X"||m.Text=="距左边 Y"||m.Text.StartsWith("防滑槽 ")),true);
    var template=s.说明;
    s.混凝土="C40";s.保护层=25;
    string Render(string text)=>StairNotes.Resolve(s,text,s.说明钢筋简写);
    AssertRole("notes resolve current data",Render(template).Contains("C40")&&Render(template).Contains("25 mm")&&s.说明==template,true);
    AssertRole("legacy letters and literal names",Render("等级为Q，保护层Cmm，Q235 C30 CAD PC C轴 f12")=="等级为C40，保护层25mm，Q235 C30 CAD PC C轴 f12",true);
    s.说明钢筋简写=true;
    AssertRole("steel shorthand",Render("f12和D8，M1 HRB400")=="HRB400 Φ12和HRB335 Φ8，M1 HRB400",true);
    s.说明="{编号} {混凝土} {保护层} {板厚} {踏步数} {梯宽} {梯高} {踏宽}";
    AssertRole("note variables",Render(s.说明)=="ST-31-25 C40 25 130 9 1205 1550 260",true);
    s.布置说明=false;
    AssertRole("notes off",!new StairSheet(s).Marks.Any(m=>m.Layer==StairNotes.Layer),true);
    var ser=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));
    using var buf=new MemoryStream();ser.Serialize(buf,s);buf.Position=0;
    var copy=(StairSpec)ser.Deserialize(buf)!;
    AssertRole("note XML",!copy.布置说明&&copy.说明钢筋简写&&copy.说明==s.说明,true);
    using var legacy=new StringReader("<StairSpec><说明>原项目说明</说明></StairSpec>");
    var old=(StairSpec)ser.Deserialize(legacy)!;
    AssertRole("old notes",old.布置说明&&StairNotes.Lines(old).Single().text=="原项目说明",true);
    s.布置说明=true;s.说明="1、"+new string('长',125)+"\n\n3、详见节点";
    var lines=StairNotes.Lines(s).ToArray();
    AssertRole("wrap with hanging indent",lines.Length==5&&lines[1].indent==2&&lines[3].text==""&&lines[4].indent==0,true);
    s.说明=string.Join("\r\n",Enumerable.Repeat("按项目详图复核。",110));
    foreach(bool split in new[]{false,true}){
        s.分图=split;
        var sheet=new StairSheet(s);
        var border=sheet.Marks.Where(m=>m.Layer=="构件_图框").SelectMany(m=>m.Points);
        var panel=sheet.Marks.Where(m=>m.Layer==StairNotes.Layer).ToList();
        AssertRole("note panel stays inside frame",panel.Count(m=>m.Text!="")==111&&panel.SelectMany(m=>m.Points)
            .All(p=>p.Y>border.Min(z=>z.Y)&&p.Y<(split?0:border.Max(z=>z.Y))),true);
    }
}
{
    var s=StairSpec.Tb1();
    string issue=s.Check();
    AssertRole("TB-1 valid: "+issue,issue=="",true);
    var b=s.Bars;
    AssertRole("TB-1 native and integer schedule",!s.UseTianzheng&&s.单长取整&&b.All(r=>r.单长==Math.Round(r.单长)),true);
    AssertRole("TB-1 12 marks, counts",b.Select(r=>r.根数).SequenceEqual(new[]{12,7,28,8,9,6,9,8,8,2,2,2}),true);
    int[] target={3297,3029,1257,1210,1156,1130,1072,713,783,1130,3268,3254};
    for(int i=0;i<target.Length;i++){
        var r=b[i];
        AssertRole($"TB-1 mark {i+1} computed {r.单长}",Math.Round(r.单长,MidpointRounding.AwayFromZero)==target[i],true);
        AssertRole("TB-1 placements "+r.编号,s.BarAxes(r).Count()==r.根数,true);
    }
    AssertRole("TB-1 main bar returns",s.RunAxis(b[0]).Length==3&&s.RunAxis(b[1]).Length==2&&
        s.RunAxis(b[10]).Length==4&&s.RunAxis(b[11]).Length==3,true);
    AssertRole("TB-1 edge depth",s.RunSection(b[10],2,0)==85&&s.RunSection(b[11],2,0)==45,true);
    AssertRole("TB-1 upper lower stagger",b[0].Layout.At(1)==137.5&&b[0].Layout.At(11)==1135&&
        b[1].Layout.At(1)==187.5&&b[1].Layout.At(5)==987.5&&b[1].Layout.At(6)==1135,true);
    AssertRole("TB-1 hoop spacing",b[4].Layout.FirstGap==115&&b[6].Layout.LastGap==90,true);
    AssertRole("TB-1 distribution",Math.Abs(b[2].Layout.At(1)-316.138)<.001&&Math.Abs(s.BendLength(b[2])-1256.832)<.001,true);
    AssertRole("TB-1 ends",b[3].Layout.Step==104&&b[5].Layout.Step==135,true);
    var sheet=new StairSheet(s,2);var scene=new StairScene(s);
    AssertRole("TB-1 projections",sheet.Marks.Count(m=>m.Bar==b[2]&&m.Layer=="预制楼梯_剖面钢筋"&&m.Points.Length>80)==2,true);
    AssertRole("TB-1 local rods",scene.BarCount==101&&scene.Unplaced.Count==0&&s.LocalAxes(b[8]).Select(a=>a[0].Y).Distinct().OrderBy(p=>p).SequenceEqual(new double[]{250,350,820,920}),true);
    AssertRole("TB-1 pin correction",s.LocalAxes(b[7]).Any(a=>a[0].Z==-133),true);
    AssertRole("TB-1 unaltered reference",b[2].对照单长==1251&&s.Review().Any(m=>m.Contains("1251"))&&s.Review().Any(m=>m.Contains("1.948")),true);
    AssertRole("TB-1 bore walls",scene.Faces.Count(f=>f.rgb==0x455D70)==4*48*2,true);
    AssertRole("TB-1 groove at depth",scene.Faces.Any(f=>f.rgb==0x768EA0&&f.a.Z==s.H-s.槽深),true);
    AssertRole("TB-1 drip recess",scene.Faces.Any(f=>f.rgb==0x768EA0&&f.a.Z==-s.t2+s.滴水深),true);
    bool Covers(double x,double y,StairPoint a,StairPoint b,StairPoint c){
        double Side(StairPoint p,StairPoint q)=>(q.X-p.X)*(y-p.Y)-(q.Y-p.Y)*(x-p.X);
        var v=new[]{Side(a,b),Side(b,c),Side(c,a)};
        return v.Sum()!=0&&(v.Min()>=0||v.Max()<=0);
    }
    AssertRole("TB-1 pin through opening",!scene.Faces.Any(f=>(f.rgb==0xD6E3E9||f.rgb==0x8297A6)&&Covers(s.J1,s.E1-s.Left,f.a,f.b,f.c)),true);
    s.加强筋详图=true;s.埋件详图=true;
    var fullTb1=new StairSheet(s);
    AssertRole("TB-1 frame includes details",fullTb1.Marks.SelectMany(m=>m.Points).All(p=>p.Y>=0)&&fullTb1.Inserts.All(i=>i.at.Y>0),true);
    AssertRole("TB-1 CAD inserts aligned",fullTb1.Inserts.All(i=>fullTb1.Marks.Any(m=>m.PreviewOnly&&Math.Abs(m.Points[0].X-i.at.X-i.geometry[0].Points[0].X)<.01&&
        Math.Abs(m.Points[0].Y-i.at.Y-(i.flip?-1:1)*i.geometry[0].Points[0].Y)<.01)),true);
    AssertRole("TB-1 placement outlines",fullTb1.Marks.Where(m=>m.Layer=="预制楼梯_加强筋定位"&&m.Closed)
        .GroupBy(m=>m.Bar).Select(g=>g.Count()).SequenceEqual(new[]{4,8,2}),true);
    var tbChain=fullTb1.Marks.Where(m=>m.Layer=="PUB_DIM"&&m.Bar==b[0]).ToArray();
    AssertRole("TB-1 end pitches in dimension chain",tbChain.Length==5&&tbChain[2].DimensionOverride=="100×9=<>"&&
        !fullTb1.Marks.Any(m=>m.Text=="首98"||m.Text=="尾115"),true);
    AssertRole("TB-1 review available in editor",s.Review().Any(m=>m.Contains("对照 1251"))&&
        !fullTb1.Marks.Any(m=>m.Text.Contains("对照 1251")),true);
    AssertRole("TB-1 station",s.RunWarnings().Any(m=>m.Contains("距顶端约")),true);
    AssertRole("TB-1 coordinates valid",fullTb1.Marks.SelectMany(m=>m.Points).All(p=>float.IsFinite(p.X)&&float.IsFinite(p.Y)),true);
    var ser=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));
    using var buf=new MemoryStream();ser.Serialize(buf,s);buf.Position=0;
    var clone=(StairSpec)ser.Deserialize(buf)!;
    AssertRole("TB-1 XML",clone.Check()==""&&!clone.UseTianzheng&&clone.单长取整&&clone.Bars[0].Layout.FirstGap==97.5&&new StairScene(clone).BarCount==101,true);
    clone.优先天正=false;
    using var nativeBuf=new MemoryStream();ser.Serialize(nativeBuf,clone);nativeBuf.Position=0;
    AssertRole("explicit native retained",!((StairSpec)ser.Deserialize(nativeBuf)!).UseTianzheng,true);
    b[2].上层错距=51;AssertRole("distribution station bounds",s.Check()!="",true);
    b[2].上层错距=0;b[8].分段="115+352+216+120";AssertRole("outer segments verify",s.Check().Contains("783"),true);
    b[8].分段="115+352+216+115";b[9].根数=3;AssertRole("anchor count mismatch",s.Check().Contains("定位"),true);
    b[9].根数=2;b[11].斜段内移=1;
    AssertRole("edge warning",s.Check()==""&&s.RunWarnings().Any(m=>m.Contains("1、12")),true);
    var even=StairSpec.ForSchedule();even.Bars[0].布筋方式="两端调距";even.Bars[0].间距=113;
    AssertRole("edge mode exact pitch",even.Check()==""&&even.Bars[0].Layout.At(10)==1170,true);
    even.Bars[0].间距=700;
    AssertRole("two intervals actual pitch",even.Check()==""&&even.Bars[0].实际间距=="565"&&!even.Bars[0].Layout.Chain.Contains("0×"),true);
    AssertRole("edge mode short run",even.Check()==""&&even.Bars[0].Layout.At(1)==605,true);
}

{
    var s=StairSpec.NewFlight();
    var hook=s.Parts.First(p=>p.SideHook);
    hook.居中=false;hook.L1=82;hook.镜像=true;
    foreach(double distance in new[]{75d,62}){
        hook.距斜板底=distance;
        s.b=distance==75?260:285;
        AssertRole("side hook input valid",s.Check()=="",true);
        var preview=new StairSheet(s,0);
        var centreX=s.b1+(s.N-1-hook.踏步)*s.b+82;
        var left=preview.Inserts.Single(i=>i.key=="DH-PM"&&Math.Abs(i.at.X-centreX)<.01);
        double centreZ=left.at.Y-s.t2;
        double normal=(centreZ-(s.H-s.t1)+(centreX-s.X0)*s.Slope)/Math.Sqrt(1+s.Slope*s.Slope);
        AssertRole("hook station and soffit distance",Math.Abs(normal-distance)<.001&&
            preview.Inserts.Count(i=>i.key=="DH-LM"&&Math.Abs(i.at.X-centreX)<.01)==2,true);
        var model=hook.Model!;
        var outline=left.geometry[0].Points;
        var dx=outline[1].X-outline[0].X;var dz=outline[1].Y-outline[0].Y;
        AssertRole("side hook long edge follows soffit",dx>0&&dz<0&&Math.Abs(dz+dx*s.Slope)<.001&&
            Math.Abs(Math.Sqrt(dx*dx+dz*dz)-(model.Width+40))<.001,true);
        var holes=left.geometry.Where(m=>m.Radius>0).Select(m=>m.Points[0]).ToArray();
        AssertRole("hook legs centered",holes.Length==2&&Math.Abs(holes[0].X+holes[1].X)<.001&&
            Math.Abs(holes[0].Y+holes[1].Y)<.001,true);
        var scene=new StairScene(s);
        var legs=scene.Lines.Where(line=>line.layer==StairLayer.Fittings&&line.diameter==14&&
            Math.Abs(line.a.X-centreX)<120&&Math.Abs(line.b.Y-line.a.Y)>model.Depth*.75).ToArray();
        AssertRole("3D hook legs still extend into both faces",legs.Length==4&&legs.Count(l=>l.b.Y>l.a.Y)==2&&
            legs.All(l=>l.b.Y>0&&l.b.Y<s.B&&l.a.Z==l.b.Z&&l.a.X==l.b.X),true);
        AssertRole("3D hook matches both side-view circles",holes.All(p=>legs.Count(l=>
            Math.Abs(l.a.X-centreX-p.X)<.001&&Math.Abs(l.a.Z-centreZ-p.Y)<.001)==2),true);
        var plans=preview.Inserts.Where(i=>i.key=="DH-LM"&&Math.Abs(i.at.X-centreX)<.01).ToArray();
        AssertRole("plan uses projected width and mirrors only depth",plans.Count(i=>i.flip)==1&&plans.All(i=>
            Math.Abs(i.geometry[0].Points[0].X-(model.Width-model.Diameter)/2/Math.Sqrt(1+s.Slope*s.Slope))<.001),true);
        var body=new StairSheet(s);
        var drawn=body.Inserts.First(i=>i.key=="DH-PM");
        AssertRole("CAD block matches preview orientation",drawn.geometry[0].Points.SequenceEqual(outline),true);
        var pin=preview.Inserts.First(i=>i.key=="DJ-LM");
        AssertRole("tread pin remains upright",pin.geometry[0].Points.SequenceEqual(
            s.Parts.First(p=>p.Model?.Kind=="DJ").Model!.Shape(false)[0].Points),true);
    }
    s.埋件详图=true;
    var detail=new StairSheet(s);
    AssertRole("side hook catalog detail stays unrotated",detail.Inserts.Where(i=>i.key=="DH-PM")
        .Any(i=>i.geometry[0].Points[0].Y==i.geometry[0].Points[1].Y),true);
    hook.距斜板底=-1;
    AssertRole("negative hook offset invalid",s.Check().Contains("距斜板底"),true);
}
{
    var s=StairSpec.ForSchedule();
    AssertRole("3D valid initial data",s.Check()=="",true);
    var view=new StairScene(s);
    AssertRole("3D landing width and profile",view.Width==s.B+s.tc&&view.Height==s.H+s.t2&&
        s.Profile().All(p=>view.Faces.Any(f=>new[]{f.a,f.b,f.c}.Any(v=>v.X==p.x&&Math.Abs(v.Z-p.y)<.00001))),true);
    AssertRole("3D missing local coordinates reported",view.Unplaced.SequenceEqual(new[]{"8","8a","9","10"})&&
        view.BarCount==s.Bars.Where(r=>r.Regular).Sum(r=>r.根数),true);
    AssertRole("3D mirrored inserts",view.PartCount==6&&view.External==0,true);
    var pin=view.Lines.Where(l=>l.layer==StairLayer.Fittings&&l.diameter==20).ToArray();
    AssertRole("3D pin depth and mirror",pin.Length==4&&pin[0].a.Y+pin[1].a.Y==s.B&&
        pin[0].a.Z==s.Level(s.N-2)&&pin[0].a.Z-pin[0].b.Z==150,true);
    var r=s.Bars[0];var dist=s.Bars[2];
    AssertRole("3D longitudinal returns",view.Lines.Count(l=>l.bar==r)==3*r.根数,true);
    var points=view.Lines.Where(l=>l.bar==dist).ToArray();
    AssertRole("3D transversal axes",points.Length==dist.根数&&points.All(l=>l.b.Y-l.a.Y==s.B-2*s.保护层)&&
        points.Select(l=>(l.a.X,l.a.Z)).SequenceEqual(s.DistributionPoints(dist)),true);
    AssertRole("3D end positions",view.Lines.Where(l=>l.bar==s.Bars[3]).Select(l=>(l.a.X,l.a.Z)).SequenceEqual(s.EndPoints(s.Bars[3])),true);
    AssertRole("3D hoops",view.Lines.Count(l=>l.bar==s.Bars[4])==4*s.Bars[4].根数,true);
    r.布筋方式="固定间距";s.挑出方向="左侧";s.Parts[0].立面偏移=-25;
    AssertRole("3D changed parameters",s.Check()=="",true);
    var updated=new StairScene(s);
    AssertRole("3D update quantity and actual positions",updated.Lines.Where(l=>l.bar==r).Select(l=>l.a.Y).Distinct()
        .SequenceEqual(Enumerable.Range(0,9).Select(i=>40d+130*i)),true);
    AssertRole("3D left projection and offset",updated.Faces.Min(f=>Math.Min(f.a.Y,f.b.Y))==-s.tc&&
        updated.Lines.First(l=>l.layer==StairLayer.Fittings).a.Z==pin[0].a.Z-25,true);
    s.Parts.Clear();s.Bars.Clear();s.销键孔=false;s.防滑槽=false;s.滴水线=false;
    var bare=new StairScene(s);
    AssertRole("3D empty cage",bare.Lines.All(l=>l.layer==StairLayer.Concrete&&l.diameter==0)&&bare.BarCount==0,true);
    foreach(var model in EmbedModel.Catalog()){
        s.Parts.Clear();s.Parts.Add(new StairPart{Model=model,名称=model.Name,规格=model.Size,位置="左侧",H1=30,镜像=true});
        var built=new StairScene(s);
        AssertRole("3D insert "+model.Kind,s.Check()==""&&built.PartCount==2&&built.Lines.Any(l=>l.layer==StairLayer.Fittings),true);
    }
    s.Parts[0].Model=null;
    AssertRole("3D external insert location only",new StairScene(s).External==2,true);
}
{
    var s=StairSpec.ForSchedule();
    var r=s.Bars[0];
    AssertRole("pitch controls quantity",s.Check()==""&&r.根数==10&&Math.Abs(r.Layout.Step-1130d/9)<1e-9,true);
    AssertRole("pitch displayed not used as rounded coordinates",r.实际间距=="125.56"&&Math.Abs(r.Layout.At(9)-1170)<1e-9,true);
    r.布筋方式="固定间距";
    AssertRole("fixed station from left",s.Check()==""&&r.根数==9&&r.Layout.At(0)==40&&r.Layout.At(8)==1080,true);
    AssertRole("trailing space included in margin",r.Layout.End==125&&r.末端余量=="90",true);
    var marks=new StairSheet(s,2).Marks;
    var section=marks.Where(m=>m.Bar==r&&m.Layer=="预制楼梯_加强筋"&&m.Radius==5).Select(m=>m.Points[0].X).ToArray();
    AssertRole("fixed pitch drawn in section",section.Length>=9&&section.Take(9).Select((x,i)=>x-section[0]==130*i).All(b=>b),true);
    var chain=marks.Where(m=>m.Layer=="PUB_DIM"&&m.Bar==r).ToArray();
    AssertRole("fixed pitch chain",chain.Length==3&&chain[1].DimensionOverride=="130×8=<>"&&
        chain[0].Points[1]==chain[1].Points[0]&&chain[1].Points[1]==chain[2].Points[0]&&
        chain.All(m=>m.Points[2].Y==chain[0].Points[2].Y),true);
    AssertRole("fixed pitch only in callout",r.Callout.EndsWith("9Φ10@130")&&
        !new StairSheet(s,4).Marks.Any(m=>m.Bar==r&&m.Text=="130"),true);
    var serializer=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));
    using var mem=new MemoryStream();serializer.Serialize(mem,s);mem.Position=0;
    var saved=(StairSpec)serializer.Deserialize(mem)!;
    AssertRole("spacing roundtrip",saved.Check()==""&&saved.Bars[0].布筋方式=="固定间距"&&saved.Bars[0].根数==9,true);
    r.间距=11.3;
    AssertRole("decimal exact interval",s.Check()==""&&r.根数==101&&r.末端余量=="0",true);
    r.间距=1200;
    AssertRole("fixed single at start",s.Check()==""&&r.根数==1&&r.Layout.At(0)==40&&!r.Callout.Contains("@"),true);
    r.间距=0;AssertRole("no zero spacing",s.Check().Contains("正间距"),true);
    r.间距=1;AssertRole("prevent excessive count",s.Check().Contains("500"),true);
    r.布筋方式="按根数均分";r.根数=6;r.间距=0;
    AssertRole("manual count independent of pitch",s.Check()==""&&r.根数==6&&r.Layout.Step==226&&r.Layout.End==35,true);
    r.根数=1;AssertRole("single centered",s.Check()==""&&r.Layout.At(0)==605&&r.实际间距=="—",true);
    r.左距=s.B;AssertRole("margins exceed span",s.Check().Contains("净距"),true);
    r.左距=40;
    var dist=s.Bars[2];
    dist.布筋方式="按根数均分";dist.根数=23;
    AssertRole("double total even",s.Check().Contains("偶数"),true);
    dist.根数=24;
    AssertRole("double count spacing",s.Check()==""&&Math.Abs(dist.Layout.Step*11+75-s.Incline)<1e-8,true);
    dist.布筋方式="固定间距";dist.间距=200;
    AssertRole("incline repeated",s.Check()==""&&dist.根数==28&&dist.Layout.At(13)==2640,true);
    var points=new StairSheet(s,2).Marks.Where(m=>m.Bar==dist&&m.Layer=="预制楼梯_分布筋"&&m.Radius==4).ToArray();
    AssertRole("incline placement",points.Length==28&&points[0].Points[0].X==points[14].Points[0].X&&
        Math.Abs((points[1].Points[0].X-points[0].Points[0].X)*s.Incline/(s.X1-s.X0)-200)<.001,true);
    var end=s.Bars[3];end.布筋方式="固定间距";end.间距=100;
    AssertRole("end row automatic inset",s.Check()==""&&end.Layout.Start==34&&end.根数==8&&end.末端余量=="32",true);
    AssertRole("local reinforcement count only",s.Bars[7].布筋方式=="按件计数"&&s.Bars[7].实际间距=="—",true);
    var legacy=StairSpec.Sample();var old=legacy.Bars[2];
    old.根数=23;
    AssertRole("legacy manual odd layers retained",legacy.Check()==""&&old.Layout.PerLayer==12&&old.根数==23,true);
    old.根数方式="按梯宽";old.间距=130;
    AssertRole("legacy count axis retained",legacy.Check()==""&&old.根数==10&&old.Layout.Range=="斜长双层",true);
    old.布筋方式="按间距均分";
    AssertRole("new mode uses physical run",legacy.Check()==""&&old.根数==46,true);
}
{
    var s=StairSpec.ForSchedule();
    var main=s.Bars[0];
    AssertRole("initial rebar",s.Check()=="",true);
    var original=main.单长;
    main.顶段=120;main.底段=270;
    AssertRole("end overrides",s.Check()==""&&main.单长<original,true);
    var axis=s.RunAxis(main);
    AssertRole("top return matches schedule",Math.Abs(axis[1].x-axis[0].x-120)<.0001,true);
    AssertRole("bottom return matches schedule",Math.Abs(axis[3].x-axis[2].x-270)<.0001,true);
    AssertRole("run geometry matches length",Math.Abs(main.单长-s.NominalSegments(main).Sum())<=.051,true);
    main.底段=9000;AssertRole("outside flight",s.Check().Contains("端段超出"),true);
    main.顶段=main.底段=0;
    AssertRole("automatic endpoint restoration",s.Check()==""&&main.单长==original,true);
    foreach(bool split in new[]{false,true}){
        s.分图=split;
        var sheet=new StairSheet(s);
        foreach(var title in new[]{"1-1","2-2","3-3"})
            AssertRole("three reinforcement sections "+title,sheet.Marks.Count(m=>m.Layer=="预制楼梯_视图标题"&&m.Text==title)==1,true);
        AssertRole("all rows have leader",s.Bars.All(b=>sheet.Marks.Any(m=>m.Bar==b&&m.Layer=="预制楼梯_钢筋引线"&&m.Points.Length==3)),true);
        AssertRole("matching schedule selection",s.Bars.All(b=>sheet.Marks.Any(m=>m.Bar==b&&m.Text==b.编号&&m.Layer=="构件_文字")),true);
        AssertRole("cut indices",sheet.Marks.Count(m=>m.Layer=="预制楼梯_剖面索引"&&m.Text!="")==6,true);
        AssertRole("middle distribution pair",sheet.Marks.Count(m=>m.Bar==s.Bars[2]&&m.Layer=="预制楼梯_剖面钢筋"&&m.Closed)==2,true);
    }
    var pin=s.Bars[7];
    pin.销键端="底端";
    AssertRole("pin at lower end only",new StairSheet(s,2).Marks.Count(m=>m.Bar==pin&&m.Layer=="预制楼梯_加强筋")==1,true);
    pin.销键端="两端";
    AssertRole("pin at both ends",new StairSheet(s,2).Marks.Count(m=>m.Bar==pin&&m.Layer=="预制楼梯_加强筋")==2,true);
    var returnBar=s.Bars[7];returnBar.分段="300+94+300";
    var hook=s.Bars[9];hook.分段="120+370+249+120";
    AssertRole("no inferred angle",s.DetailAxis(hook).Length==0,true);
    hook.钩角=37;
    AssertRole("stated hook angle",s.Check()==""&&s.DetailAxis(hook).Length==5,true);
    s.加强筋详图=true;
    foreach(var r in new[]{returnBar,hook,s.Bars[10]}){
        var path=s.DetailAxis(r);
        double nominal=path.Zip(path.Skip(1),(a,b)=>Math.Sqrt(Math.Pow(a.x-b.x,2)+Math.Pow(a.y-b.y,2))).Sum();
        AssertRole("centreline length "+r.编号,Math.Abs(nominal-r.单长)<.02,true);
        AssertRole("closed local detail "+r.编号,new StairSheet(s).Marks.Any(m=>m.Bar==r&&m.Closed&&m.Layer=="预制楼梯_加强筋详图"),true);
    }
    hook.钩角=90;AssertRole("reject hook angle",s.Check().Contains("钩角"),true);
    hook.钩角=37;s.显示编号=false;
    AssertRole("hide leaders",!new StairSheet(s).Marks.Any(m=>m.Layer=="预制楼梯_钢筋引线"),true);
    var ser=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));using var xml=new MemoryStream();
    main.顶段=120;ser.Serialize(xml,s);xml.Position=0;
    var copy=(StairSpec)ser.Deserialize(xml)!;
    AssertRole("restore new fields",copy.Check()==""&&copy.Bars[0].顶段==120&&copy.Bars[9].钩角==37,true);
}
{
    var s=StairSpec.ForSchedule();
    var pins=s.Locations().Where(i=>i.part.位置=="踏面").ToArray();
    var loops=s.Locations().Where(i=>i.part.位置=="右侧").ToArray();
    AssertRole("M20 pin defaults",pins.Length==4&&pins.All(i=>i.part.Model?.Kind=="DJ"&&i.part.规格=="M20"),true);
    AssertRole("14 loop defaults",loops.Length==2&&loops.All(i=>i.part.Model?.Kind=="DH"&&i.part.规格=="Φ14"),true);
    var b=s.Bars[7];var c=s.Bars[8];var d=s.Bars[9];
    b.分段="300+94+300";c.分段="305 ＋ 100 ＋ 305";d.分段="120+370+249+120";
    AssertRole("verify fixed lengths",s.Check()==""&&b.单长==694&&c.单长==710&&d.单长==859,true);
    var marks=new StairSheet(s,4).Marks;
    string[] Segments(StairBar bar)=>marks.Where(m=>m.Layer=="构件_钢筋小样尺寸"&&m.Bar==bar).Select(m=>m.Text).ToArray();
    AssertRole("return bar segments",Segments(b).SequenceEqual(new[]{"300","弧长 94","300"})&&
        Segments(c).SequenceEqual(new[]{"305","弧长 100","305"}),true);
    AssertRole("hook segments",Segments(d).SequenceEqual(new[]{"120","370","249","120"})&&
        new[]{b,c,d}.All(row=>marks.Any(m=>m.Layer=="构件_钢筋形状"&&m.Bar==row)),true);
    b.分段="300+95+300";
    AssertRole("fixed delta",s.Check().Contains("+1 mm")&&b.单长==694,true);
    b.分段="";d.分段="120+619+120";
    AssertRole("hook needs four numbers",s.Check().Contains("4 个分段"),true);
    d.分段="120+370+249+120";s.标注比例=35;
    var serializer=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));
    using var buffer=new MemoryStream();serializer.Serialize(buffer,s);buffer.Position=0;
    var restored=(StairSpec)serializer.Deserialize(buffer)!;
    AssertRole("restore segment labels, inserts and scale",restored.Check()==""&&restored.DimensionScale==35&&restored.Bars[9].分段==d.分段&&restored.Parts[1].规格=="Φ14",true);
}
{
    var s=StairSpec.ForSchedule();
    s.比例=25;
    AssertRole("follow sheet dimension scale",s.Check()==""&&s.DimensionScale==25,true);
    var original=new StairSheet(s,2).Marks.Where(m=>m.Layer=="PUB_DIM").ToArray();
    var len=s.Bars[0].单长;
    s.标注比例=40;
    AssertRole("independent dimension scale",s.Check()==""&&s.DimensionScale==40&&s.比例==25&&s.Bars[0].单长==len,true);
    var changed=new StairSheet(s,2).Marks.Where(m=>m.Layer=="PUB_DIM").ToArray();
    AssertRole("same measurements",changed.Length==original.Length&&changed.Zip(original,(a,b)=>
        a.Points.Take(2).SequenceEqual(b.Points.Take(2))&&a.Height==120&&b.Height==75).All(x=>x),true);
    AssertRole("dimension layout spacing",changed[0].Points[2]!=original[0].Points[2],true);
    s.标注比例=201;AssertRole("scale limit",s.Check()!="",true);s.标注比例=0;
    foreach(int dia in new[]{8,14,22}){
        s.Bars[0].直径=dia;
        s.Bars[1].直径=dia+2;
        s.Bars[2].直径=dia==8?8:10;
        s.Bars[2].左距=0;
        s.Bars[2].右距=0;
        AssertRole("distribution input",s.Check()=="",true);
        var marks=new StairSheet(s,2).Marks;
        var circles=marks.Where(m=>m.Layer=="预制楼梯_分布筋").ToList();
        var outlines=marks.Where(m=>(m.Layer=="预制楼梯_上部纵筋"||m.Layer=="预制楼梯_下部纵筋"||m.Layer=="预制楼梯_加强筋")&&m.Points.Length==8&&m.Color!=6).ToList();
        AssertRole("both main and edge layers",outlines.Count==4&&circles.Count==s.Bars[2].根数,true);
        double Distance(StairMark c,StairMark line){
            var p=c.Points[0];double shortest=double.MaxValue;bool inside=false;
            for(int j=0;j<line.Points.Length;j++){
                var a=line.Points[j];var b=line.Points[(j+1)%line.Points.Length];
                double dx=b.X-a.X,dy=b.Y-a.Y,x=p.X-a.X,y=p.Y-a.Y;
                if((a.Y>p.Y)!=(b.Y>p.Y)&&x<dx*y/dy)inside=!inside;
                double f=Math.Clamp((x*dx+y*dy)/(dx*dx+dy*dy),0,1);
                shortest=Math.Min(shortest,Math.Sqrt(Math.Pow(x-f*dx,2)+Math.Pow(y-f*dy,2)));
            }
            return inside?-shortest:shortest;
        }
        double minGap=circles.Min(c=>outlines.Min(o=>Distance(c,o))-c.Radius);
        AssertRole("clear longitudinal contours including folds "+minGap,minGap>=-.002,true);
    }
    s.t=95;
    AssertRole("insufficient depth for double distribution",s.Check().Contains("排布空间不足"),true);
}
{
    var spec=StairSpec.ForSchedule();
    foreach(double dia in new[]{8.0,10,16,22}){
        spec.Bars[0].直径=dia;
        AssertRole("outline inputs",spec.Check()=="",true);
        var marks=new StairSheet(spec,2).Marks;
        var bar=marks.Single(m=>m.Layer=="预制楼梯_下部纵筋");
        var points=bar.Points;
        AssertRole("bar closed",bar.Closed&&points.Length==8,true);
        for(int i=0;i<3;i++){
            var a=points[i];var b=points[i+1];var c=points[7-i];
            double dx=b.X-a.X,dy=b.Y-a.Y;
            double distance=Math.Abs(dx*(a.Y-c.Y)-dy*(a.X-c.X))/Math.Sqrt(dx*dx+dy*dy);
            AssertRole("normal thickness "+dia+" run "+i,Math.Abs(distance-dia)<.002,true);
        }
        var rings=marks.Where(m=>m.Layer=="预制楼梯_加强筋"&&m.Points.Length==4).ToArray();
        AssertRole("stirrup boundaries",rings.Length==4&&rings.All(m=>m.Closed)
            &&Math.Abs(rings[1].Points[0].X-rings[0].Points[0].X-spec.Bars[4].直径)<.002,true);
        AssertRole("round bar ends",marks.Any(m=>m.Layer=="预制楼梯_加强筋"&&m.Closed&&m.Radius==dia/2),true);
        AssertRole("distribution diameter",marks.Where(m=>m.Layer=="预制楼梯_分布筋").All(m=>m.Closed&&m.Radius==4),true);
    }
    var u=spec.Bars[2];u.长度方式="分段求和";u.形状="U形";u.分段="90+1140+90";u.调整=-20;
    AssertRole("U bar nominal dimensions and net length",spec.Check()==""&&u.单长==1300,true);
    var list=new StairSheet(spec,4).Marks;
    AssertRole("U shape shows both legs and span",list.Where(m=>m.Bar==u&&m.Layer=="构件_钢筋小样尺寸").Select(m=>m.Text).SequenceEqual(new[]{"90","1140","90"}),true);
    AssertRole("no dimensions invented from fixed length",list.Any(m=>m.Bar==spec.Bars[7]&&m.Text=="分段待填"),true);
    var stirrups=list.Where(m=>m.Layer=="构件_钢筋形状"&&m.Bar?.部位.Contains("箍")==true).ToArray();
    AssertRole("two 135 degree tails",stirrups.Length==2&&stirrups.All(m=>!m.Closed&&m.Points.Length>100&&
        Math.Abs((m.Points[1].Y-m.Points[0].Y)-(m.Points[1].X-m.Points[0].X))<.01&&
        Math.Abs((m.Points[^1].Y-m.Points[^2].Y)-(m.Points[^1].X-m.Points[^2].X))<.01),true);
    AssertRole("default schedule complete",!list.Any(m=>m.Text.Contains("待核")),true);
    spec.Bars[7].形状="自动";
    AssertRole("unknown shape leaves cell empty",!new StairSheet(spec,4).Marks.Any(m=>m.Bar==spec.Bars[7]&&m.Layer=="构件_钢筋形状"),true);
    u.分段="90.5+1140.4+90.6";u.调整=0;
    AssertRole("schedule rounding preserves data",spec.Check()==""&&u.单长==1321.5,true);
    var rounded=new StairSheet(spec,4).Marks;
    AssertRole("round half up in mm",rounded.Where(m=>m.Bar==u&&m.Layer=="构件_钢筋小样尺寸")
        .Select(m=>m.Text).SequenceEqual(new[]{"91","1140","91"})&&rounded.Any(m=>m.Text=="1322"),true);
    AssertRole("keep total metres",rounded.Any(m=>m.Text==u.总长米.ToString("0.####")),true);
    u.分段="90+1140";AssertRole("missing leg",spec.Check()!="",true);
    u.形状="L形";AssertRole("two legs",spec.Check()=="",true);
    spec.钢筋表=false;
    AssertRole("hidden schedule",new StairSheet(spec).Marks.Any(m=>m.Layer is "构件_钢筋形状" or "构件_钢筋小样尺寸"),false);
}
{
    const string dimensions="构件_钢筋小样尺寸";
    foreach(var s in new[]{StairSpec.NewFlight(),StairSpec.Tb1()}){
        AssertRole("sample valid for sketch",s.Check()=="",true);
        var preview=new StairSheet(s,4).Marks;
        var drawing=new StairSheet(s).Marks;
        var h=s.字高*s.比例;
        for(int i=0;i<s.Bars.Count;i++){
            var r=s.Bars[i];
            var labels=preview.Where(m=>m.Bar==r&&m.Layer==dimensions).ToArray();
            AssertRole("matching labels in drawing "+r.编号,labels.Length>0&&labels.Select(m=>m.Text).SequenceEqual(
                drawing.Where(m=>m.Bar==r&&m.Layer==dimensions&&!m.PreviewOnly).Select(m=>m.Text)),true);
            AssertRole("labels fit shape cell "+r.编号,labels.All(m=>m.Centered&&m.MaxWidth>0&&
                m.Points[0].X-m.MaxWidth/2>=27*h&&m.Points[0].X+m.MaxWidth/2<=48*h&&
                Math.Abs(m.Points[0].Y+(4.8+i*5)*h)+m.Height/2<=2.5*h),true);
        }
    }
    var spec=StairSpec.NewFlight();
    var first=spec.Bars[0];
    foreach(var formula in StairBar.CenterlineShapes.Skip(1)){
        first.中心线公式=formula;
        first.公式参数=formula switch{
            "直筋"=>"2345","双弯折"=>"321＋1222＋432＋48＋22＋38",
            "矩形箍" or "135°双钩"=>"321+1222+48","角开口双钩箍"=>"321+1222+432+48",
            _=>"321+1222+432+87+48"
        };
        AssertRole("formula valid "+formula,spec.Check()=="",true);
        var labels=new StairSheet(spec,4).Marks.Where(m=>m.Bar==first&&m.Layer==dimensions).Select(m=>m.Text).ToArray();
        AssertRole("formula lengths only "+formula,first.FormulaSegments().All(n=>labels.Any(t=>t.EndsWith(n.ToString())))&&
            !labels.Any(t=>t=="48"||t=="22"||t=="38"),true);
    }
}
{
    var s=StairSpec.ForSchedule();
    var compact=new StairSheet(s,0);
    AssertRole("grouped stair runs by default",!s.逐级标注&&compact.Marks.Any(m=>m.Text.Contains("8×260 = 2080")),true);
    AssertRole("rounded stair rise without false product",compact.Marks.Any(m=>m.Text.Contains("1550 均分9级"))&&
        !compact.Marks.Any(m=>m.Text.Contains("172.2")||m.Text.Contains("9×172 =")),true);
    AssertRole("specified spacing in callout",s.Bars[0].Callout.EndsWith("@130")&&s.Bars[1].Callout.EndsWith("@150")&&
        s.Bars[2].Callout.EndsWith("@200")&&Math.Abs(s.Bars[0].Layout.At(9)-1170)<1e-7,true);
    s.Bars[11].间距=140;
    AssertRole("edge bars omit pitch",!s.Bars[11].Callout.Contains("@"),true);
    var rebar=new StairSheet(s,2);
    var dims=rebar.Marks.Where(m=>m.Layer=="PUB_DIM"&&m.Bar==s.Bars[0]).ToArray();
    AssertRole("eight equal spaces",StairSheet.SpacingEquation(1130,8).Replace("<>","1130")=="141.25×8=1130",true);
    AssertRole("true chain across lower layer",dims.Length==3&&dims[1].DimensionOverride=="125 5/9×9=<>"&&
        dims.Select(m=>m.Points[1].X-m.Points[0].X).SequenceEqual(new float[]{40,1130,35}),true);
    AssertRole("no actual pitch in schedule",!new StairSheet(s,4).Marks.Any(m=>m.Text.Contains("实距")||m.Bar==s.Bars[0]&&m.Text=="126"),true);
    s.逐级标注=true;
    var expanded=new StairSheet(s,0);
    AssertRole("individual stair pitches",expanded.Marks.Count(m=>m.Layer=="PUB_DIM")>compact.Marks.Count(m=>m.Layer=="PUB_DIM"),true);
    s.逐级标注=false;
    var unequal=StairSpec.ForSchedule();
    unequal.hs=160;unequal.hw=180;unequal.H=1530;
    var split=new StairSheet(unequal,0);
    AssertRole("different end rises stay separate",split.Marks.Any(m=>m.Text.Contains("7×170 = 1190"))&&
        split.Marks.Count(m=>m.Layer=="PUB_DIM")==compact.Marks.Count(m=>m.Layer=="PUB_DIM")+2,true);
    AssertRole("native dimension default",!s.UseTianzheng&&!StairSpec.Sample().UseTianzheng,true);
    s.优先天正=true;
    AssertRole("Tianzheng opt-in",s.UseTianzheng,true);
    s.标注比例=40;AssertRole("independent scale native",!s.UseTianzheng,true);s.标注比例=0;
    AssertRole("new bars HRB400",s.Bars.All(b=>b.等级=="HRB400")&&new StairBar().等级=="HRB400",true);
    s.Bars[0].等级="HRB500E";s.Bars[1].等级="待核";
    var sheet=new StairSheet(s);
    AssertRole("grade on drawing and schedule",sheet.Marks.Any(m=>m.Text=="HRB500E")&&sheet.Marks.Any(m=>m.Text.Contains("HRB500E  ")&&m.Text.Contains("Φ10")),true);
    AssertRole("pending grade preserved",s.Bars[1].Grade=="待核",true);
    AssertRole("orthogonal dimension segments",sheet.Marks.Where(m=>m.Layer=="PUB_DIM").All(m=>
        m.Points.Length==3&&(m.Points[0].X==m.Points[1].X ^ m.Points[0].Y==m.Points[1].Y)),true);
}
{
    var spec=StairSpec.Sample();
    spec.Parts.Clear();
    foreach(var model in EmbedModel.Catalog()){
        AssertRole(model.Kind+" valid",model.Check()=="",true);
        AssertRole(model.Kind+" two views",model.Shape(true).Count>0&&model.Shape(false).Count>0,true);
        spec.Parts.Add(new StairPart{Model=model,名称=model.Name,规格=model.Size,代号=model.Kind,H1=200,镜像=true});
    }
    AssertRole("catalog schedule",spec.Check()=="",true);
    spec.埋件详图=true;
    var layout=new StairSheet(spec);
    AssertRole("plan, elevation and two details",layout.Inserts.Count==55,true);
    AssertRole("eleven part cards",layout.Marks.Count(q=>q.Text.Contains("2 件"))==11,true);
    AssertRole("dimension chains",layout.Chains().All(q=>q.Length>=3),true);
    spec.埋件详图=false;
    AssertRole("hide details",new StairSheet(spec).Inserts.Count==33,true);
    spec.Parts[0].位置="左侧";spec.Parts[0].H1=50;
    var side=new StairSheet(spec,-1).Inserts.Where(i=>i.key=="M1-LM").ToArray();
    AssertRole("side view flips inward",side.Length==2&&side[0].flip&&!side[1].flip,true);
    var ser=new System.Xml.Serialization.XmlSerializer(typeof(StairSpec));
    using var stream=new MemoryStream();ser.Serialize(stream,spec);stream.Position=0;
    var copy=(StairSpec)ser.Deserialize(stream)!;
    AssertRole("roundtrip",copy.Check()==""&&copy.Parts[3].Model!.Depth==640&&!copy.埋件详图,true);
    copy.Parts[1].Model!.Diameter=120;
    AssertRole("invalid hook",copy.Check()!="",true);
    copy.Parts[1].Model!.Diameter=12;copy.Parts[1].代号="M1";
    AssertRole("conflicting code",copy.Check()!="",true);
}
{
    var stair=StairSpec.ForSchedule();
    AssertRole("Stair "+stair.Check(),stair.Check()=="",true);
    var longitudinal=stair.Bars[0];
    double expected=stair.L-2*(stair.保护层+longitudinal.直径/2)+stair.Incline-(stair.X1-stair.X0);
    AssertRole("longitudinal length",Math.Abs(longitudinal.单长-expected)<=.05,true);
    AssertRole("top stirrup perimeter",stair.Bars[4].单长==2*(400+180-4*24),true);
    var bar=stair.Bars[2];
    AssertRole("net width",bar.单长==1165,true);
    bar.长度方式="分段求和";bar.分段="90+1140+90";bar.根数方式="手填";bar.根数=24;
    AssertRole("L20G302 p14 ZST-12-28 nominal segments",stair.Check()==""&&bar.单长==1320&&bar.总长米==31.68,true);
    bar.调整=-20;bar.根数方式="按梯宽";bar.间距=130;
    AssertRole("round up spacing",stair.Check()==""&&bar.根数==10&&bar.单长==1300,true);
    AssertRole("weight using density",Math.Abs(bar.Kg(7850)-13*7850*Math.PI*16/1e6)<1e-8,true);
    bar.分段="90++90";
    AssertRole("invalid segments",stair.Check()!="",true);
    bar.长度方式="梯宽直筋";bar.根数方式="按斜长双层";bar.调整=0;
    AssertRole("double distribution",stair.Check()==""&&bar.根数==2*(1+Math.Ceiling((stair.Incline-75)/130)),true);
    AssertRole("sample reinforcement",stair.Bars.Skip(7).Take(4).Select(b=>b.单长).SequenceEqual(new double[]{694,710,859,1165}),true);
    stair.Bars[7].单长=0;
    AssertRole("pending schedule",new StairSheet(stair).Marks.Any(m=>m.Text=="待补加工数据"),true);
    stair.Bars[7].单长=705;
    AssertRole("complete schedule",!new StairSheet(stair).Marks.Any(m=>m.Text=="待补加工数据"),true);
    stair.B+=100;stair.ResetLengths();
    AssertRole("recalculate width",stair.Check()==""&&bar.单长==1265&&stair.Bars[7].单长==705&&stair.Bars[8].单长==710&&stair.Bars[9].单长==859,true);
    AssertRole("10 across width",stair.Bars.Single(r=>r.编号=="10").单长==1265,true);
    var legacy=StairSpec.Sample();
    AssertRole("restore uses fixed bars",legacy.Bars[7].长度方式=="固定单长"&&legacy.Bars[10].长度方式=="梯宽直筋",true);
    AssertRole("keep original sample",legacy.Check()==""&&legacy.Bars[0].单长==3354,true);
}
void AssertRole(string name, bool actual, bool expected)
{
    if (actual != expected) throw new Exception($"{name}: expected {expected}, got {actual}");
    checks++;
}
AssertRole("central only accepts beam ID", BeamReviewRolePolicy.AcceptLabel(true, true, false), true);
AssertRole("central layer does not ingest a local size", BeamReviewRolePolicy.AcceptLabel(false, true, false), false);
AssertRole("local layer does not ingest a central size", BeamReviewRolePolicy.AcceptLabel(true, false, true), false);
AssertRole("same layer both roles accepts local sizes", BeamReviewRolePolicy.AcceptLabel(false, true, true), true);
AssertRole("same layer both roles accepts central sizes", BeamReviewRolePolicy.AcceptLabel(true, true, true), true);
AssertRole("standalone line on edge layer is not a leader", BeamReviewRolePolicy.AcceptLeader(false, true, true), false);
AssertRole("native leader on shared layer is still usable", BeamReviewRolePolicy.AcceptLeader(true, true, true), true);
AssertRole("leader not read from unselected layer", BeamReviewRolePolicy.AcceptLeader(true, false, false), false);
AssertRole("standalone line on independent leader layer", BeamReviewRolePolicy.AcceptLeader(false, false, true), true);
void Expect(string name, WidthResult result, WidthStatus status, double width = 0)
{
    if (result.Status != status || status == WidthStatus.Measured && Math.Abs(result.Width - width) > 0.01)
        throw new Exception($"{name}: expected {status}/{width}, got {result.Status}/{result.Width}");
    checks++;
}
List<BeamEdge> Horizontal(params double[] ordinates) =>
    ordinates.Select(y => new BeamEdge(-10000, y, 10000, y)).ToList();
WidthResult Locate(List<BeamEdge> edges, double y = 0, double height = 300) =>
    PlanWidth.Locate(edges, 0, y, 1, 0, 1500, height);

Expect("size beyond reinforcing text rows", Locate(Horizontal(1100, 1500)), WidthStatus.Measured, 400);
Expect("near pair wins regardless of enumeration order", Locate(Horizontal(1200, 1600, -400, -800)), WidthStatus.Measured, 400);
Expect("reverse enumeration", Locate(Horizontal(-800, -400, 1600, 1200)), WidthStatus.Measured, 400);
Expect("equally close beams stay ambiguous", Locate(Horizontal(-600, -200, 200, 600)), WidthStatus.Ambiguous);
Expect("near tie stays ambiguous", Locate(Horizontal(-600, -200, 300, 700)), WidthStatus.Ambiguous);
Expect("shared boundary cannot identify beam versus gap", Locate(Horizontal(-600, -200, 200, 600)), WidthStatus.Ambiguous);
Expect("closer wrong-width beam is still measured", Locate(Horizontal(-600, -400, 1200, 1600)), WidthStatus.Measured, 200);
Expect("three edges do not justify measuring the outer pair", Locate(Horizontal(-200, 0, 200), 100, 100), WidthStatus.Ambiguous);
Expect("duplicate edges do not create ambiguity", Locate(Horizontal(100, 100, 500, 500)), WidthStatus.Measured, 400);
Expect("search remains bounded by maximum width", Locate(Horizontal(1600, 2000)), WidthStatus.NoPair);
Expect("search remains bounded by text height", Locate(Horizontal(700, 1100), height: 100), WidthStatus.NoPair);
Expect("zero text height", Locate(Horizontal(100, 500), height: 0), WidthStatus.NoPair);
Expect("single edge", Locate(Horizontal(100)), WidthStatus.NoPair);
Expect("short edges outside longitudinal projection",
    PlanWidth.Locate(new[] {new BeamEdge(10,100,20,100),new BeamEdge(10,500,20,500)},0,0,1,0,1500,300), WidthStatus.NoPair);
Expect("reversed vertical edges",
    PlanWidth.Locate(new[] {new BeamEdge(1100,10000,1100,-10000),new BeamEdge(1500,-10000,1500,10000)},0,0,0,1,1500,300),WidthStatus.Measured,400);
Expect("explicit anchor at crossing stays ambiguous",
    PlanWidth.Check(new[] {new BeamEdge(-1000,-200,1000,-200),new BeamEdge(-1000,200,1000,200),new BeamEdge(-150,-1000,-150,1000),new BeamEdge(150,-1000,150,1000)},0,0,1500),WidthStatus.Ambiguous);


var leftManual = new BeamEdge(0, 0, 1000, 0);
var rightManual = new BeamEdge(900, 350, 100, 350);
Expect("manual pair measures actual wrong width despite expected 400",
    PlanWidth.MeasureSelectedPair(leftManual, rightManual, 300, 0, 1500), WidthStatus.Measured, 350);
Expect("manual first click outside shared span",
    PlanWidth.MeasureSelectedPair(leftManual, rightManual, 950, 0, 1500), WidthStatus.NoPair);
Expect("manual pick same edge", PlanWidth.MeasureSelectedPair(leftManual, leftManual, 300, 0, 1500), WidthStatus.NoPair);
Expect("manual crossing edges", PlanWidth.MeasureSelectedPair(leftManual, new BeamEdge(300, -500, 300, 500),
    300, 0, 1500), WidthStatus.NoPair);
Expect("manual pair respects width cap",
    PlanWidth.MeasureSelectedPair(leftManual, rightManual, 300, 0, 300), WidthStatus.NoPair);
Expect("manual oblique pair", PlanWidth.MeasureSelectedPair(new BeamEdge(0,0,1000,1000),
    new BeamEdge(-100,100,900,1100), 300,300,1500), WidthStatus.Measured, Math.Sqrt(20000));

using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","beam-region.json")));
var actualEdges = fixture.RootElement.GetProperty("Edges").EnumerateArray().Select(e =>
    new BeamEdge(e[0].GetDouble(),e[1].GetDouble(),e[2].GetDouble(),e[3].GetDouble())).ToList();
foreach (var label in fixture.RootElement.GetProperty("Labels").EnumerateArray())
{
    double x=label.GetProperty("X").GetDouble(), y=label.GetProperty("Y").GetDouble();
    double angle=label.GetProperty("Rotation").GetDouble(), height=label.GetProperty("Height").GetDouble();
    double ux=Math.Cos(angle), uy=Math.Sin(angle), width=label.GetProperty("ExpectedWidth").GetDouble();
    // The independent DWG reader cannot calculate SHX text extents. Exercise
    // insertion points and representative centers, without claiming CAD bounds.
    foreach(double normalShift in new[]{0.0,0.35,0.5})
        foreach(double baselineShift in new[]{0.0,2.0})
            Expect($"DWG {label.GetProperty("Text").GetString()} shift {normalShift}/{baselineShift}",
                PlanWidth.Locate(actualEdges,x-uy*height*normalShift+ux*height*baselineShift,
                    y+ux*height*normalShift+uy*height*baselineShift,ux,uy,1500,height),WidthStatus.Measured,width);
}
BeamLeaderPath Stroke(params double[] points)
{
    var segments=new List<BeamEdge>();
    for(int i=2;i<points.Length;i+=2)
        segments.Add(new BeamEdge(points[i-2],points[i-1],points[i],points[i+1]));
    return new BeamLeaderPath(segments);
}
var callout=new AnnotationBox(50,-850,350,-550);
var crossEdges=Horizontal(-100,100);
crossEdges.Add(new BeamEdge(-200,-4000,-200,4000));
crossEdges.Add(new BeamEdge(200,-4000,200,4000));
WidthResult Leader(IList<BeamEdge> edges, params BeamLeaderPath[] paths) =>
    LeaderWidth.Locate(edges,paths,callout,1,0,300,1500);
Expect("multi-row label alongside stroke interior",Leader(crossEdges,Stroke(0,0,0,-1400)),WidthStatus.Measured,200);
Expect("leader orientation reversed",Leader(crossEdges,Stroke(0,-1400,0,0)),WidthStatus.Measured,200);
Expect("wrong direction at crossing is excluded",Leader(crossEdges,Stroke(0,0,0,-1400)),WidthStatus.Measured,200);
Expect("missing leaders stay unresolved",Leader(crossEdges),WidthStatus.NoPair);
Expect("faraway stroke ignored",Leader(crossEdges,Stroke(2000,0,2000,-1400)),WidthStatus.NoPair);
Expect("excessively long stroke ignored",Leader(crossEdges,Stroke(0,0,0,-5000)),WidthStatus.NoPair);
Expect("both tips next to text are not a leader anchor",Leader(crossEdges,Stroke(0,-500,0,-900)),WidthStatus.NoPair);
Expect("both ends in different beams stay ambiguous",Leader(Horizontal(-100,100,-1500,-1300),Stroke(0,0,0,-1400)),WidthStatus.Ambiguous);
Expect("separate leaders to different beams stay ambiguous",Leader(Horizontal(-100,100,-1500,-1300),Stroke(0,0,0,-700),Stroke(0,-700,0,-1400)),WidthStatus.Ambiguous);
Expect("duplicate leader paths do not create ambiguity",Leader(crossEdges,Stroke(0,0,0,-1400),Stroke(0,-1400,0,0)),WidthStatus.Measured,200);
WidthResult NearTip(IList<BeamEdge> edges, BeamLeaderPath leader) =>
    LeaderWidth.Locate(edges, new[] { leader }, callout, 1, 0, 300, 1500, 150);
Expect("leader tip on beam edge", NearTip(crossEdges, Stroke(0,-1400,0,-100)), WidthStatus.Measured, 200);
Expect("short leader gap with crossing beam", NearTip(crossEdges, Stroke(0,-1400,0,-140)), WidthStatus.Measured, 200);
var offCenter = NearTip(crossEdges, Stroke(0,-1400,0,-80));
Expect("leader inside the beam", offCenter, WidthStatus.Measured, 200);
if (Math.Abs(offCenter.Y) > 0.01) throw new Exception("span tracing should start at the beam centerline");
Expect("leader gap beyond reach", NearTip(crossEdges, Stroke(0,-1400,0,-280)), WidthStatus.NoPair);
Expect("leader points away from nearby pair",
    LeaderWidth.AtTip(Horizontal(-100,100), Horizontal(-100,100), 0,-140,1,0,0,-1,1500,150), WidthStatus.NoPair);
Expect("shared boundary at leader tip is ambiguous",
    NearTip(Horizontal(-300,-100,100), Stroke(0,-1400,0,-100)), WidthStatus.Ambiguous);
var vertical = new[] { new BeamEdge(-100,-1400,-100,1200), new BeamEdge(100,-1400,100,1200) };
Expect("leader terminal direction recovers a beam across the text direction",
    LeaderWidth.AtTip(vertical, Array.Empty<BeamEdge>(), -130,0,1,0,1,0,1500,150), WidthStatus.Measured, 200);
Expect("bent leader uses original terminal anchor",
    LeaderWidth.Locate(Horizontal(-100,100),new[]{Stroke(0,0,0,-500,800,-500,800,-1000)},
        new AnnotationBox(850,-900,1500,-600),1,0,300,1500),WidthStatus.Measured,200);
Expect("bent leader must not create a virtual diagonal",
    LeaderWidth.Locate(Horizontal(-100,100),new[]{Stroke(0,0,1000,0,1000,-1400,0,-1400)},
        new AnnotationBox(-30,-800,30,-600),1,0,300,1500),WidthStatus.NoPair);
Expect("no beam geometry never fabricates a result",Leader(new List<BeamEdge>(),Stroke(0,0,0,-1400)),WidthStatus.NoPair);
Expect("nearby single edge never fabricates a result",Leader(Horizontal(100),Stroke(0,0,0,-1400)),WidthStatus.NoPair);
Expect("real width mismatch remains measurable",Leader(Horizontal(-150,150),Stroke(0,0,0,-1400)),WidthStatus.Measured,300);
Expect("native LEADER first vertex is the fixed anchor",
    LeaderWidth.Locate(Horizontal(-100,100,-1500,-1300),new[]{new BeamLeaderPath(Stroke(0,0,0,-1400).Segments,true)},
        callout,1,0,300,1500),WidthStatus.Measured,200);
Expect("native leader permits text perpendicular to target beam",
    LeaderWidth.Locate(new[]{new BeamEdge(-100,-1000,-100,1000),new BeamEdge(100,-1000,100,1000)},
        new[]{new BeamLeaderPath(Stroke(0,0,1400,0).Segments,true)},
        new AnnotationBox(600,50,900,350),1,0,300,1500),WidthStatus.Measured,200);
double obliqueU=0.5,obliqueV=Math.Sqrt(3)/2;
var obliqueBox=AnnotationBox.FromCorners(new[]{0.0,0.0,1800*obliqueU,1800*obliqueV,
    1800*obliqueU-300*obliqueV,1800*obliqueV+300*obliqueU,-300*obliqueV,300*obliqueU});
var obliqueEdges=new[]{
    new BeamEdge(600-100*obliqueV-3000*obliqueU,400+100*obliqueU-3000*obliqueV,600-100*obliqueV+3000*obliqueU,400+100*obliqueU+3000*obliqueV),
    new BeamEdge(600+100*obliqueV-3000*obliqueU,400-100*obliqueU-3000*obliqueV,600+100*obliqueV+3000*obliqueU,400-100*obliqueU+3000*obliqueV)};
var obliqueLeader=new[]{Stroke(600,400,300,700)};
Expect("inflated axis-aligned text box reproduces lost oblique leader",
    LeaderWidth.Locate(obliqueEdges,obliqueLeader,new AnnotationBox(-300*obliqueV,0,900,1800*obliqueV+150),obliqueU,obliqueV,300,1500),WidthStatus.NoPair);
Expect("actual rotated text outline preserves oblique leader anchor",
    LeaderWidth.Locate(obliqueEdges,obliqueLeader,obliqueBox,obliqueU,obliqueV,300,1500),WidthStatus.Measured,200);
if(obliqueBox.Distance(300,700)!=0 || obliqueBox.Distance(600,400)<=240 || obliqueBox.Distance(new BeamEdge(600,400,300,700))!=0)
    throw new Exception("rotated text outline point and segment distances");
checks++;
var clockwiseBox=AnnotationBox.FromCorners(new[]{0.0,0.0,0,300,1800,300,1800,0});
if(clockwiseBox.Distance(900,150)!=0 || Math.Abs(clockwiseBox.Distance(-100,150)-100)>1e-8 ||
   clockwiseBox.Distance(new BeamEdge(-100,150,1900,150))!=0)
    throw new Exception("mirrored/clockwise text outline must retain inside and crossing detection");
checks++;

using var leaderFixture=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","beam-leaders.json")));
foreach(var label in leaderFixture.RootElement.EnumerateArray())
{
    var edges=label.GetProperty("Edges").EnumerateArray().Select(e=>new BeamEdge(e[0].GetDouble(),e[1].GetDouble(),e[2].GetDouble(),e[3].GetDouble())).ToList();
    var leaders=label.GetProperty("Leaders").EnumerateArray().Select(e=>Stroke(e[0].GetDouble(),e[1].GetDouble(),e[2].GetDouble(),e[3].GetDouble())).ToList();
    double rotation=label.GetProperty("Rotation").GetDouble(), height=label.GetProperty("Height").GetDouble();
    double ux=Math.Cos(rotation),uy=Math.Sin(rotation),width=label.GetProperty("ExpectedWidth").GetDouble();
    foreach(double textWidth in new[]{0.0,1800.0,2700.0})
        foreach(double textHeight in new[]{0.0,0.7*height,height})
        {
            double[] xs={0,ux*textWidth,-uy*textHeight,ux*textWidth-uy*textHeight};
            double[] ys={0,uy*textWidth,ux*textHeight,uy*textWidth+ux*textHeight};
            var box=new AnnotationBox(xs.Min(),ys.Min(),xs.Max(),ys.Max());
            Expect($"DWG leader {label.GetProperty("Text").GetString()} box {textWidth}/{textHeight}",
                LeaderWidth.Locate(edges,leaders,box,ux,uy,height,1500),WidthStatus.Measured,width);
            Expect($"DWG missing leader {label.GetProperty("Text").GetString()}",
                LeaderWidth.Locate(edges,Array.Empty<BeamLeaderPath>(),box,ux,uy,height,1500),WidthStatus.NoPair);
        }
    // Uniform scale and mirror apply to geometry and text together.
    foreach(double scale in new[]{0.1,10.0})
        foreach(double mirror in new[]{-1.0,1.0})
        {
            BeamEdge Transform(BeamEdge e)=>new BeamEdge(e.X*scale*mirror,e.Y*scale,
                (e.X+e.U*e.Length)*scale*mirror,(e.Y+e.V*e.Length)*scale);
            Expect($"DWG scaled/mirrored {label.GetProperty("Text").GetString()} {scale}/{mirror}",
                LeaderWidth.Locate(edges.Select(Transform).ToList(),leaders.Select(p=>new BeamLeaderPath(p.Segments.Select(Transform))).ToList(),
                    new AnnotationBox(0,0,0,0),ux*mirror,uy,height*scale,1500*scale),WidthStatus.Measured,width*scale);
        }
    var anchor=LeaderWidth.Locate(edges,leaders,new AnnotationBox(0,0,0,0),ux,uy,height,1500);
    var trace=SpanWidth.Trace(edges,Array.Empty<BeamSupport>(),anchor,1500,0.1);
    if(trace.Spans.Count!=1 || trace.Spans[0].HasGap || trace.Spans[0].Samples.Any(r=>Math.Abs(r.Width-200)>0.01))
        throw new Exception($"DWG {label.GetProperty("Text").GetString()} must validate its entire supported span at width 200");
    checks++;
}
checks += SpanChecks.Run();
checks += LeaderRepairChecks.Run();
checks += BeamWidthDeskChecks.Run();
checks += NestedLayerChecks.Run();
checks += TypcMenuChecks.Run();
Console.WriteLine($"PASS: {checks} checks (DWG geometry, leaders, spans, local overrides, nested layers and text outlines).");
