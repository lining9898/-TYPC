using System;
using System.Collections.Generic;
using System.Linq;
using P=System.Drawing.PointF;

namespace CadDrawingNumber;

internal sealed class StairMark
{
    internal P[] Points=Array.Empty<P>();
    internal string Text="",Layer="";
    internal double Radius,Height;
    internal short Color;
    internal int View;
    internal bool Closed,PreviewOnly,Centered;
    internal double MaxWidth;
    internal StairBar? Bar;
}
internal sealed partial class StairSheet
{
    internal readonly List<(string key,P at,bool flip,List<StairMark> geometry)> Inserts=new();
    readonly StairSpec s;
    internal readonly List<StairMark> Marks=new();
    double x,y;
    int view;
    readonly double h,dh,layoutDim;
    internal double SheetWidth,SheetHeight,SheetBottom;
    internal double DimensionScale=>s.DimensionScale;
    internal double DimensionText=>s.字高;
    const string Body="楼梯_楼梯主体",Parts="构件_预埋件",Note="构件_文字",Table="构件_图表",Bars="楼梯_加强筋";
    internal StairSheet(StairSpec spec,int page=3){
        s=spec;
        foreach(var bar in s.Bars.Where(b=>b.Regular&&b.Layout.PerLayer==0))StairSpacing.Calculate(s,bar);
        h=s.字高*s.比例;dh=s.字高*s.DimensionScale;layoutDim=page==2?h:dh;
        if(page==2){
            Side(0,SectionHeight+s.t2,true,false);
            Sections(0,5*h);
            return;
        }
        if(page==4){Schedule();return;}
        if(page==-1){Plan(0,0,false,true,true);return;}
        if(page<3){
            Plan(0,s.H+s.t2+12*h+Far,false,page==1);
            Side(0,s.t2,false,page==1);
            if(page==0){
                End(s.L+12*h,s.H+s.t2+12*h+Far,true);
                End(s.L+12*h,s.H/2,false);
            }
        }else Layout();
    }
    P Pt(double a,double b)=>new((float)(a+x),(float)(b+y));
    void Path(string layer,short color,bool closed,params (double x,double y)[] pts)=>
        Marks.Add(new StairMark{Points=pts.Select(p=>Pt(p.x,p.y)).ToArray(),Layer=layer,Color=color,Closed=closed});
    void Line(double a,double b,double c,double d,short color=7,string layer=Body)=>Path(layer,color,false,(a,b),(c,d));
    void Box(double a,double b,double w,double d,string layer=Body,short color=7)=>Path(layer,color,true,(a,b),(a+w,b),(a+w,b+d),(a,b+d));
    void Circle(double a,double b,double r,string layer=Parts,short color=4)=>Marks.Add(new StairMark{Points=new[]{Pt(a,b)},Radius=r,Layer=layer,Color=color});
    void BarSection(double a,double b,double diameter,string layer,short color)=>
        Marks.Add(new StairMark{Points=new[]{Pt(a,b)},Radius=diameter/2,Layer=layer,Color=color,Closed=true});
    void Label(double a,double b,string text,short color=2,double size=1){
        if(!string.IsNullOrEmpty(text))Marks.Add(new StairMark{Points=new[]{Pt(a,b)},Text=text,Height=h*size,Color=color,Layer=Note});
    }
    void Dim(double a,double b,double c,double d,double offset){
        if(a==c&&b==d)return;
        bool v=a==c;
        Marks.Add(new StairMark{Points=new[]{Pt(a,b),Pt(c,d),Pt(c+(v?offset:0),d+(v?0:offset))},View=view,Layer="PUB_DIM",Color=4,Height=dh});
    }
    // Paper-space offsets shared by native dimensions and Tianzheng chains.
    double Near=>Math.Max(10*s.DimensionScale,3.2*dh);
    double Far=>Near+Math.Max(8*s.DimensionScale,2.4*dh);
    const string Steps="楼梯_踏步数表达",Headings="楼梯_视图标题";
    void Center(double a,double b,string text,double width,short color=2,double size=1,string layer=Note){
        if(!string.IsNullOrWhiteSpace(text))Marks.Add(new StairMark{Points=new[]{Pt(a,b)},Text=text,
            Height=h*size,Color=color,Layer=layer,Centered=true,MaxWidth=width});
    }
    void Caption(double width,double level,string text){
        var title=(s.显示编号?s.编号+"  ":"")+text;
        double line=Math.Min(width,title.Sum(c=>c<128?.67:1)*1.05*h+h);
        Center(width/2,level,title,line,2,1.05,Headings);
        Line((width-line)/2,level-.9*h,(width+line)/2,level-.9*h,2,Headings);
    }
    void Span(double[] points,double level,double offset,bool vertical=false){
        var cuts=points.Distinct().OrderBy(n=>n).ToArray();
        for(int i=1;i<cuts.Length;i++){
            if(vertical)Dim(level,cuts[i-1],level,cuts[i],offset);
            else Dim(cuts[i-1],level,cuts[i],level,offset);
        }
    }
    void ElevationDimensions(bool bars){
        // Keep the rebar elevation free of repeated template measurements.
        if(bars){
            Dim(0,s.H-s.t1,0,s.H,-Near);
            Dim(s.L,-s.t2,s.L,0,Near);
            return;
        }
        Dim(0,s.H-s.t1,0,s.H,-Near);
        Dim(0,-s.t2,0,s.H,-Far);
        var levels=new List<double>{-s.t2,0,s.H};
        if(s.逐级标注){
            for(int i=1;i<s.N;i++)levels.Add(s.Level(i));
        }else{
            if(Math.Abs(s.hw-s.Rise)>1e-6)levels.Add(s.Level(1));
            if(Math.Abs(s.hs-s.Rise)>1e-6)levels.Add(s.Level(s.N-1));
        }
        Span(levels.ToArray(),s.L,Near,true);
        if(s.逐级标注)Dim(s.b1,s.H,s.b1+s.b,s.H,Near);
        else{
            double cx=s.b1+(s.L-s.b1)*.63,width=(s.L-s.b1)*.62;
            int n=s.N-(levels.Count-3);
            string Repeat(int count,double pitch,string unit){
                string total=Millimetres(count*pitch);
                return Math.Abs(pitch-Math.Round(pitch))<1e-7
                    ?$"{count}×{Millimetres(pitch)} = {total}"
                    :$"{total} 均分{count}{unit}（约{Millimetres(pitch)}/{unit}）";
            }
            Center(cx,s.H-h,"踏宽  "+Repeat(s.N-1,s.b,"步"),width,7,.86,Steps);
            Center(cx,s.H-2.8*h,(n==s.N?"步高  ":"等高段  ")+Repeat(n,s.Rise,"级"),width,7,.86,Steps);
        }
    }
    bool Symbol(StairPart part,bool plan,double px,double py,bool flip=false){
        var model=part.Model;
        string key=(model?.Kind??part.代号)+(plan?"-PM":"-LM");
        List<StairMark> items;
        if(model!=null)items=model.Shape(plan);
        else if(!StairSymbols.Items.TryGetValue(key,out items!))return false;
        Inserts.Add((key,Pt(px,py),flip,items));
        foreach(var m in items)Marks.Add(new StairMark{
            Points=m.Points.Select(p=>Pt(px+p.X,py+(flip?-p.Y:p.Y))).ToArray(),
            PreviewOnly=true,Closed=m.Closed,Radius=m.Radius,Color=4,Layer=Parts});
        return true;
    }
    void Plan(double ox,double oy,bool bottom,bool inserts,bool placement=false){
        view++;x=ox;y=oy;double l=s.L,w=s.B;
        Path(Body,7,true,(0,-s.Left),(s.b1,-s.Left),(s.b1,0),(l,0),(l,w),(s.b1,w),(s.b1,w+s.Right),(0,w+s.Right));
        if(bottom){
            Line(s.X0,0,s.X0,w);Line(s.X1,0,s.X1,w);
            if(s.滴水线)Box(0,s.滴水边距,l,s.滴水宽,"楼梯_滴水线",3);
        }else{
            for(int i=0;i<s.N;i++){
                double a=s.b1+i*s.b;Line(a,0,a,w);
                if(s.防滑槽&&!inserts)for(int k=0;k<s.槽数;k++)Box(a-s.槽边距-k*s.槽距-s.槽宽/2,20,s.槽宽,w-40,"楼梯_防滑槽",8);
                if((!inserts||placement)&&i<s.N-1)Center(a+s.b*.42,w*.36,(s.N-1-i).ToString("00"),s.b*.6,6,.72,Steps);
            }
            Line(l*.76,w/2,l*.24,w/2,2,Note);
            Path(Note,2,false,(l*.24+h,w/2+h),(l*.24,w/2),(l*.24+h,w/2-h));
            Center(l*.5+s.b*.4,w/2+h,"上",1.5*h,2,.9,Steps);
        }
        if(s.销键孔)foreach(bool top in new[]{true,false}){
            double a=top?s.J1:l-s.J2;
            foreach(double b in top?new[]{s.E1-s.Left,w+s.Right-s.E2}:new[]{s.E3,w-s.E4}){
                Circle(a,b,(top?s.D2:s.D4)/2);
                if(!bottom&&(top?s.S1:s.S2)>0&&(top?s.D1!=s.D2:s.D3!=s.D4))Circle(a,b,(top?s.D1:s.D3)/2);
                Line(a-h,b,a+h,b,4,Parts);Line(a,b-h,a,b+h,4,Parts);
            }
        }
        var occupied=new List<(double cx,double cy,double halfWidth,double halfHeight)>();
        if(inserts&&!placement){
            occupied.Add((l/2,w/2+h*.6,l*.27,1.1*h));
            foreach(var point in s.Locations()){
                var model=point.part.Model;
                double extent=Math.Max(.65*h,(model==null?0:Math.Max(model.Diameter,model.Width))/2);
                occupied.Add((point.x,point.y,extent,extent));
            }
        }
        if(inserts)foreach(var item in s.Locations()){
            if(!Symbol(item.part,item.part.Model==null||item.part.位置=="踏面",item.x,item.y,item.part.Model==null?item.y==0:item.y==0&&item.part.位置!="踏面"))Circle(item.x,item.y,h*.48);
            if(placement){
                Label(item.x+h*.5,item.y+h*.45,item.part.代号+" "+item.part.Model?.Designation,3,.8);
                continue;
            }
            double py=item.y+h*1.45;
            if(item.y==w)py=w+Math.Max(3*h,(item.part.Model?.Diameter??0)*3);
            if(item.y==0)py=-1.5*h;
            string text=s.附件表?item.part.代号:item.part.代号+" "+item.part.Model?.Designation;
            double width=Math.Min(s.附件表?s.b*.75:s.b*1.3,(.6+text.Length*.79)*h);
            double tx=item.x,ty=py,best=double.MaxValue;
            for(int k=0;k<=12;k++)foreach(int sign in new[]{1,-1}){
                double cx=item.x+(k%2==1?-1:1)*((k+1)/2)*(width+.4*h);
                if(cx<width/2||cx>l-width/2)continue;
                for(int row=0;row<4;row++){
                    double cy=item.y+sign*(Math.Abs(item.y-py)+row*1.55*h);
                    if(cy< -s.Left-Near+1.2*h||cy>w+s.Right+4.5*h)continue;
                    double score=Math.Abs(cx-item.x)+Math.Abs(cy-py);
                    if(score>=best)continue;
                    foreach(var box in occupied)
                        if(Math.Abs(cx-box.cx)<width*.5+box.halfWidth+.15*h&&Math.Abs(cy-box.cy)<.7*h+box.halfHeight)
                            score+=100*h;
                    if(score<best){best=score;tx=cx;ty=cy;}
                }
            }
            occupied.Add((tx,ty,width/2,.65*h));
            if(tx!=item.x||Math.Abs(ty-py)>.1*h)
                Line(item.x,item.y,tx,ty-Math.Sign(ty-item.y)*.65*h,3,"楼梯_埋件引线");
            Center(tx,ty,text,width,3,.8);
        }
        if(placement){
            Label(0,w+s.Right+h,(s.显示编号?s.编号+"  ":"")+"吊筋及预埋件定位图");
            return;
        }
        var cuts=bottom?new List<double>{0,s.X0,s.X1,l}:new List<double>{0,s.b1,l-s.b2,l};
        if(!bottom&&!inserts&&s.逐级标注)for(int i=1;i<s.N-1;i++)cuts.Add(s.b1+i*s.b);
        if(inserts)cuts=new[]{0d,l}.Concat(s.Locations().Select(z=>z.x)).Distinct().ToList();
        Span(cuts.ToArray(),-s.Left,-Near);
        if(cuts.Distinct().Count()>2)Dim(0,-s.Left,l,-s.Left,-Far);
        bool holes=s.销键孔&&!bottom&&!inserts;
        if(holes){
            Span(new[]{0,s.E3,w-s.E4,w},l,Near,true);
            Span(new[]{-s.Left,s.E1-s.Left,w+s.Right-s.E2,w+s.Right},0,-Near,true);
        }
        if(inserts){
            var ordinate=s.Locations().Select(z=>z.y).Concat(new[]{0d,w}).Distinct().ToArray();
            Span(ordinate,l,Near,true);
            if(ordinate.Length>2)Dim(l,0,l,w,Far);
        }else Dim(l,0,l,w,holes?Far:Near);
        if(!bottom&&!inserts&&s.Left+s.Right>0)Dim(0,-s.Left,0,w+s.Right,-(holes?Far:Near));
        Caption(l,-s.Left-Far-2.35*h,bottom?"底面图":inserts?"吊筋及预埋件定位图":"平面图");
    }
    // Offset adjacent straight runs to their common miter and cap both free ends.
    void BarOutline(string layer,short color,double diameter,params (double x,double y)[] axis){
        var pts=axis.Where((p,i)=>i==0||p!=axis[i-1]).ToArray();
        if(pts.Length<2)return;
        var normals=pts.Zip(pts.Skip(1),(p,q)=>{
            double dx=q.x-p.x,dy=q.y-p.y,len=Math.Sqrt(dx*dx+dy*dy);
            return (x:-dy/len,y:dx/len);
        }).ToArray();
        var outline=new (double x,double y)[2*pts.Length];
        for(int i=0;i<pts.Length;i++){
            var a=normals[Math.Max(0,i-1)];var b=normals[Math.Min(i,normals.Length-1)];
            double factor=diameter/2/(1+a.x*b.x+a.y*b.y);
            double dx=(a.x+b.x)*factor,dy=(a.y+b.y)*factor;
            outline[i]=(pts[i].x+dx,pts[i].y+dy);
            outline[outline.Length-1-i]=(pts[i].x-dx,pts[i].y-dy);
        }
        Path(layer,color,true,outline);
    }
    void Side(double ox,double oy,bool bars,bool inserts){
        view++;x=ox;y=oy;Path(Body,7,true,s.Profile().ToArray());
        ElevationDimensions(bars);
        if(!bars)Label(0,s.H+h,"▽ "+Millimetres(s.标高+s.H));
        if(!bars)Label(s.L-s.b2, h,"▽ "+Millimetres(s.标高));
        if(inserts)foreach(var m in s.Locations().GroupBy(q=>new{q.x,q.part.代号,q.part.H1,q.part.位置,q.part.立面偏移}).Select(g=>g.First())){
            var p=m.part;double z=s.Level(s.N-p.踏步);
            if(Symbol(p,p.Model!=null&&p.位置!="踏面",m.x,z+(p.位置=="踏面"?0:-p.H1)+p.立面偏移))continue;
            z+=p.立面偏移;
            if(p.位置=="踏面")Line(m.x,z,m.x,z-h*1.5,4,Parts);
            else Circle(m.x,z-p.H1,h*.48);
        }
        if(bars){
            int k=0;
            var leaders=new List<(StairBar bar,double px,double py,bool above)>();
            foreach(var r in s.Bars){
                int first=Marks.Count;
                double c=s.保护层+r.直径/2;
                bool upper=StairSpec.IsUpper(r);
                string layer=r.部位=="上部纵筋"||r.部位=="下部纵筋"||r.部位=="分布筋"?"楼梯_"+r.部位:Bars;
                if(r.局部定位!="未定位"){
                    var axes=s.LocalAxes(r);
                    foreach(var axis in axes.GroupBy(v=>(v[0].X,v[0].Z)).Select(g=>g.First())){
                        if(r.局部定位=="吊点横筋")BarSection(axis[0].X,axis[0].Z,r.直径,Bars,6);
                        else if(r.局部定位=="销键回弯")
                            BarOutline(Bars,6,r.直径,(axis.Min(p=>p.X),axis[0].Z),(axis.Max(p=>p.X),axis[0].Z));
                        else BarOutline(Bars,6,r.直径,axis.Select(p=>(p.X,p.Z)).ToArray());
                    }
                }else if(r.部位.Contains("分布")){
                    foreach(var p in s.DistributionPoints(r))BarSection(p.x,p.z,r.直径,layer,3);
                }else if(r.部位.Contains("顶部")||r.部位.Contains("底部")){
                    double a=r.部位.Contains("顶部")?0:s.L-s.b2,b=a==0?s.H:0,w=a==0?s.b1:s.b2,t=a==0?s.t1:s.t2;
                    if(r.长度方式=="双钩箍筋")BarOutline(layer,3,r.直径,s.HoopAxis(r));
                    else if(r.部位.Contains("箍")){
                        foreach(double inset in new[]{s.保护层,s.保护层+r.直径})
                            Box(a+inset,b-t+inset,w-2*inset,t-2*inset,layer,3);
                    }
                    else{
                        foreach(var p in s.EndPoints(r))BarSection(p.x,p.z,r.直径,layer,1);
                    }
                }else if(r.部位.Contains("吊点")||r.部位.Contains("销键")){
                    var anchors=r.部位.Contains("吊点")?s.Locations().Select(q=>q.x).Distinct():!s.销键孔?Array.Empty<double>():
                        r.销键端=="底端"?new[]{s.L-s.J2}:r.销键端=="顶端"?new[]{s.J1}:new[]{s.J1,s.L-s.J2};
                    foreach(double a in anchors){
                        double b=a<s.b1?s.H:a>s.L-s.b2?0:s.Level(1+(int)((a-s.b1)/s.b));
                        if(r.Shape=="直筋"){
                            BarSection(a,b-c,r.直径,Bars,6);
                            continue;
                        }
                        double halfSpan=Math.Max(s.b*.22,r.直径);
                        BarOutline(Bars,6,r.直径,(a-halfSpan,b-c),(a-halfSpan,b-2*c),(a+halfSpan,b-2*c),(a+halfSpan,b-c));
                    }
                }else{
                    BarOutline(layer,upper?(short)1:(short)3,r.直径,s.RunAxis(r));
                }
                if(first<Marks.Count&&s.显示编号)LeaderTarget(leaders,r,first);
                double lx=s.L+Near+4*h,ly=s.H-2.35*h*k++;
                if(s.显示编号)Bubble(lx,ly+.32*h,r.编号);
                Label(lx+1.6*h,ly,r.部位,7,.82);
                Label(lx+6*h,ly,r.Callout,3,.82);
                Tag(first,r);
            }
            Leaders(leaders);
            CutMarks();
        }
        if(!bars)Center(s.L*.25,-s.t2+2.2*h,$"{s.N} 级    板厚 {Millimetres(s.t)}",s.L*.38,7,.85,Steps);
        Caption(s.L,-s.t2-(bars&&s.显示编号?8:3)*h,bars?"配筋示意":inserts?"埋件侧视":"侧立面");
    }
    void End(double ox,double oy,bool top){
        view++;x=ox;y=oy;double w=s.B+(top?s.Left+s.Right:0),t=top?s.t1:s.t2;
        Box(0,0,w,t);Dim(0,t,w,t,Near);Dim(w,0,w,t,Near);
        if(s.销键孔){
            double b=(top?s.D2:s.D4)/2,d=top?s.S1:s.S2,a=d>0?(top?s.D1:s.D3)/2:b;
            foreach(double p in top?new[]{s.E1,w-s.E2}:new[]{s.E3,w-s.E4})
                foreach(int i in new[]{-1,1}){
                    if(a==b)Line(p+i*b,t,p+i*b,0,4,Parts);
                    else Path(Parts,4,false,(p+i*a,t),(p+i*a,t-d),(p+i*b,t-d),(p+i*b,0));
                }
        }
        Caption(w,-2.6*h,top?"顶端模板":"底端模板");
    }
    void DrawNotes((string text,int indent)[] lines){
        if(lines.Length==0)return;
        const string layer=StairNotes.Layer;
        y-=1.4*h;
        double height=(4.5+1.85*lines.Length)*h;
        Box(0,-height,70*h,height,layer,8);
        void Write(double left,double baseline,string text,short color,double size){
            if(text.Length==0)return;
            Marks.Add(new StairMark{Layer=layer,Text=text,Height=h*size,Color=color,
                Points=new[]{Pt(left*h,-baseline*h)},MaxWidth=(68.5-left)*h});
        }
        Write(1.35,2.1,"说明",2,1.14);
        Line(5*h,-1.65*h,68.5*h,-1.65*h,8,layer);
        for(int i=0;i<lines.Length;i++)Write(1.35+lines[i].indent,4.25+1.85*i,lines[i].text,7,1);
        y-=height;
    }
    void Layout(){
        var notesText=StairNotes.Lines(s).ToArray();
        double pad=Math.Max(0,dh-h);
        double gap=(s.列距+18)*s.比例+6*h+10*pad,row=(s.行距+12)*s.比例+6*h+8*pad,
            col=Math.Max(s.L+gap,34*h),high=Math.Max(Math.Max(s.H+s.t2+row,(s.Bars.Count*2.35+10)*h),s.B+s.Left+s.Right+s.t1+s.t2+32*h),
            low=Math.Max(s.B+s.Right+s.Left+row,30*h),w=Math.Max(841*s.比例,2*col+108*h),ht=Math.Max(Math.Max(594*s.比例,high+low+Math.Max(low,s.t1+s.t2+18*h)+22*h),(50+5*s.Bars.Count+2*s.Parts.Count+2*s.Locations().Count())*h);
        w=Math.Max(w+6*pad,SectionWidth+85*h);
        ht+=12*pad+SectionHeight+8*h;
        // Leave room for the actual note lines below the tables, including in split layouts.
        double tableRows=(s.信息表?9:0)+(s.附件表?4+s.Parts.Count+s.Locations().Count():0);
        double tableHeight=tableRows*2+(s.钢筋表?8.3+5*s.Bars.Count:0)+10;
        if(notesText.Length>0)ht=Math.Max(ht,(tableHeight+18+1.85*notesText.Length)*h);
        double shift=s.分图?-(ht+row):0;
        SheetWidth=w;SheetHeight=ht;SheetBottom=shift;
        void Frame(double off,string name){
            x=0;y=off;
            if(s.图框){Box(0,0,w,ht,"构件_图框");Box(h,h,w-2*h,ht-2*h,"构件_图框");}
            Label(3*h,3*h,s.图号+"   "+s.图名+"   "+name+"   1:"+s.比例+"    mm    深化草图 · 待复核",2,1.25);
        }
        Frame(0,s.分图?"模板图":"");
        if(s.分图)Frame(shift,"配筋图");
        int title=Marks.Count-1;
        double extraX=Math.Max(0,w-2*col-108*h)/3,extraY=Math.Max(0,ht-SectionHeight-8*h-low-s.H-s.t2-s.B-s.Left-s.Right-36*h)/4;
        double a=8*h+4*pad+extraX,b=a+col+4*h+extraX,top=ht-low-extraY,baseY=top-14*h-8*pad-s.Left-s.H-extraY;
        double base2=baseY-s.t2-14*h-4*pad-s.B-s.Right-extraY;
        Plan(a,top,false,false);Plan(b,top,true,false);
        Side(a,baseY,false,!s.分图);
        Side(b,shift+baseY,true,false);
        End(a,base2+s.B-s.t1,true);End(a,base2,false);
        Sections(a,shift+10*h);
        Plan(b,base2,false,true);
        if(s.分图){
            Side(a,shift+baseY,false,true);
        }
        x=w-75*h;y=shift+ht-5*h;
        void Row(params string[] cells){
            double width=70*h,step=width/cells.Length;
            Box(0,-2*h,width,2*h,Table,8);
            for(int i=0;i<cells.Length;i++){
                if(i!=0)Line(i*step,0,i*step,-2*h,8,Table);
                Label(i*step+.35*h,-1.48*h,cells[i],7,Math.Min(.85,step/h/Math.Max(1,cells[i].Length+1)));
            }
            y-=2*h;
        }
        if(s.信息表){
            Row("构件信息表",s.编号,s.混凝土);
            Row("长×宽×板厚",Millimetres(s.L)+"×"+Millimetres(s.B)+"×"+Millimetres(s.t));
            Row("毛体积 m³",s.Volume().ToString("0.000"),"砼毛重 t",(s.Volume()*s.砼密度/1000).ToString("0.000"));
            Row("保护层 "+Millimetres(s.保护层),"首高 "+Millimetres(s.hs),"尾高 "+Millimetres(s.hw));
            if(s.销键孔){Row("顶孔 Φ"+s.D1+"/"+s.D2,"深 "+Millimetres(s.S1),"J/E "+Millimetres(s.J1)+"/"+Millimetres(s.E1)+"/"+Millimetres(s.E2));Row("底孔 Φ"+s.D3+"/"+s.D4,"深 "+Millimetres(s.S2),"J/E "+Millimetres(s.J2)+"/"+Millimetres(s.E3)+"/"+Millimetres(s.E4));}
            if(s.防滑槽)Row("防滑槽 "+s.槽数+" 道","宽×深 "+Millimetres(s.槽宽)+"×"+Millimetres(s.槽深),"间距 "+Millimetres(s.槽距));
            if(s.滴水线)Row("滴水线","宽×深 "+Millimetres(s.滴水宽)+"×"+Millimetres(s.滴水深),"边距 "+Millimetres(s.滴水边距));
            y-=h;
        }
        if(s.附件表){
            Row("附件清单","名称","规格","数量");
            foreach(var g in s.Locations().GroupBy(q=>new{q.part.代号,q.part.名称,q.part.规格}))Row(g.Key.代号,g.Key.名称,g.Key.规格,g.Count().ToString());
            if(s.Parts.Count==0)Row("预埋件待输入");
            else {Row("代号","距顶端 X","距左边 Y","位置 / 下距");foreach(var q in s.Locations())Row(q.part.代号,Millimetres(q.x),Millimetres(q.y),q.part.位置+(q.part.位置=="踏面"?"":"/"+Millimetres(q.part.H1)));}
            y-=h;
        }
        if(s.钢筋表){
            Schedule();
            bool ok=s.Bars.Count>0&&s.Bars.All(r=>r.单长>0);
            Row("总长 m",ok?s.Bars.Sum(r=>r.总长米).ToString("0.####"):"待核","钢筋合计 kg",ok?s.Bars.Sum(r=>r.Kg(s.钢密度)).ToString("0.000"):"待补加工数据");
            Row("砼毛重加钢筋 t（未计附件）",ok?((s.Volume()*s.砼密度+s.Bars.Sum(r=>r.Kg(s.钢密度)))/1000).ToString("0.000"):"待核");
        }
        var notes=s.Review().ToArray();
        if(notes.Length>0){
            var missing=s.Bars.Where(r=>!r.Regular&&r.局部定位=="未定位").Select(r=>r.编号).ToArray();
            string summary=missing.Length>0?string.Join("、",missing)+" 号筋仅计入料表，定位待核":
                string.Join("  ",notes.Select(t=>t.Split('（','，','。')[0]).Take(3));
            Row("待复核 "+notes.Length+" 项    "+summary);
            foreach(var note in notes.Where(n=>n.Contains("对照 ")).Take(3))Row(note);
        }
        Row("示意图，非加工依据。毛量未扣孔槽，钢筋弯钩、弯曲调整及吊点须复核。");
        DrawNotes(notesText);
        double next=shift-row;
        void Place(Func<double,double> draw){
            int first=Marks.Count,inserts=Inserts.Count;
            double after=draw(next);
            if(first==Marks.Count)return;
            if(!FitDetailGroup(first,inserts,w,ht,shift)){
                double left=Marks.Skip(first).Min(m=>m.Points.Min(p=>p.X)-m.Radius);
                double dx=4*h-left;
                MoveGroup(first,inserts,dx,0);
                next=Math.Min(after,Marks.Skip(first).Min(m=>m.Points.Min(p=>p.Y)-m.Radius))-4*h;
            }
        }
        if(s.钢筋表&&s.加强筋详图){Place(PositionDetails);Place(ReinforcementDetails);}
        if(s.埋件详图)Place(p=>{Details(p);return p;});
        // Enclose overflow rows without changing the user's insertion point, or
        // disturbing the gap between the two frames of a split drawing.
        double lowEdge=Marks.Skip(title+1).Min(m=>m.Points.Min(p=>p.Y)-m.Radius);
        double add=Math.Max(0,shift+7*h-lowEdge);
        double right=Marks.Skip(title+1).Max(m=>m.Points.Max(p=>p.X)+m.Radius);
        double widen=Math.Max(0,right+3*h-w);
        if(add>0||widen>0){
            if(!s.分图){MoveGroup(title+1,0,0,add);SheetHeight+=add;}
            else{SheetBottom-=add;Marks[title].Points[0].Y-=(float)add;}
            SheetWidth+=widen;
            if(s.图框)for(int j=0;j<title;j++){
                var frame=Marks[j];if(frame.Layer!="构件_图框")continue;
                frame.Points[1].X+=(float)widen;frame.Points[2].X+=(float)widen;
                if(!s.分图){frame.Points[2].Y+=(float)add;frame.Points[3].Y+=(float)add;}
                else if(j>=title-2){frame.Points[0].Y-=(float)add;frame.Points[1].Y-=(float)add;}
            }
        }
    }
    // Pack complete detail groups into free rectangles before growing the frame.
    bool FitDetailGroup(int first,int inserts,double width,double height,double bottom){
        (double l,double r,double b,double t) Bounds(StairMark m){
            if(m.Centered){
                var center=m.Points[0];
                return (center.X-m.MaxWidth/2,center.X+m.MaxWidth/2,center.Y-m.Height*.7,center.Y+m.Height*.7);
            }
            double pad=m.Layer=="PUB_DIM"?1.6*dh:m.Radius;
            return (m.Points.Min(p=>p.X)-pad,m.Points.Max(p=>p.X)+pad+m.Text.Length*m.Height,
                m.Points.Min(p=>p.Y)-pad,m.Points.Max(p=>p.Y)+pad+1.2*m.Height);
        }
        var box=Marks.Skip(first).Select(Bounds).ToArray();
        double left=box.Min(b=>b.l),low=box.Min(b=>b.b),w=box.Max(b=>b.r)-left,t=box.Max(b=>b.t)-low;
        double limit=width-3*h-w,ceiling=bottom+height-3*h;
        if(limit<3*h||t>height-10*h)return false;
        var used=Marks.Take(first).Where(m=>m.Layer!="构件_图框").Select(Bounds)
            .Where(b=>b.t>=bottom&&b.b<=ceiling).OrderBy(b=>b.b).ToArray();
        double bestX=0,bestY=double.PositiveInfinity;
        // A small fixed set of columns keeps placement bounded on dense drawings.
        for(int col=0;col<=24;col++){
            double px=3*h+(limit-3*h)*col/24,py=bottom+7*h;
            foreach(var b in used){
                if(b.b>=py+t+1.5*h)break;
                if(b.r+1.5*h>px&&b.l<px+w+1.5*h)py=Math.Max(py,b.t+1.5*h);
            }
            if(py<bestY&&py+t<=ceiling){bestX=px;bestY=py;}
        }
        if(double.IsInfinity(bestY))return false;
        MoveGroup(first,inserts,bestX-left,bestY-low);
        return true;
    }
    void MoveGroup(int first,int inserts,double dx,double dy){
        P Move(P p)=>new((float)(p.X+dx),(float)(p.Y+dy));
        for(int i=first;i<Marks.Count;i++)Marks[i].Points=Marks[i].Points.Select(Move).ToArray();
        for(int i=inserts;i<Inserts.Count;i++){
            var item=Inserts[i];item.at=Move(item.at);Inserts[i]=item;
        }
    }
    internal static string Millimetres(double mm)=>Math.Round(mm,MidpointRounding.AwayFromZero).ToString("0");
    void Schedule(){
        double[] widths={3.5,6,6.5,3.5,3,4.5,21,7,7,8};
        void Grid(double height,params string[] cells){
            Box(0,-height*h,70*h,height*h,Table,8);
            double left=0;
            for(int i=0;i<cells.Length;i++){
                if(i>0)Line(left*h,0,left*h,-height*h,8,Table);
                string text=cells[i];
                double size=Math.Min(.88,(widths[i]-.6)/Math.Max(1,text.Length));
                Label((left+.34)*h,-(height+size)*h/2,text,7,size);
                left+=widths[i];
            }
        }
        Grid(2.3,"编号","部位","钢筋型号","直径","根数","实距 mm","钢筋形状（分段 mm）","单长 mm","总长 m","重量 kg");
        y-=2.3*h;
        foreach(var r in s.Bars){
            int first=Marks.Count;
            Grid(5,r.编号,r.部位,r.Grade,"Φ"+r.直径,r.根数.ToString(),r.Layout.DrawingPitch,"",
                r.单长>0?Millimetres(r.单长):"待核",r.单长>0?r.总长米.ToString("0.####"):"待核",
                r.单长>0?r.Kg(s.钢密度).ToString("0.000"):"待核");
            if(r.Layout.FirstGap.HasValue){
                void EndPitch(double scale,string text)=>Label(23.1*h,-scale*h,text,4,Math.Min(.68,3.9/text.Length));
                EndPitch(1.25,"首"+Millimetres(r.Layout.FirstGap.Value));EndPitch(4.45,"尾"+Millimetres(r.Layout.LastGap!.Value));
            }
            Sketch(r);Tag(first,r);
            y-=5*h;
        }
        Box(0,-2*h,70*h,2*h,Table,8);
        Label(.4*h,-1.35*h,"形状不按比例。尺寸、间距取整至 mm。总长和重量按计算或输入单长汇总。首、尾为两端实际间距。",7,.8);
        y-=2*h;
    }
    void Sketch(StairBar r){
        var dims=s.NominalSegments(r);
        void Stroke(bool closed,params (double x,double y)[] pts)=>
            Path("构件_钢筋形状",3,closed,pts.Select(p=>((27+p.x)*h,(p.y-5)*h)).ToArray());
        void Text(double a,double b,string text,double width=4.6){
            double size=Math.Min(.8,width/Math.Max(1,text.Length));
            Label((27+a)*h,(b-5)*h,text,4,size);
        }
        void D(int n,double a,double b){
            if(n<dims.Length)Text(a,b,Millimetres(dims[n]));
        }
        if(r.长度方式=="双钩箍筋"){
            var path=s.HoopAxis(r);double minX=path.Min(p=>p.x),minZ=path.Min(p=>p.y);
            double k=Math.Min(11/(path.Max(p=>p.x)-minX),2.35/(path.Max(p=>p.y)-minZ));
            Stroke(false,path.Select(p=>(5+(p.x-minX)*k,1.35+(p.y-minZ)*k)).ToArray());
            D(0,6.5,.32);D(1,1,2.1);Text(13.8,2.2,"钩 "+Millimetres(r.弯脚长),6);Text(13.8,.6,"R"+Millimetres(r.折弯半径));return;
        }
        if(r.长度方式=="纵筋折线"&&r.纵筋端型=="仅顶折弯"){
            Stroke(false,(3,3.4),(10,3.4),(18,1.1));D(0,5,3.65);D(1,12,.55);return;
        }
        switch(r.Shape){
            case "直筋":
                Stroke(false,(3,2.1),(18,2.1));D(0,9,2.55);break;
            case "纵筋折线":
                Stroke(false,(2,3.15),(7,3.15),(14,1.75),(19,1.75));
                D(0,2.5,3.55);D(1,9.5,3.2);D(2,14.5,.55);break;
            case "单折斜筋":
                Stroke(false,(3,3.4),(12,1.6),(18,1.6));D(0,6,3.35);D(1,13,.45);break;
            case "L形":
                Stroke(false,(5.5,3.7),(5.5,1.5),(17,1.5));D(0,.55,2.5);D(1,10,.45);break;
            case "U形":
                Stroke(false,(5.5,3.8),(5.5,1.65),(15.5,1.65),(15.5,3.8));
                D(0,.55,2.4);D(1,9,.45);D(2,15.9,2.4);break;
            case "Z形":
                Stroke(false,(3,3.3),(10,3.3),(10,1.65),(18,1.65));
                D(0,4,3.6);D(1,10.5,2.15);D(2,13,.5);break;
            case "双端斜钩":
                Stroke(false,(2,4.1),(5,3),(12,3),(12,1.55),(15,.6));
                D(0,1,1.9);D(1,6.5,3.4);D(2,12.6,2.2);D(3,15.5,.6);break;
            case "回弯筋":
                var loop=Enumerable.Range(0,21).Select(i=>Math.PI*i/20)
                    .Select(t=>(5-1.1*Math.Sin(t),2.5+1.1*Math.Cos(t)));
                Stroke(false,new[]{(17.0,3.6)}.Concat(loop).Concat(new[]{(17.0,1.4)}).ToArray());
                if(dims.Length==3){
                    D(0,10,3.96);Text(5.5,2.1,"弧长 "+Millimetres(dims[1]),8);D(2,10,.3);
                }
                break;
            case "矩形箍":
                Stroke(true,(5,1.55),(14,1.55),(14,3.75),(5,3.75));D(0,8,.45);D(1,14.5,2.3);break;
            default:
                Text(1,dims.Length==0?2:3,"形状待核",12);
                if(dims.Length>0)Text(1,1,dims.Length<=5?string.Join("+",dims.Select(Millimetres)):dims.Length+" 段待核",19);
                break;
        }
    }
    void Details(double start){
        var saved=(x,y);
        var groups=s.Locations().Where(q=>q.part.Model!=null).GroupBy(q=>q.part.代号).ToList();
        double cell=14*Math.Max(0,dh-h)+Math.Max(55*h,groups.Select(g=>g.First().part.Model!).Select(m=>2*Math.Max(m.Length,Math.Max(m.Width+8*m.Diameter,m.Diameter))+14*h).DefaultIfEmpty().Max());
        double tall=10*Math.Max(0,dh-h)+groups.Select(g=>g.First().part.Model!).Select(m=>m.Depth+m.Height+2*Math.Max(m.Width,m.Diameter)).DefaultIfEmpty().Max()+16*h;
        int i=0;
        foreach(var g in groups){
            var p=g.First().part;var m=p.Model!;
            x=i%3*cell;y=start-(i/3+1)*tall;i++;
            Box(0,0,cell,tall,Table,8);
            Label(h,tall-2*h,p.代号+"   "+p.名称+" "+m.Designation+"   "+g.Count()+" 件    "+m.Source,2,.9);
            Label(h,h,m.Description+" mm",7,.75);
            double mid=tall/2,baseY=mid+(m.Depth-(m.Hook?m.Height:0))/2;
            double width=m.Kind=="GB"?m.Length:m.Hook?m.Width:m.Diameter;
            double top=m.Hook?m.Height:0;
            double a=cell*.25,b=cell*.72;
            Symbol(p,true,a,mid);Symbol(p,false,b,baseY);
            Label(a-2*h,3*h,"平面",4,.85);Label(b-2*h,3*h,"剖面",4,.85);
            view++;
            Dim(a-width/2,mid,a+width/2,mid,Math.Max(m.Width,m.Diameter)/2+2*dh);
            double off=Math.Max(m.Length/2,Math.Max(m.Width,m.Diameter)/2+(m.Hook?4*m.Diameter:0))+2*dh;
            Dim(b,baseY-m.Depth,b,baseY,off);
            if(top>0)Dim(b,baseY,b,baseY+top,off);
        }
        (x,y)=saved;
    }
    internal IEnumerable<P[]> Chains(){
        foreach(var drawing in Marks.Where(m=>m.Layer=="PUB_DIM").GroupBy(m=>m.View)){
        var dims=drawing.Select(m=>m.Points);
        foreach(var group in dims.GroupBy(p=>p[0].X==p[1].X?(true,p[2].X,p[0].X):(false,p[2].Y,p[0].Y))){
            bool vertical=group.Key.Item1;
            var pts=group.SelectMany(p=>p.Take(2)).Distinct().OrderBy(p=>vertical?p.Y:p.X).ToArray();
            yield return pts.Take(2).Concat(new[]{group.First()[2]}).Concat(pts.Skip(2)).ToArray();
        }
        }
    }
}
