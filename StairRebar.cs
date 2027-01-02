using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

internal sealed partial class StairSheet
{
    const string Leader="预制楼梯_钢筋引线",SectionBars="预制楼梯_剖面钢筋",Index="预制楼梯_剖面索引";
    double SectionGap=>Math.Max(9*h,6*layoutDim+3*h);
    double SectionWidth=>3*s.B+s.Left+s.Right+3*SectionGap;
    double SectionHeight=>Math.Max(s.t,Math.Max(s.t1,s.t2))+16*h+7*layoutDim;
    double Cut(int i)=>i==1?s.b1*.25:i==3?s.L-s.b2*.25:(s.X0+s.X1)/2;

    void Tag(int first,StairBar r){
        for(int j=first;j<Marks.Count;j++)Marks[j].Bar=r;
    }
    void Bubble(double a,double b,string number){
        double size=Math.Min(.89,1.65/number.Length);
        Circle(a,b,.88*h,Leader,2);
        Center(a,b,number,1.38*h,2,size);
    }
    void LeaderTarget(List<(StairBar bar,double px,double py,bool above)> targets,StairBar r,int first){
        bool above=StairSpec.IsUpper(r);
        double a,b;
        if(r.IsRun){
            var axis=s.RunSlope(r);
            double f=r.部位.Contains("边缘")?.65:.35;
            a=axis[0].x*(1-f)+axis[1].x*f;
            b=axis[0].y*(1-f)+axis[1].y*f;
        }else{
            int count=Marks.Count-first;
            int pick=r.部位.Contains("分布")?count/5:(r.部位.Contains("吊点")&&r.Shape=="直筋"||r.销键端=="底端")?count-1:0;
            if(r.部位=="底部纵筋"&&count>=3)pick=2*(count/4);
            var mark=Marks[first+pick];
            var p=mark.Points[0];
            if(r.部位.Contains("销键")){
                bool top=p.X-x<s.b1;
                p=mark.Points.OrderByDescending(pt=>pt.Y).ThenBy(pt=>top?-pt.X:pt.X).First();
            }else if(r.局部定位=="吊点弯筋"){
                double right=mark.Points.Max(pt=>pt.X);
                p=mark.Points.OrderBy(pt=>Math.Abs(pt.X-right+r.局部半径)).ThenByDescending(pt=>pt.Y).First();
            }
            a=p.X-x;b=p.Y-y;
            above=r.部位.Contains("吊点")||r.部位.Contains("销键")||r.部位.Contains("纵筋");
            if(r.部位.Contains("箍")){
                // Attach to a long straight side, clear of the two hook tails.
                if(r.长度方式=="双钩箍筋"){
                    var edge=mark.Points.Zip(mark.Points.Skip(1),(u,v)=>(u,v))
                        .OrderByDescending(e=>Math.Abs(e.v.X-e.u.X)).ThenBy(e=>e.u.Y).First();
                    a=(edge.u.X+edge.v.X)/2-x;b=(edge.u.Y+edge.v.Y)/2-y;
                }else a+=.65*(mark.Points[1].X-p.X);
            }
        }
        targets.Add((r,a,b,above));
    }
    // Score both the leader route and its bubble. Work in model units so the
    // clearance follows the paper text height when the scale changes.
    void Leaders(List<(StairBar bar,double px,double py,bool above)> targets){
        var obstacles=new List<(StairPoint point,double radius)>();
        var runs=new List<(StairPoint start,StairPoint end)>();
        for(int i=1;i<=3;i++){
            var (cx,bottom,top)=CutLevels(i);
            foreach(int sign in new[]{1,-1}){
                double cy=(sign>0?top:bottom)+sign*1.6*h;
                obstacles.Add((new StairPoint(cx+.95*h,cy,0),.83*h));
                obstacles.Add((new StairPoint(cx,cy-sign*.5*h,0),.55*h));
            }
        }
        foreach(var item in targets.OrderBy(t=>t.px)){
            int dir=item.above?1:-1;
            var anchor=new StairPoint(item.px,item.py,0);
            double best=double.MaxValue,a=item.px,b=item.py;
            for(int k=0;k<=16;k++){
                double shift=(k%2==0?1:-1)*((k+1)/2)*.83*h,tx=item.px+shift;
                if(tx<-.8*h||tx>s.L+.8*h)continue;
                double xEdge=tx-dir*h;
                double upper=xEdge<s.b1?s.H:xEdge>=s.L-s.b2?0:s.Level(1+(int)((xEdge-s.b1)/s.b));
                double lower=s.H-s.t1-(Math.Max(s.X0,Math.Min(s.X1,xEdge))-s.X0)*s.Slope;
                double baseY=dir>0?Math.Max(item.py+5*h,upper+3.6*h):Math.Min(item.py-5*h,lower-3.6*h);
                for(int row=0;row<4;row++){
                    double ty=baseY+dir*row*2.3*h;
                    double score=Math.Abs(shift)/h+.4*Math.Abs(ty-item.py)/h;
                    if(ty>s.H+5.5*h||ty< -s.t2-5.5*h)score+=20;
                    if(score>=best)continue;
                    var bubble=new StairPoint(tx,ty,0);
                    var elbow=new StairPoint(tx,ty-dir*1.7*h,0);
                    foreach(var obstacle in obstacles){
                        double dx=tx-obstacle.point.X,dy=ty-obstacle.point.Y,reach=obstacle.radius+1.25*h;
                        if(dx*dx+dy*dy<reach*reach)score+=10000;
                        if(StairClashes.Closest(anchor,elbow,obstacle.point,obstacle.point,out _)<obstacle.radius+.18*h||
                            StairClashes.Closest(elbow,bubble,obstacle.point,obstacle.point,out _)<obstacle.radius+.18*h)score+=1000;
                    }
                    foreach(var run in runs){
                        if(StairClashes.Closest(bubble,bubble,run.start,run.end,out _)<1.15*h)score+=1000;
                        if(StairClashes.Closest(anchor,elbow,run.start,run.end,out _)<.15*h)score+=50;
                    }
                    if(score<best){a=tx;b=ty;best=score;}
                }
            }
            obstacles.Add((new StairPoint(a,b,0),.88*h));
            var bend=new StairPoint(a,b-dir*1.7*h,0);
            runs.Add((anchor,bend));runs.Add((bend,new StairPoint(a,b,0)));
            int first=Marks.Count;
            Path(Leader,2,false,(item.px,item.py),(a,bend.Y),(a,b-dir*.88*h));
            Circle(item.px,item.py,.075*h,Leader,2);
            Bubble(a,b,item.bar.编号);
            Tag(first,item.bar);
        }
    }
    (double x,double bottom,double top) CutLevels(int i){
        double a=Cut(i),b=i==1?s.H-s.t1:i==3?-s.t2:s.H-s.t1-(a-s.X0)*s.Slope;
        return (a,b,i==1?s.H:i==3?0:b+s.V+s.Rise);
    }
    void CutMarks(){
        for(int i=1;i<=3;i++){
            var (a,b,top)=CutLevels(i);
            foreach(int sign in new[]{-1,1}){
                double v=(sign<0?b:top)+sign*1.6*h;
                Path(Index,4,false,(a,v-sign*h),(a,v),(a+.65*h,v));
                Label(a+.82*h,v-.32*h,i.ToString(),4,.74);
                Marks[Marks.Count-1].Layer=Index;
            }
        }
    }
    double EndHoop(bool top)=>s.Bars.Where(r=>r.部位.Contains(top?"顶部":"底部")&&r.部位.Contains("箍")).Select(r=>r.直径).DefaultIfEmpty(0).Max();

