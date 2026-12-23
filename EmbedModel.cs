using System;
using System.Collections.Generic;
using System.Linq;
using P=System.Drawing.PointF;

namespace CadDrawingNumber;

// Local origin is the centre of the mounting face. Positive section Y points outwards.
public sealed class EmbedModel
{
    public string Kind="",Name="";
    public double Diameter,Width,Depth,Height,Return,Length;
    internal EmbedModel Copy()=>(EmbedModel)MemberwiseClone();
    internal static IEnumerable<EmbedModel> Catalog(){
        yield return new(){Kind="M1",Name="吊装预埋件",Diameter=28,Width=18,Depth=150,Height=40,Length=300,Return=12};
        yield return new(){Kind="M2-1",Name="弯吊钩",Diameter=12,Width=120,Depth=380,Height=80,Return=60};
        yield return new(){Kind="M2-2",Name="弯吊钩",Diameter=18,Width=140,Depth=540,Height=90,Return=90};
        yield return new(){Kind="M2-3",Name="弯吊钩",Diameter=22,Width=150,Depth=640,Height=100,Return=110};
        yield return new(){Kind="DD",Name="圆头吊钉",Diameter=16,Width=40,Depth=150,Height=10};
        yield return new(){Kind="XK",Name="销键孔",Diameter=60,Width=50,Depth=180};
        yield return new(){Kind="TT",Name="预埋套筒",Diameter=28,Width=18,Depth=100};
        yield return new(){Kind="D1",Name="栏杆预留孔",Diameter=60,Width=50,Depth=120};
        yield return new(){Kind="GB",Name="预埋钢板",Length=150,Width=100,Depth=10};
        yield return new(){Kind="DJ",Name="圆头吊钉",Diameter=20,Width=40,Depth=150,Height=10};
        yield return new(){Kind="DH",Name="侧面吊环",Diameter=14,Width=120,Depth=380,Height=80,Return=60};
    }
    internal bool Hook=>Kind=="DH"||Kind.StartsWith("M2-",StringComparison.Ordinal);
    internal string Source=>Kind=="M1"||Kind=="D1"||(Hook&&Kind!="DH")?
        "参考 L20G302 第 "+(Kind=="M2-3"?60:59)+" 页 · 尺寸可改":"通用示意 · 尺寸待核";
    internal string[] Fields=>Kind switch{
        "M1"=>new[]{"外径","内径","埋深","内孔深","横筋直径","横筋长"},
        "GB"=>new[]{"","板宽","板厚","","","板长"},
        "TT"=>new[]{"外径","内径","埋深"},
        "DJ"=>new[]{"公称规格 M","头径","埋深","头厚"},
        "DD"=>new[]{"杆径","头径","埋深","头厚"},
        "XK" or "D1"=>new[]{"上口径","下口径","孔深"},
        _=>new[]{"筋径","腿间距","埋深","外露","回钩高"}
    };
    internal double[] Values=>new[]{Diameter,Width,Depth,Height,Return,Length};
    internal void Set(int i,double v){
        switch(i){case 0:Diameter=v;break;case 1:Width=v;break;case 2:Depth=v;break;
            case 3:Height=v;break;case 4:Return=v;break;case 5:Length=v;break;}
    }
    internal string Designation=>Kind=="DJ"?"M"+Diameter.ToString("0.##"):Kind=="DH"?"Φ"+Diameter.ToString("0.##"):"";
    internal string Size=>Designation!=""?Designation:string.Join("×",Values.Where(v=>v>0).Select(v=>v.ToString("0.##")));
    internal string Description=>string.Join("  ",Fields.Select((f,i)=>f==""?"":f+Values[i].ToString("0.##")).Where(f=>f!=""));
    internal string Check(){
        if(!Catalog().Any(e=>e.Kind==Kind&&e.Name==Name))return "未知埋件型号";
        var fields=Fields;var values=Values;
        for(int i=0;i<values.Length;i++){
            if(i<fields.Length&&fields[i]!=""){
                if(!(values[i]>=1&&values[i]<=3000))return fields[i]+"应在 1 至 3000 mm 内";
            }else if(values[i]!=0)return "埋件参数不匹配";
        }
        if((Kind=="TT"||Kind=="M1")&&Width>=Diameter)return "内径应小于外径";
        if(Kind=="M1"&&(Depth<=Height+30+Return/2||Length<=Diameter||Return>=60))return "请检查横筋与内孔尺寸";
        if((Kind=="DD"||Kind=="DJ")&&(Width<=Diameter||2*Height>=Depth))return "请检查吊钉头径与头厚";
        if(Hook&&(Width<=2*Diameter||Height<(Width+Diameter)/2||Return<=Diameter||Return>=Depth-20))return "请检查吊钩腿间距、外露和回钩高度";
        return "";
    }
    internal List<StairMark> Shape(bool plan){
        var marks=new List<StairMark>();
        void Path(params (double x,double y)[] points)=>marks.Add(new StairMark{Points=points.Select(p=>new P((float)p.x,(float)p.y)).ToArray()});
        void Rect(double x,double y,double w,double h)=>Path((x,y),(x+w,y),(x+w,y+h),(x,y+h),(x,y));
        void Ring(double x,double d)=>marks.Add(new StairMark{Points=new[]{new P((float)x,0)},Radius=d/2});
        double d=Diameter,w=Width,z=Depth,h=Height,r=Return,l=Length;
        if(Kind=="GB"){
            Rect(-l/2,plan?-w/2:-z,l,plan?w:z);return marks;
        }
        if(Hook){
            if(plan){
                double b=Kind=="M2-3"?50:40;
                Rect(-w/2-20,-b/2-10,w+40,b+20);Rect(-w/2-10,-b/2,w+20,b);
                Rect(-w/2,-d/2,w,d);Ring(-w/2,d);Ring(w/2,d);
            }else{
                double top=h-w/2-d/2,rad=Math.Min(r*.5,d*1.6),low=-z+rad+d/2;
                foreach(int sign in new[]{-1,1}){
                    double a=w/2+sign*d/2;
                    Path(Enumerable.Range(0,33).Select(i=>Math.PI*i/32).Select(t=>(a*Math.Cos(t),top+a*Math.Sin(t))).ToArray());
                    foreach(int side in new[]{-1,1}){
                        double u=rad-sign*d/2;
                        Path((side*a,top),(side*a,low));
                        Path(Enumerable.Range(0,25).Select(i=>Math.PI*i/24).Select(t=>(side*(w/2+rad-u*Math.Cos(t)),low-u*Math.Sin(t))).ToArray());
                        Path((side*(w/2+rad+u),low),(side*(w/2+rad+u),-z+r));
                    }
                    double end=sign*(w/2+2*rad);
                    Path((end-d/2,-z+r),(end+d/2,-z+r));
                }
                Path((-w/2-20,0),(-w/2-10,-20),(w/2+10,-20),(w/2+20,0));
            }
        }else if(plan){
            if(Kind=="M1")Rect(-l/2,-r/2,l,r);
            Ring(0,d);if(w!=d)Ring(0,w);
        }else if(Kind=="DD"||Kind=="DJ"){
            Rect(-w/2,-h,w,h);Rect(-d/2,-z+h,d,z-2*h);Rect(-w/2,-z,w,h);
        }else if(Kind=="TT"||Kind=="M1"){
            Rect(-d/2,-z,d,z);Rect(-w/2,Kind=="TT"?-z:-h,w,Kind=="TT"?z:h);
            if(Kind=="M1")Rect(-l/2,-z+30-r/2,l,r);
        }else Path((-d/2,0),(d/2,0),(w/2,-z),(-w/2,-z),(-d/2,0));
        return marks;
    }
}
