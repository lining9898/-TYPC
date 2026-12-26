using System;
using System.Collections.Generic;
using System.Linq;

namespace CadDrawingNumber;

internal sealed partial class StairSheet
{
    const string Leader="楼梯_钢筋引线",SectionBars="楼梯_剖面钢筋",Index="楼梯_剖面索引";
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
        Label(a-.29*number.Length*size*h,b-.36*size*h,number,2,size);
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
            int pick=r.部位.Contains("分布")?count/5:(r.部位.Contains("吊点")&&r.Shape=="直筋"||r.编号=="8a")?count-1:0;
            var mark=Marks[first+pick];
            var p=mark.Points[0];
            a=p.X-x;b=p.Y-y;
            above=r.部位.Contains("吊点")||r.部位.Contains("销键")||r.部位.Contains("纵筋");
            if(r.部位.Contains("箍"))a+=.65*(mark.Points[1].X-p.X);
        }
        targets.Add((r,a,b,above));
    }
    void Leaders(List<(StairBar bar,double px,double py,bool above)> targets){
        foreach(var group in targets.GroupBy(t=>t.above)){
            var list=group.OrderBy(t=>t.px).ToArray();
            double last=double.NegativeInfinity;
            for(int i=0;i<list.Length;i++){
                var item=list[i];
                double a=Math.Max(last+2.45*h,Math.Min(item.px,s.L-(list.Length-i-1)*2.45*h));
                last=a;
                double b=item.above?Math.Min(s.H+4*h+2*dh,item.py+9*h):Math.Max(-s.t2-5*h,item.py-6*h);
                if(item.above&&item.px<s.b1)b=s.H+4*h+2*dh;
                if(!item.above&&item.px>s.L-s.b2)b=-s.t2-5*h;
                double dir=item.above?1:-1;
                int first=Marks.Count;
                Path(Leader,2,false,(item.px,item.py),(a,b-dir*1.7*h),(a,b-dir*.88*h));
                Circle(item.px,item.py,.075*h,Leader,2);
                Bubble(a,b,item.bar.编号);
                Tag(first,item.bar);
            }
        }
    }
    void CutMarks(){
        for(int i=1;i<=3;i++){
            double a=Cut(i);
            double b=i==1?s.H-s.t1:i==3?-s.t2:s.H-s.t1-(a-s.X0)*s.Slope;
            double top=i==1?s.H:i==3?0:b+s.V+s.Rise;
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
    double PositionDetails(double start){
        var bars=s.Bars.Where(r=>!r.Regular&&r.局部定位!="未定位").ToArray();
        if(bars.Length==0)return start;
        var saved=(x,y);
        double gap=Math.Max(h,dh),width=Math.Max(s.L+10*gap,55*h);
        double height=s.B+s.Left+s.Right+12*gap;
        var pins=s.Locations().Where(p=>p.part.位置=="踏面"&&p.part.Model?.Kind is "DJ" or "DD" or "M1")
            .Select(p=>(p.x,p.y)).Distinct().ToArray();
        for(int i=0;i<bars.Length;i++){
            var r=bars[i];var paths=s.LocalAxes(r);
            if(paths.Length==0)continue;
            view++;x=i%3*width+4*gap;y=start-(1+i/3)*height+6*gap+s.Left;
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
                    BarOutline("楼梯_加强筋定位",3,r.直径,(a.Min(p=>p.X),a[0].Y),(a.Max(p=>p.X),a[0].Y));
                else BarOutline("楼梯_加强筋定位",3,r.直径,a.Select(p=>(p.X,p.Y)).ToArray());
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
            string info=hole?$"销键孔中心定位   {r.销键端}   {(r.层位=="自动"?"上下层投影重合":r.层位)}   边距 {(r.局部边距>0?r.局部边距:45):0.##}":
                $"吊点中心定位   纵偏 {r.局部纵偏:0.##}    "+(r.局部定位=="吊点弯筋"?$"两侧各 {(r.局部边距>0?r.局部边距:50):0.##}":$"踏面下距 {r.局部边距:0.##}");
            Label(0,-s.Left-4*gap,info+" mm    待复核",4,.83);
        }
        (x,y)=saved;
        return start-height*((bars.Length+2)/3)-2*h;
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
            Label(h,height-2*h,r.编号+" 号  "+r.部位+"   "+r.Grade+" Φ"+r.直径+"   L="+Millimetres(r.单长),2,.9);
            double dx=(width-axis.Min(p=>p.x)-axis.Max(p=>p.x))/2;
            double dy=(height-axis.Min(p=>p.y)-axis.Max(p=>p.y))/2;
            BarOutline("楼梯_加强筋详图",3,r.直径,axis.Select(p=>(p.x+dx,p.y+dy)).ToArray());
            string dims=string.Join(" + ",s.NominalSegments(r).Select(Millimetres));
            if(r.Shape=="回弯筋")dims+="  （中段为弧长）";
            if(r.局部定位=="吊点弯筋")dims+="  外包 · R"+r.局部半径+"  端扣 "+r.局部端扣;
            else if(r.Shape=="双端斜钩")dims+="  钩角 "+r.钩角+"°";
            Label(h,h,dims+"    mm",4,.8);Tag(first,r);
        }
        (x,y)=saved;
        return start-height*((details.Length+3)/4)-2*h;
    }
    void Sections(double ox,double oy){
        for(int i=1;i<=3;i++){
            x=ox;y=oy;view++;
            bool mid=i==2;
            double w=s.B+(i==1?s.Left+s.Right:0),t=i==1?s.t1:i==2?s.t:s.t2;
            Box(0,0,w,t);
            Dim(0,t,w,t,3*dh);Dim(w,0,w,t,2*dh);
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
            var rows=s.Bars.Where(q=>mid?q.部位=="下部纵筋"||q.部位=="上部纵筋":
                q.部位.Contains(end)&&q.部位.Contains("箍")).Where(q=>q.根数>1).ToArray();
            for(int j=0;j<Math.Min(rows.Length,2);j++){
                var row=rows[j];
                Label(0,j==0?-1.55*h:t+1.1*h,row.编号+" 号  "+row.Layout.Chain,4,Math.Min(.78,w/h/(row.Layout.Chain.Length+5)*1.4));
            }
            Title(i+"-"+i+(i==1?" 顶端剖面":i==2?" 梯板中部剖面":" 底端剖面"));
            ox+=w+SectionGap;
        }
    }
}
