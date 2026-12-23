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
            var axis=s.RunAxis(r);
            double f=r.部位.Contains("边缘")?.65:.35;
            a=axis[1].x*(1-f)+axis[2].x*f;
            b=axis[1].y*(1-f)+axis[2].y*f;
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
            if(r.Shape=="双端斜钩")dims+="  钩角 "+r.钩角+"°";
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
            double stirrup=mid?0:EndHoop(i==1);
            foreach(var r in s.Bars){
                int first=Marks.Count;
                double rad=r.直径/2,c=s.保护层+rad;
                if(r.IsRun){
                    var axis=s.RunAxis(r);
                    if(!mid&&(Cut(i)<axis[0].x||Cut(i)>axis[3].x))continue;
                    bool upper=StairSpec.IsUpper(r);
                    double centre=upper?t-c:c;
                    if(!mid){
                        double f=Math.Max(0,Math.Min(1,(Cut(i)-axis[1].x)/(axis[2].x-axis[1].x)));
                        centre=axis[1].y+(axis[2].y-axis[1].y)*f-(i==1?s.H-s.t1:-s.t2);
                        if(centre<rad||centre>t-rad)continue;
                    }
                    double start=(i==1?s.Left:0)+r.左距;
                    double span=s.B-r.左距-r.右距;
                    for(int j=0;j<r.根数;j++){
                        double px=start+(r.根数==1?span/2:span*j/(r.根数-1));
                        BarSection(px,centre,r.直径,Bars,upper?(short)1:(short)3);
                    }
                }else if(mid&&r.部位.Contains("分布")){
                    foreach(bool up in new[]{false,true}){
                        if(up&&r.根数<2)continue;
                        double depth=s.LongitudinalDepth(up)+rad,cy=up?t-depth:depth;
                        BarOutline(SectionBars,3,r.直径,(s.保护层,cy),(w-s.保护层,cy));
                    }
                }else if(!mid&&r.部位.Contains(end)){
                    if(r.部位.Contains("箍")){
                        for(int j=0;j<r.根数;j++){
                            double px=r.左距+(w-r.左距-r.右距)*(r.根数==1?.5:(double)j/(r.根数-1));
                            BarOutline(SectionBars,3,r.直径,(px,s.保护层),(px,t-s.保护层));
                        }
                    }else{
                        double inset=Math.Max(s.保护层+stirrup,s.LongitudinalDepth(false));
                        BarOutline(SectionBars,3,r.直径,(s.保护层,inset+rad),(w-s.保护层,inset+rad));
                        if(r.根数>1){
                            double top=t-Math.Max(s.保护层+stirrup,s.LongitudinalDepth(true))-rad;
                            BarOutline(SectionBars,3,r.直径,(s.保护层,top),(w-s.保护层,top));
                        }
                    }
                }
                Tag(first,r);
            }
            if(mid){
                var row=s.Bars.FirstOrDefault(q=>q.部位=="下部纵筋"&&q.根数>1);
                if(row!=null){
                    double pitch=(w-row.左距-row.右距)/(row.根数-1);
                    Label(0,-1.55*h,row.编号+" 号  "+row.左距+" + "+(row.根数-1)+"×"+pitch.ToString("0.##")+" + "+row.右距,4,.78);
                }
            }
            Title(i+"-"+i+(i==1?" 顶端剖面":i==2?" 梯板中部剖面":" 底端剖面"));
            ox+=w+SectionGap;
        }
    }
}
