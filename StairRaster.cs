using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CadDrawingNumber;

// Orthographic z-buffer. Keep separate front surfaces for concrete and steel so
// transparent concrete does not tint exposed steel or accumulate overlapping faces.
internal sealed class StairRaster : IDisposable
{
    internal static readonly int[] Colors={0xBDCFDB,0xFFBA56,0x44DBCF,0x7DAFFF,0xFF7793,0xCE99FF};
    internal readonly bool[] Visible={true,true,true,true,true,true};
    internal double Yaw=.55,Pitch=.47,Zoom=1,PanX,PanY;
    internal int Opacity=42;
    int w,h;
    float[] depth=Array.Empty<float>(),shell=Array.Empty<float>();
    int[] pixels=Array.Empty<int>(),body=Array.Empty<int>();
    Bitmap? frame;
    double ca,sa,cp,sp,k,x0,y0,aa;
    StairPoint centre;
    internal StairClashes.Hit? Issue;
    internal StairPoint Direction(double x,double y,double z){
        double v=sa*x-ca*y;
        return new(ca*x+sa*y,v*sp-z*cp,v*cp+z*sp);
    }
    StairPoint Project(StairPoint p){
        var v=Direction(p.X-centre.X,p.Y-centre.Y,p.Z-centre.Z);
        return new(x0+k*v.X,y0+k*v.Y,k*v.Z);
    }
    public void Dispose(){frame?.Dispose();frame=null;}
    internal Bitmap Render(StairScene model,int width,int height,bool moving,StairBar? selected){
        // Cap working memory on 4K displays. Supersample when idle, use one sample on drag.
        aa=Math.Min(moving?1:2,Math.Sqrt((moving?1100000d:2600000d)/width/height));
        w=Math.Max(1,(int)(width*aa));h=Math.Max(1,(int)(height*aa));
        int size=w*h;
        if(frame==null||frame.Width!=w||frame.Height!=h){
            frame?.Dispose();frame=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        }
        if(pixels.Length<size){
            pixels=new int[size];body=new int[size];depth=new float[size];shell=new float[size];
        }
        ca=Math.Cos(Yaw);sa=Math.Sin(Yaw);cp=Math.Cos(Pitch);sp=Math.Sin(Pitch);
        centre=Issue?.At??model.Centre;
        double span=Math.Abs(ca)*model.Length+Math.Abs(sa)*model.Width;
        double rise=(Math.Abs(sa)*model.Length+Math.Abs(ca)*model.Width)*Math.Abs(sp)+Math.Abs(cp)*model.Height;
        k=.90*Zoom*Math.Min(w/Math.Max(1,span),h/Math.Max(1,rise));
        x0=w*.5+PanX*aa;y0=h*.5+PanY*aa;
        for(int y=0;y<h;y++){
            int bg=Mix(0x142738,0x091622,256*y/h);
            for(int i=y*w,end=i+w;i<end;i++){pixels[i]=bg;depth[i]=shell[i]=float.MinValue;}
        }
        if(Visible[0]&&Opacity!=0)
            foreach(var f in model.Faces)Triangle(Project(f.a),Project(f.b),Project(f.c),f.rgb);
        for(int i=0;i<model.Lines.Count;i++){
            var rod=model.Lines[i];
            int group=(int)rod.layer;
            if(!Visible[group]||group==0&&Opacity==0)continue;
            bool focus=Issue?.Contains(i)??(selected!=null&&rod.bar==selected);
            int rgb=group==0?rod.rgb:focus?0xFFF587:Colors[group];
            if((selected!=null||Issue!=null)&&!focus&&rod.bar!=null)rgb=Mix(rgb,0x345268,175);
            Line(Project(rod.a),Project(rod.b),Math.Max(rod.diameter*k*.5,aa*(focus?1.65:group==0?.58:.96)),rgb,group==0);
        }
        int opacity=Opacity*256/100;
        if(Visible[0]&&opacity!=0)
            for(int i=0;i<size;i++)if(shell[i]>depth[i]){
                int alpha=body[i]==StairScene.Edge?Math.Min(256,opacity+65):opacity;
                pixels[i]=Mix(pixels[i],body[i],alpha);
            }
        var bits=frame.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
        try{Marshal.Copy(pixels,0,bits.Scan0,size);}
        finally{frame.UnlockBits(bits);}
        return frame;
    }
    static int Mix(int a,int b,int n){
        int m=256-n;
        return ((((a&0xff00ff)*m+(b&0xff00ff)*n)&unchecked((int)0xff00ff00))|
            (((a&0xff00)*m+(b&0xff00)*n)&0xff0000))>>>8;
    }
    void Triangle(StairPoint a,StairPoint b,StairPoint c,int rgb){
        if(a.Y>b.Y)(a,b)=(b,a);
        if(b.Y>c.Y)(b,c)=(c,b);
        if(a.Y>b.Y)(a,b)=(b,a);
        double ab=b.Y-a.Y,ac=c.Y-a.Y,bc=c.Y-b.Y;
        if(ac<1e-7)return;
        int end=Math.Min(h,(int)Math.Ceiling(c.Y));
        for(int y=Math.Max(0,(int)Math.Ceiling(a.Y));y<end;y++){
            double t=(y-a.Y)/ac,u=y<b.Y?(y-a.Y)/ab:(y-b.Y)/bc;
            double left=a.X+t*(c.X-a.X),z=a.Z+t*(c.Z-a.Z);
            double right=y<b.Y?a.X+u*(b.X-a.X):b.X+u*(c.X-b.X);
            double back=y<b.Y?a.Z+u*(b.Z-a.Z):b.Z+u*(c.Z-b.Z);
            if(left>right){(left,right)=(right,left);(z,back)=(back,z);}
            int start=Math.Max(0,(int)Math.Ceiling(left)),stop=Math.Min(w,(int)Math.Ceiling(right));
            if(start>=stop)continue;
            double dz=(back-z)/(right-left);z+=dz*(start-left);
            for(int i=y*w+start,last=y*w+stop;i<last;i++,z+=dz)
                if(z>shell[i]){shell[i]=(float)z;body[i]=rgb;}
        }
    }
    // Traverse the major screen axis so a thin diagonal bar costs its painted area.
    void Line(StairPoint a,StairPoint b,double radius,int rgb,bool concrete){
        bool swap=Math.Abs(b.Y-a.Y)>Math.Abs(b.X-a.X);
        double x=swap?a.Y:a.X,y=swap?a.X:a.Y,dx=(swap?b.Y:b.X)-x,dy=(swap?b.X:b.Y)-y;
        double length2=dx*dx+dy*dy,dz=b.Z-a.Z,rr=radius*radius;
        int lo=Math.Max(0,(int)Math.Floor(x+Math.Min(dx,0)-radius));
        int hi=Math.Min((swap?h:w)-1,(int)Math.Ceiling(x+Math.Max(dx,0)+radius));
        for(int u=lo;u<=hi;u++){
            double mid=y+(dx==0?0:dy*Math.Min(1,Math.Max(0,(u-x)/dx)));
            int first=Math.Max(0,(int)Math.Floor(mid-1.42*radius));
            int last=Math.Min((swap?w:h)-1,(int)Math.Ceiling(mid+1.42*radius));
            for(int v=first;v<=last;v++){
                double t=length2<1e-9?(dz>0?1:0):Math.Max(0,Math.Min(1,((u-x)*dx+(v-y)*dy)/length2));
                double du=u-x-t*dx,dv=v-y-t*dy,dist=du*du+dv*dv;
                if(dist>rr)continue;
                int i=swap?u*w+v:v*w+u;
                double s=Math.Sqrt(rr-dist),z=a.Z+t*dz+s;
                if(concrete){
                    if(z+.4>shell[i]){shell[i]=(float)(z+.4);body[i]=rgb;}
                }else if(z>depth[i]){
                    depth[i]=(float)z;
                    pixels[i]=Mix(0x152234,rgb,(int)(115+141*s/radius));
                }
            }
        }
    }
}
