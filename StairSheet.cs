using System;
using System.Collections.Generic;
using System.Linq;
using P=System.Drawing.PointF;

namespace CadDrawingNumber;

internal sealed class StairMark
{
    internal P[] Points=Array.Empty<P>();
    internal string Text="",Layer="",RebarCadText="",DimensionOverride="";
    internal double Radius,Height;
    internal short Color;
    internal int View,EdgeDirection;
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
    readonly bool sheetLayout;
    internal double SheetWidth,SheetHeight,SheetBottom;
    internal double DimensionScale=>s.DimensionScale;
    internal double DimensionText=>s.字高;
    const string Body="预制楼梯_楼梯主体",Parts="构件_预埋件",Note="构件_文字",Table="构件_图表",Bars="预制楼梯_加强筋";
    internal StairSheet(StairSpec spec,int page=3){
        s=spec;sheetLayout=page==3;
        foreach(var bar in s.Bars.Where(b=>b.Regular&&b.Layout.PerLayer==0))StairSpacing.Calculate(s,bar);
        h=s.字高*s.比例;dh=s.字高*s.DimensionScale;layoutDim=page==2?h:dh;
        if(page==2){
            Side(0,SectionHeight+s.t2,true,false);
            Sections(0,5*h);
            return;
        }
        if(page==4){Schedule();return;}
        if(page==-1){Plan(0,0,false,true);return;}
        if(page<3){
            double planLevel=s.H+s.t2+12*h+2*Far+s.Left;
            Plan(0,planLevel,false);
            Side(0,s.t2,false,true);
            if(page==0){
                End(s.L+Far+6*h,planLevel,true);
                End(s.L+Far+6*h,s.H/2,false);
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
    void Dim(double a,double b,double c,double d,double offset,StairBar? bar=null,string dimensionOverride="",int edgeDirection=0){
        if(a==c&&b==d)return;
        bool v=a==c;
        Marks.Add(new StairMark{
            Points=new[]{Pt(a,b),Pt(c,d),Pt(c+(v?offset:0),d+(v?0:offset))},
            View=view,Layer="PUB_DIM",Color=4,Height=dh,Bar=bar,DimensionOverride=dimensionOverride,EdgeDirection=edgeDirection
        });
    }
    // Paper-space offsets shared by native dimensions and Tianzheng chains.
    double Near=>Math.Max(10*s.DimensionScale,3.2*dh);
    double Far=>Near+Math.Max(8*s.DimensionScale,2.4*dh);
    const string Steps="预制楼梯_踏步数表达",Headings="预制楼梯_视图标题";
    void Center(double a,double b,string text,double width,short color=2,double size=1,string layer=Note){
        if(!string.IsNullOrWhiteSpace(text))Marks.Add(new StairMark{Points=new[]{Pt(a,b)},Text=text,
            Height=h*size,Color=color,Layer=layer,Centered=true,MaxWidth=width});
    }
    void Caption(double width,double level,string text){
        var title=(s.显示编号&&!sheetLayout?s.编号+"  ":"")+text;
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
        var lengths=new List<double>{0,s.b1,s.L-s.b2,s.L};
        if(s.逐级标注)for(int i=1;i<s.N-1;i++)lengths.Add(s.b1+i*s.b);
        Span(lengths.ToArray(),s.H,Near);
        Dim(0,s.H,s.L,s.H,Far);
        if(!s.逐级标注){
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
    bool Symbol(StairPart part,bool plan,double px,double py,bool flip=false,bool installed=false){
        var model=part.Model;
        string key=(model?.Kind??part.代号)+(plan?"-PM":"-LM");
        List<StairMark> items;
        if(model!=null){
            items=model.Shape(plan);
            if(installed&&part.SideHook){
                var axis=s.SoffitDirection;
                // For a side fitting the local face symbol (PM) is seen in
                // elevation. The top view (LM) projects the same inclined width.
                // Apply only to fresh geometry, leaving the catalog detail upright.
                foreach(var mark in items)
                    mark.Points=mark.Points.Select(p=>plan?
                        new P((float)(p.X*axis.x-p.Y*axis.z),(float)(p.X*axis.z+p.Y*axis.x)):
                        new P((float)(p.X*axis.x),p.Y)).ToArray();
            }
        }
        else if(!StairSymbols.Items.TryGetValue(key,out items!))return false;
        Inserts.Add((key,Pt(px,py),flip,items));
        foreach(var m in items)Marks.Add(new StairMark{
            Points=m.Points.Select(p=>Pt(px+p.X,py+(flip?-p.Y:p.Y))).ToArray(),
            PreviewOnly=true,Closed=m.Closed,Radius=m.Radius,Color=4,Layer=Parts});
        return true;
    }
    void Plan(double ox,double oy,bool bottom,bool placement=false){
        view++;x=ox;y=oy;double l=s.L,w=s.B;
        var fittings=s.Locations().Where(_=>!bottom).ToArray();
        var occupied=new List<(double cx,double cy,double halfWidth,double halfHeight)>();
        Path(Body,7,true,(0,-s.Left),(s.b1,-s.Left),(s.b1,0),(l,0),(l,w),(s.b1,w),(s.b1,w+s.Right),(0,w+s.Right));
        if(bottom){
            Line(s.X0,0,s.X0,w);Line(s.X1,0,s.X1,w);
            if(s.滴水线)Box(0,s.滴水边距,l,s.滴水宽,"预制楼梯_滴水线",3);
        }else{
            for(int i=0;i<s.N;i++){
                double a=s.b1+i*s.b;Line(a,0,a,w);
                if(s.防滑槽&&!placement)for(int k=0;k<s.槽数;k++)Box(a-s.槽边距-k*s.槽距-s.槽宽/2,20,s.槽宽,w-40,"预制楼梯_防滑槽",8);
                if(i<s.N-1){
                    Center(a+s.b*.42,w*.36,(s.N-1-i).ToString("00"),s.b*.6,6,.72,Steps);
                    occupied.Add((a+s.b*.42,w*.36,s.b*.3,.5*h));
                }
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
        if(!bottom&&!placement){
            occupied.Add((l/2,w/2+h*.6,l*.27,1.1*h));
            foreach(var point in fittings){
                var model=point.part.Model;
                double extent=Math.Max(.65*h,(model==null?0:Math.Max(model.Diameter,model.Width))/2);
                occupied.Add((point.x,point.y,extent,extent));
            }
        }
        foreach(var item in fittings){
            bool planSymbol=item.part.Model==null||item.part.位置=="踏面";
            bool flip=item.y==0&&(item.part.Model==null||item.part.位置!="踏面");
            if(!Symbol(item.part,planSymbol,item.x,item.y,flip,installed:true))Circle(item.x,item.y,h*.48);
            if(placement){
                Label(item.x+h*.5,item.y+h*.45,item.part.代号+" "+item.part.Model?.Designation,3,.8);
                continue;
            }
            double py=item.y+h*1.45;
            double clearance=(item.part.Model?.Hook==true?item.part.Model.Height:0)+h;
            if(item.y==w)py=w+clearance;
            if(item.y==0)py=-clearance;
            string text=s.附件表?item.part.代号:item.part.代号+" "+item.part.Model?.Designation;
            double width=Math.Min(s.附件表?s.b*.75:s.b*1.3,(.6+text.Length*.79)*h);
            double tx=item.x,ty=py,best=double.MaxValue;
            for(int k=0;k<=12;k++)foreach(int sign in new[]{1,-1}){
                double cx=item.x+(k%2==1?-1:1)*((k+1)/2)*(width+.4*h);
                if(cx<width/2||cx>l-width/2)continue;
                for(int row=0;row<4;row++){
                    double cy=item.y+sign*(Math.Abs(item.y-py)+row*1.55*h);
                    if(cy< -s.Left-Near+.8*h||cy>w+s.Right+4.5*h)continue;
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
                Line(item.x,item.y,tx,ty-Math.Sign(ty-item.y)*.65*h,3,"预制楼梯_埋件引线");
            Center(tx,ty,text,width,3,.8);
        }
        if(placement){
            Label(0,w+s.Right+h,(s.显示编号?s.编号+"  ":"")+"平面图");
            return;
        }
        var cuts=bottom?new List<double>{0,s.X0,s.X1,l}:new List<double>{0,s.b1,l-s.b2,l};
        if(!bottom&&s.逐级标注)for(int i=1;i<s.N-1;i++)cuts.Add(s.b1+i*s.b);
        Span(cuts.ToArray(),-s.Left,-Near);
        Dim(0,-s.Left,l,-s.Left,-Far);

        // Keep mounting stations and stair geometry on separate baselines.
        if(fittings.Length>0){
            var stations=fittings.Select(q=>q.x).Concat(new[]{0d,l}).ToArray();
            double above=Math.Max(w+s.Right,occupied.Max(box=>box.cy+box.halfHeight));
            Span(stations,above,Near);
        }
        var widths=new List<double>{0,w};
        if(!bottom){
            widths.AddRange(fittings.Select(q=>q.y));
            if(s.销键孔){
                widths.Add(s.E3);widths.Add(w-s.E4);
                Span(new[]{-s.Left,s.E1-s.Left,w+s.Right-s.E2,w+s.Right},0,-Near,true);
            }
            if(s.Left+s.Right>0)Dim(0,-s.Left,0,w+s.Right,-(s.销键孔?Far:Near));
        }
        Span(widths.ToArray(),l,Near,true);
        if(widths.Any(value=>value>0&&value<w))Dim(l,0,l,w,Far);
        Caption(l,-s.Left-Far-2.35*h,bottom?"底面图":"平面图");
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
    void Side(double ox,double oy,bool bars,bool inserts,string? caption=null){
        view++;x=ox;y=oy;Path(Body,7,true,s.Profile().ToArray());
        ElevationDimensions(bars);
        if(!bars)Label(0,s.H+Far+2.2*h,"▽ "+Millimetres(s.标高+s.H));
        if(!bars)Label(s.L-s.b2, h,"▽ "+Millimetres(s.标高));
        if(inserts){
            var projections=s.Locations().Select(item=>(item.part,item.x,z:s.PartElevation(item.part,item.x)));
            foreach(var m in projections.GroupBy(q=>new{q.x,q.z,q.part.代号,tread=q.part.位置=="踏面"}).Select(g=>g.First())){
                var p=m.part;
                if(Symbol(p,p.Model!=null&&p.位置!="踏面",m.x,m.z,installed:true))continue;
                if(p.位置=="踏面")Line(m.x,m.z,m.x,m.z-h*1.5,4,Parts);
                else Circle(m.x,m.z,h*.48);
            }
        }
        if(bars){
            int k=0;
            var leaders=new List<(StairBar bar,double px,double py,bool above)>();
            foreach(var r in s.Bars){
                int first=Marks.Count;
                double c=s.保护层+r.直径/2;
                bool upper=StairSpec.IsUpper(r);
                string layer=r.部位=="上部纵筋"||r.部位=="下部纵筋"||r.部位=="分布筋"?"预制楼梯_"+r.部位:Bars;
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
                SetRebarSymbol(r,Marks[Marks.Count-1]);
                Tag(first,r);
            }
            Leaders(leaders);
            CutMarks();
        }
        if(!bars)Center(s.L*.25,-s.t2+2.2*h,$"{s.N} 级    板厚 {Millimetres(s.t)}",s.L*.38,7,.85,Steps);
        Caption(s.L,-s.t2-(bars&&s.显示编号?8:3)*h,caption??(bars?"配筋示意":inserts?"埋件侧视":"侧立面"));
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
    (double left,double right,double bottom,double top) LayoutBounds(int first,int end){
        var bounds=Marks.Skip(first).Take(end-first).Select(mark=>{
            double pad=mark.Layer=="PUB_DIM"?1.6*dh:mark.Radius;
            double textWidth=mark.MaxWidth>0?Math.Min(mark.MaxWidth,mark.Text.Length*mark.Height):mark.Text.Length*mark.Height;
            return (left:mark.Points.Min(p=>p.X)-pad-(mark.Centered?textWidth/2:0),
                right:mark.Points.Max(p=>p.X)+pad+(mark.Centered?textWidth/2:textWidth),
                bottom:mark.Points.Min(p=>p.Y)-pad-.32*mark.Height,
                top:mark.Points.Max(p=>p.Y)+pad+1.2*mark.Height);
        }).ToArray();
        return (bounds.Min(b=>b.left),bounds.Max(b=>b.right),bounds.Min(b=>b.bottom),bounds.Max(b=>b.top));
    }
    void MoveGroup(int first,int end,int firstInsert,int endInsert,double dx,double dy){
        P Move(P p)=>new((float)(p.X+dx),(float)(p.Y+dy));
        for(int i=first;i<end;i++)Marks[i].Points=Marks[i].Points.Select(Move).ToArray();
        for(int i=firstInsert;i<endInsert;i++){
            var item=Inserts[i];item.at=Move(item.at);Inserts[i]=item;
        }
    }
    void Layout(){
        double rowGap=Math.Max(0,s.行距)*s.比例+4*h,columnGap=Math.Max(0,s.列距)*s.比例+5*h;
        double margin=5*h;
        var pages=new List<(int first,int end,int firstInsert,int endInsert,int tableFirst,double width,double depth,string name)>();

        (int first,int end,int firstInsert,int endInsert,double left,double top,double width,double depth) Group(Action draw){
            int first=Marks.Count,firstInsert=Inserts.Count;
            draw();
            int end=Marks.Count;
            if(first==end)return (first,end,firstInsert,Inserts.Count,0,0,0,0);
            var bounds=LayoutBounds(first,end);
            return (first,end,firstInsert,Inserts.Count,bounds.left,bounds.top,
                bounds.right-bounds.left,bounds.top-bounds.bottom);
        }
        void DrawPage(string name,bool template,bool rebar){
            int first=Marks.Count,firstInsert=Inserts.Count;
            var topLeft=Group(()=>{if(template)Plan(0,0,false);});
            var topRight=Group(()=>{if(template)Plan(0,0,true);});
            var bottomLeft=Group(()=>Side(0,0,!template,template,template?"左视图":"配筋图"));
            var bottomRight=Group(()=>{if(template&&rebar)Side(0,0,true,false,"配筋图");});
            // Align the stair origins, even when one view has an extra chain on the left.
            double leftOrigin=margin-Math.Min(topLeft.left,bottomLeft.left);
            double rightEdge=leftOrigin+Math.Max(topLeft.left+topLeft.width,bottomLeft.left+bottomLeft.width);
            double rightOrigin=rightEdge+columnGap-Math.Min(topRight.left,bottomRight.left);
            double graphicsRight=Math.Max(rightEdge,margin+SectionWidth);
            double top=-margin,depth=top;
            void Position((int first,int end,int firstInsert,int endInsert,double left,double top,double width,double depth) group,double left,double level){
                if(group.first==group.end)return;
                MoveGroup(group.first,group.end,group.firstInsert,group.endInsert,left-group.left,level-group.top);
                graphicsRight=Math.Max(graphicsRight,left+group.width);
                depth=Math.Min(depth,level-group.depth);
            }
            Position(topLeft,leftOrigin+topLeft.left,top);
            Position(topRight,rightOrigin+topRight.left,top);
            double secondRow=template?depth-rowGap:top;
            Position(bottomLeft,leftOrigin+bottomLeft.left,secondRow);
            Position(bottomRight,rightOrigin+bottomRight.left,secondRow);
            double detailLeft=margin,detailTop=depth-rowGap;
            void PlaceDetail(Action draw){
                var group=Group(draw);
                if(group.first==group.end)return;
                if(detailLeft>margin&&detailLeft+group.width>graphicsRight){
                    detailLeft=margin;
                    detailTop=depth-rowGap;
                }
                Position(group,detailLeft,detailTop);
                detailLeft+=group.width+columnGap;
            }
            if(rebar)PlaceDetail(()=>Sections(0,0));
            if(template)PlaceDetail(()=>{
                End(0,0,true);
                End(s.B+s.Left+s.Right+4*dh+columnGap,0,false);
            });
            if(rebar&&s.钢筋表&&s.加强筋详图){
                PlaceDetail(()=>PositionDetails(0,graphicsRight-margin));
                PlaceDetail(()=>ReinforcementDetails(0));
            }
            if(rebar&&s.埋件详图)PlaceDetail(()=>Details(0));
            int tableFirst=Marks.Count;
            if(rebar){
                var tables=Group(()=>DrawTables(0,0));
                Position(tables,graphicsRight+columnGap,top);
            }
            pages.Add((first,Marks.Count,firstInsert,Inserts.Count,tableFirst,graphicsRight+margin,-depth,name));
        }

        if(s.分图){
            DrawPage("模板图",true,false);
            DrawPage("配筋图",false,true);
        }else DrawPage("",true,true);

        SheetWidth=Math.Max(Math.Max(420*s.比例,82*h),pages.Max(p=>Math.Max(p.width,(p.depth+12*h)*420/297)));
        double topEdge=0;
        foreach(var page in pages){
            double height=Math.Max(SheetWidth*297/420,page.depth+12*h);
            double bottom=topEdge==0?0:topEdge-height;
            MoveGroup(page.tableFirst,page.end,page.endInsert,page.endInsert,SheetWidth-page.width,0);
            MoveGroup(page.first,page.end,page.firstInsert,page.endInsert,0,bottom+height);
            Frame(bottom,height,page.name);
            if(topEdge==0)SheetHeight=height;
            SheetBottom=bottom;
            topEdge=bottom-rowGap;
        }
    }
    void Frame(double bottom,double height,string name){
        const string layer="构件_图框";
        x=0;y=bottom;
        if(s.图框){
            Box(0,0,SheetWidth,height,layer);
            Box(h,h,SheetWidth-2*h,height-2*h,layer);
        }
        x=SheetWidth-71*h;
        if(s.图框){
            Box(0,h,70*h,9*h,layer);
            Line(0,4*h,70*h,4*h,7,layer);
            Line(49*h,h,49*h,4*h,7,layer);
        }
        Center(35*h,7*h,string.IsNullOrEmpty(name)?s.图名:s.图名+"  "+name,67*h,2,1.28);
        Center(24.5*h,2.45*h,s.图号+"  "+s.编号,47*h,2,.9);
        Center(59.5*h,2.45*h,"1:"+s.比例+"  mm",19*h,7,.85);
    }
    void DrawTables(double left,double top){
        x=left;y=top;
        void Heading(string text){
            Box(0,-2.7*h,70*h,2.7*h,Table,8);
            Center(35*h,-1.35*h,text,68*h,2,1.2,Table);
            y-=2.7*h;
        }
        void Row(params string[] cells){
            double width=70*h,step=width/cells.Length;
            Box(0,-2*h,width,2*h,Table,8);
            for(int i=0;i<cells.Length;i++){
                if(i!=0)Line(i*step,0,i*step,-2*h,8,Table);
                Center((i+.5)*step,-h,cells[i],step-.7*h,7,.85,Table);
            }
            y-=2*h;
        }
        if(s.钢筋表){
            Heading("钢筋表");
            Schedule();
            bool ok=s.Bars.Count>0&&s.Bars.All(r=>r.料表单长>0);
            Row("总长 m",ok?s.Bars.Sum(r=>r.总长米).ToString("0.####"):"待核","钢筋合计 kg",ok?s.Bars.Sum(r=>r.Kg(s.钢密度)).ToString("0.000"):"待补加工数据");
            Row("砼毛重加钢筋 t（未计附件）",ok?((s.Volume()*s.砼密度+s.Bars.Sum(r=>r.Kg(s.钢密度)))/1000).ToString("0.000"):"待核");
            y-=2*h;
        }
        if(s.附件表){
            Heading("附件用量清单表");
            Row("附件编号","附件类型","附件规格","数量");
            foreach(var g in s.Locations().GroupBy(q=>new{q.part.代号,q.part.名称,q.part.规格}))Row(g.Key.代号,g.Key.名称,g.Key.规格,g.Count().ToString());
            if(s.Parts.Count==0)Row("预埋件待输入");
            y-=2*h;
        }
        if(s.信息表){
            Heading("构件信息表");
            Row("构件编号","砼等级","构件尺寸","砼体积(m3)","砼重量(t)");
            Row(s.编号,s.混凝土,Millimetres(s.L)+"×"+Millimetres(s.B)+"×"+Millimetres(s.t),
                s.Volume().ToString("0.000"),(s.Volume()*s.砼密度/1000).ToString("0.000"));
        }
        DrawNotes(StairNotes.Lines(s).ToArray());
    }
    internal static string Millimetres(double mm)=>Math.Round(mm,MidpointRounding.AwayFromZero).ToString("0");
    void SetRebarSymbol(StairBar bar,StairMark mark){
        // The provided CAD sample uses P3Deng %%132 for HRB400.
        if(bar.Grade is "HRB400" or "HRB400E")
            mark.RebarCadText=mark.Text.Replace("Φ","%%132");
    }
    void Schedule(){
        double[] widths={4,8,7,4,4,21,7,7,8};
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
        Grid(2.3,"编号","部位","钢筋型号","直径","根数","钢筋形状（分段 mm）","单长 mm","总长 m","重量 kg");
        y-=2.3*h;
        foreach(var r in s.Bars){
            int first=Marks.Count;
            Grid(5,r.编号,r.部位,r.Grade,"Φ"+r.直径,r.根数.ToString(),"",
                r.料表单长>0?Millimetres(r.料表单长):"待核",r.料表单长>0?r.总长米.ToString("0.####"):"待核",
                r.料表单长>0?r.Kg(s.钢密度).ToString("0.000"):"待核");
            SetRebarSymbol(r,Marks.Skip(first).First(mark=>mark.Text.StartsWith("Φ",StringComparison.Ordinal)));
            Sketch(r);
            Tag(first,r);
            y-=5*h;
        }
    }
    void Sketch(StairBar r){
        void Stroke(params (double x,double y)[] points)=>
            Path("构件_钢筋形状",1,false,points.Select(p=>((27+p.x)*h,(p.y-5)*h)).ToArray());

        // Local sketch coordinates are in text heights, from the lower left
        // of the 21 x 5 cell. Keep every value editable as a separate CAD text.
        void Text(double u,double v,string value,double width=4.5)=>
            Center((27+u)*h,(v-5)*h,value,width*h,4,.78,"构件_钢筋小样尺寸");
        string shape=r.UsesCenterlineFormula?r.中心线公式:r.Shape;
        var dims=r.UsesCenterlineFormula?r.FormulaSegments():s.NominalSegments(r);
        void D(int i,double u,double v,double width=4.5,string prefix=""){
            if(i<dims.Length)Text(u,v,prefix+Millimetres(dims[i]),width);
        }
        // A four-input formula does not specify which part of the small
        // schematic each b-value occupies. Preserve their input labels.
        void FormulaRow(double v){
            for(int i=0;i<dims.Length;i++)
                D(i,(i+.5)*21/dims.Length,v,21d/dims.Length-.45,$"b{i+1}=");
        }
        if(dims.Length==0&&shape!="自动"&&shape!="直筋")
            Text(10.5,shape is "纵筋折线" or "单折斜筋" or "Z形" or "双端斜钩"?.72:2.5,"分段待填",6);
        switch(shape){
            case "角开口双钩箍":
            case "侧开口双钩箍":
            case "矩形箍":
            case "自动" when r.部位.Contains("箍"):
                Stroke(StairSpec.HoopSketch(shape=="侧开口双钩箍"));
                if(shape=="侧开口双钩箍"){
                    D(0,8,3.18,5,"b1=");D(1,13.4,3.18,5,"b2=");
                    D(2,8,1.82,5,"b3=");D(3,13.4,1.82,5,"b4=");
                }else{
                    D(0,10.5,4.36,6);D(1,2.1,2.5,3.45);
                    D(r.UsesCenterlineFormula?0:2,10.5,.64,6);
                    D(r.UsesCenterlineFormula?1:3,18.9,2.5,3.45);
                    if(shape=="角开口双钩箍")D(2,10,2.5,7,"钩 2×");
                    else if(r.长度方式=="双钩箍筋"&&!r.UsesCenterlineFormula)
                        Text(10,2.5,"钩 2×"+Millimetres(r.弯脚长)+"  R"+Millimetres(r.折弯半径),8.6);
                }
                break;
            case "直筋":
                Stroke((3,2.5),(18,2.5));D(0,10.5,3.35,9);
                break;
            case "90°单钩":
            case "L形":
                Stroke((4,3.8),(4,1.8),(4.15,1.45),(4.5,1.3),(17,1.3));
                if(r.UsesCenterlineFormula)FormulaRow(.62);
                else {D(0,2,2.7,3.45);D(1,10.5,.64,7);}
                break;
            case "135°单钩":
                Stroke((6,3.8),(4.4,2.2),(4.25,1.85),(4.4,1.5),(4.75,1.35),(17,1.35));
                FormulaRow(.62);
                break;
            case "135°双钩":
                Stroke((6,3.8),(4.4,2.2),(4.25,1.85),(4.4,1.5),(4.75,1.35),
                    (16.25,1.35),(16.6,1.5),(16.75,1.85),(16.6,2.2),(15,3.8));
                D(1,2.3,3.2,4);D(0,10.5,.64,7);D(1,18.7,3.2,4);
                break;
            case "双弯折":
                Stroke((2.8,1.35),(8,1.35),(8.9,1.6),(12.1,3.4),(13,3.65),(18.1,3.65));
                D(0,5.3,.64);D(1,10.5,4.33,4.3);D(2,15.8,4.33);
                break;
            case "纵筋折线":
                Stroke((2,3.3),(7,3.3),(14,1.7),(19,1.7));
                D(0,4.5,4.1);D(1,10.5,3.92,5.6);D(2,16.5,.9);
                break;
            case "单折斜筋":
                if(r.长度方式=="纵筋折线"&&r.纵筋端型=="仅顶折弯"){
                    Stroke((3,3.5),(10,3.5),(18,1.5));
                    D(0,6.5,4.25,6);D(1,14,1.05,6);
                }else{
                    Stroke((3,3.5),(12,1.5),(18,1.5));
                    D(0,7.5,4,6);D(1,15,.77,5);
                }
                break;
            case "U形":
                Stroke((5.5,3.65),(5.5,1.35),(15.5,1.35),(15.5,3.65));
                D(0,3,2.55);D(1,10.5,.65,7);D(2,18,2.55);
                break;
            case "Z形":
                Stroke((3,3.5),(10,3.5),(10,1.5),(18,1.5));
                D(0,6.5,4.23,6);D(1,12.6,2.57);D(2,14,.78,6);
                break;
            case "双端斜钩":
                Stroke((3,4),(6,3),(13,3),(13,1.8),(16,1));
                D(0,4,2.4);D(1,9.5,3.84,6);D(2,15.5,2.75,4);D(3,18.3,1,4);
                if(r.局部定位=="吊点弯筋")Text(9.5,1.08,"外包",4);
                break;
            case "回弯筋":
                var loop=Enumerable.Range(0,21).Select(i=>Math.PI*i/20)
                    .Select(t=>(5-1.1*Math.Sin(t),2.5+1.1*Math.Cos(t)));
                Stroke(new[]{(17.0,3.6)}.Concat(loop).Concat(new[]{(17.0,1.4)}).ToArray());
                D(0,11,4.3,7);D(1,8.7,2.5,7,"弧长 ");D(2,11,.68,7);
                break;
            case "自动" when dims.Length>0:
                Text(10.5,2.5,string.Join(" + ",dims.Select(Millimetres)),20);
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
        // The rebar chain uses native overrides for repeated spans, including in Tianzheng mode.
        foreach(var drawing in Marks.Where(m=>m.Layer=="PUB_DIM"&&m.Bar==null).GroupBy(m=>m.View)){
        var dims=drawing.Select(m=>m.Points);
        foreach(var group in dims.GroupBy(p=>p[0].X==p[1].X?(true,p[2].X,p[0].X):(false,p[2].Y,p[0].Y))){
            bool vertical=group.Key.Item1;
            var pts=group.SelectMany(p=>p.Take(2)).Distinct().OrderBy(p=>vertical?p.Y:p.X).ToArray();
            yield return pts.Take(2).Concat(new[]{group.First()[2]}).Concat(pts.Skip(2)).ToArray();
        }
        }
    }
}