    // Project the same paths as the 3D preview. Each independent plan shows
    // one mark. Coincident upper/lower pin bars share a single outline.
    double PositionDetails(double start,double availableWidth){
        var bars=s.Bars.Where(r=>!r.Regular&&r.局部定位!="未定位").ToArray();
        if(bars.Length==0)return start;
        var saved=(x,y);
        double gap=Math.Max(h,dh),width=Math.Max(s.L+10*gap,55*h);
        int cols=Math.Max(1,Math.Min(4,(int)(availableWidth/width)));
        double height=s.B+s.Left+s.Right+12*gap;
        var pins=s.Locations().Where(p=>p.part.位置=="踏面"&&p.part.Model?.Kind is "DJ" or "DD" or "M1")
            .Select(p=>(p.x,p.y)).Distinct().ToArray();
        for(int i=0;i<bars.Length;i++){
            var r=bars[i];var paths=s.LocalAxes(r);
            if(paths.Length==0)continue;
            view++;x=i%cols*width+4*gap;y=start-(1+i/cols)*height+6*gap+s.Left;
            Path(Body,8,true,(0,-s.Left),(s.b1,-s.Left),(s.b1,0),(s.L,0),(s.L,s.B),
                (s.b1,s.B),(s.b1,s.B+s.Right),(0,s.B+s.Right));
            for(int j=0;j<s.N;j++)Line(s.b1+j*s.b,0,s.b1+j*s.b,s.B,8);
            bool hole=r.局部定位=="销键回弯";
            var anchors=new List<(double x,double y)>();
            if(hole){
                if(r.销键端!="底端")foreach(double py in new[]{s.E1-s.Left,s.B+s.Right-s.E2}){
                    Circle(s.J1,py,(s.S1>0?s.D1:s.D2)/2);anchors.Add((s.J1,py));
                }
                if(r.销键端!="顶端")foreach(double py in new[]{s.E3,s.B-s.E4}){
                    Circle(s.L-s.J2,py,(s.S2>0?s.D3:s.D4)/2);anchors.Add((s.L-s.J2,py));
                }
            }else foreach(var pin in pins){
                Circle(pin.x,pin.y,18);Line(pin.x-30,pin.y,pin.x+30,pin.y,4,Parts);
                Line(pin.x,pin.y-30,pin.x,pin.y+30,4,Parts);anchors.Add(pin);
            }
            int first=Marks.Count;
            foreach(var a in paths.GroupBy(p=>(p[0].X,p[0].Y)).Select(g=>g.First())){
                if(r.局部定位=="吊点弯筋")
                    BarOutline("预制楼梯_加强筋定位",3,r.直径,(a.Min(p=>p.X),a[0].Y),(a.Max(p=>p.X),a[0].Y));
                else BarOutline("预制楼梯_加强筋定位",3,r.直径,a.Select(p=>(p.X,p.Y)).ToArray());
            }
            Tag(first,r);
            var xs=anchors.Select(p=>p.x).Concat(new[]{0d,s.L}).Distinct().OrderBy(v=>v).ToArray();
            for(int j=1;j<xs.Length;j++)Dim(xs[j-1],0,xs[j],0,-s.Left-2*gap);
            foreach(bool left in new[]{true,false}){
                var ys=anchors.Where(p=>hole?(p.x<s.b1)==left:!left).Select(p=>p.y).ToList();
                if(ys.Count==0)continue;
                double a=left?0:s.L;
                ys.Add(left?-s.Left:0);ys.Add(left?s.B+s.Right:s.B);
                var pts=ys.Distinct().OrderBy(v=>v).ToArray();
                for(int j=1;j<pts.Length;j++)Dim(a,pts[j-1],a,pts[j],(left?-2:2)*gap);
            }
            Label(0,s.B+s.Right+2*h,$"{r.编号} 号  {r.局部定位}定位图    {r.Grade} Φ{r.直径}   共 {r.根数} 根",2);
            string info=hole?$"销键孔中心定位   {r.销键端}   {(r.层位=="自动"?"上下层投影重合":r.层位)}   边距 {Millimetres(r.局部边距>0?r.局部边距:45)}":
                r.AutoHook?$"踏面、踢面净保护层 {Millimetres(s.保护层)}    吊点两侧各 {Millimetres(r.局部边距>0?r.局部边距:50)}":
                $"吊点中心定位   纵偏 {Millimetres(r.局部纵偏)}    "+(r.局部定位=="吊点弯筋"?$"两侧各 {Millimetres(r.局部边距>0?r.局部边距:50)}":$"踏面下距 {Millimetres(r.局部边距)}");
            Label(0,-s.Left-4*gap,info+" mm    待复核",4,.83);
        }
        (x,y)=saved;
        return start-height*((bars.Length+cols-1)/cols)-2*h;
    }
    double ReinforcementDetails(double start){
        var saved=(x,y);
        var details=s.Bars.Where(r=>r.部位.Contains("吊点")||r.部位.Contains("销键"))
            .Select(r=>(bar:r,axis:s.DetailAxis(r))).Where(z=>z.axis.Length>1).ToArray();
        if(details.Length==0)return start;
        double width=Math.Max(36*h,details.Max(z=>z.axis.Max(p=>p.x)-z.axis.Min(p=>p.x)+z.bar.直径)+4*h);
        double height=details.Max(z=>z.axis.Max(p=>p.y)-z.axis.Min(p=>p.y)+z.bar.直径)+10*h;
        for(int i=0;i<details.Length;i++){
            var (r,axis)=details[i];int first=Marks.Count;
            x=i%4*width;y=start-height*(i/4+1);
            Box(0,0,width,height,Table,8);
            Label(h,height-2*h,r.编号+" 号  "+r.部位+"   "+r.Grade+" Φ"+r.直径+"   L="+Millimetres(r.料表单长),2,.9);
            double dx=(width-axis.Min(p=>p.x)-axis.Max(p=>p.x))/2;
            double dy=(height-axis.Min(p=>p.y)-axis.Max(p=>p.y))/2;
            BarOutline("预制楼梯_加强筋详图",3,r.直径,axis.Select(p=>(p.x+dx,p.y+dy)).ToArray());
            string dims=string.Join(" + ",s.NominalSegments(r).Select(Millimetres));
            if(r.Shape=="回弯筋")dims+="  （中段为弧长）";
            if(r.局部定位=="吊点弯筋")dims+="  外包 · R"+Millimetres(r.局部半径)+"  端扣 "+Millimetres(r.局部端扣);
            else if(r.Shape=="双端斜钩")dims+="  钩角 "+r.钩角+"°";
            Label(h,h,dims+"    mm",4,.8);Tag(first,r);
        }
        (x,y)=saved;
        return start-height*((details.Length+3)/4)-2*h;
    }
    // Keep the measured total live in CAD. A repeating pitch must not be rounded
    // into a false product. Use a reduced mixed fraction in that case.
    internal static string SpacingEquation(double length,int count){
        long total=(long)Math.Round(length,MidpointRounding.AwayFromZero);
        double pitch=(double)total/count;
        string value;
        if(Math.Abs(Math.Round(pitch,3)*count-total)<1e-7)
            value=pitch.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
        else{
            long remainder=total%count,a=remainder,b=count;
            while(b!=0){long next=a%b;a=b;b=next;}
            value=(total/count>0?(total/count)+" ":"")+(remainder/a)+"/"+(count/a);
        }
        return value+"×"+count+"=<>";
    }
    void BarSpacingDimensions(StairBar row,double level,double offset){
        var layout=row.Layout;
        int last=layout.PerLayer-1;
        if(last<1)return;
        void Measure(double a,double b,int intervals=1){
            if(b-a<1e-6)return;
            string label=intervals>1?SpacingEquation(b-a,intervals):"";
            int edge=a==0?-1:Math.Abs(b-layout.Span)<1e-6?1:0;
            Dim(a,level,b,level,offset,row,label,edge);
        }
        Measure(0,layout.At(0));
        if(layout.FirstGap.HasValue){
            Measure(layout.At(0),layout.At(1));
            Measure(layout.At(1),layout.At(last-1),last-2);
            Measure(layout.At(last-1),layout.At(last));
        }else Measure(layout.At(0),layout.At(last),last);
        Measure(layout.At(last),layout.Span);
    }
    void Sections(double ox,double oy){
        for(int i=1;i<=3;i++){
            x=ox;y=oy;view++;
            bool mid=i==2;
            double w=s.B+(i==1?s.Left+s.Right:0),t=i==1?s.t1:i==2?s.t:s.t2;
            Box(0,0,w,t);
            Dim(w,0,w,t,Near);
            string end=i==1?"顶部":"底部";

            foreach(var r in s.Bars){
                int first=Marks.Count;
                double rad=r.直径/2,c=s.保护层+rad;
                if(r.IsRun){
                    double? height=s.RunSection(r,i,Cut(i));
                    if(!height.HasValue)continue;
                    double centre=height.Value;
                    bool upper=StairSpec.IsUpper(r);
                    double start=i==1?s.Left:0;
                    for(int j=0;j<r.根数;j++){
                        double px=start+r.Layout.At(j);
                        BarSection(px,centre,r.直径,Bars,upper?(short)1:(short)3);
                    }
                }else if(mid&&r.部位.Contains("分布")){
                    foreach(bool up in new[]{false,true}){
                        if(up&&r.根数<2)continue;
                        BarOutline(SectionBars,3,r.直径,s.CrossAxis(r,up));
                    }
                }else if(!mid&&r.部位.Contains(end)){
                    if(r.部位.Contains("箍")){
                        for(int j=0;j<r.根数;j++){
                            double px=r.Layout.At(j)+(i==1&&r.Layout.Range=="梯宽"?s.Left:0);
                            BarOutline(SectionBars,3,r.直径,(px,s.保护层),(px,t-s.保护层));
                        }
                    }else{
                        double inset=s.EndRowDepth(r,false)-rad;
                        BarOutline(SectionBars,3,r.直径,(s.保护层,inset+rad),(w-s.保护层,inset+rad));
                        if(r.根数>1){
                            double top=t-s.EndRowDepth(r,true);
                            BarOutline(SectionBars,3,r.直径,(s.保护层,top),(w-s.保护层,top));
                        }
                    }
                }
                Tag(first,r);
            }
            var rows=s.Bars.Where(q=>q.Layout.PerLayer>1&&
                (mid?q.部位=="下部纵筋"||q.部位=="上部纵筋":q.部位.Contains(end)&&q.部位.Contains("箍"))).ToList();
            var upperRow=mid?rows.FirstOrDefault(StairSpec.IsUpper):rows.FirstOrDefault();
            var lowerRow=mid?rows.FirstOrDefault(q=>!StairSpec.IsUpper(q)):null;
            if(upperRow!=null)BarSpacingDimensions(upperRow,t,Near);
            if(lowerRow!=null)BarSpacingDimensions(lowerRow,0,-Near);
            Dim(0,t,w,t,upperRow==null?Near:Far);
            double titleDrop=lowerRow==null?2.6*h:Near+2.6*h;
            Caption(w,-titleDrop,i+"-"+i+(sheetLayout?"":i==1?" 顶端剖面":i==2?" 梯板中部剖面":" 底端剖面"));
            ox+=w+SectionGap;
        }
    }
}
