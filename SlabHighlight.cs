using System;
using System.Collections.Generic;
using Polyline=Autodesk.AutoCAD.DatabaseServices.Polyline;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;

namespace CadDrawingNumber;

// Short-lived graphics only. No database objects, new layers or selection changes.
internal sealed class SlabHighlight : IDisposable
{
    private readonly Editor editor;
    private readonly List<Polyline> shapes=new List<Polyline>();
    private readonly IntegerCollection viewports=new IntegerCollection();
    internal string Legend{get;private set;}="";

    internal SlabHighlight(Editor ed,SlabDepth hit,BeamEdge[]? perimeter)
    {
        editor=ed;
        try
        {
            using var view=ed.GetCurrentView();
            double unit=Math.Min(view.Width,view.Height)/600;
            if(perimeter!=null)
            {
                foreach(var edge in perimeter)
                    Stroke(new Point2d(edge.X,edge.Y),new Point2d(edge.X+edge.U*edge.Length,edge.Y+edge.V*edge.Length),unit*6,6);
                Legend="洋红粗线为完整轮廓。";
            }
            var s=hit.Segment;
            var start=new Point2d(s.X,s.Y);
            var end=new Point2d(s.X+s.U*s.Length,s.Y+s.V*s.Length);
            var center=new Point2d(hit.X,hit.Y);
            // A dark keyline keeps the red stroke visible on red and light backgrounds.
            Stroke(start,end,unit*8,250);
            Stroke(start,end,unit*5,1);
            Ring(center,unit*24,unit*4.5,250);
            Ring(center,unit*24,unit*2.5,2);
            if(hit.AtEnd||hit.Crossing)
            {
                Ring(start,unit*5,unit*2,2);
                Ring(end,unit*5,unit*2,2);
                Legend+="红线为命中段，黄圈标示中点与两端。";
            }
            else
            {
                var face=new Point2d(hit.FaceX,hit.FaceY);
                Stroke(center,face,unit*2,2);
                Ring(face,unit*4,unit*2,2);
                Legend+="红线为命中段，黄线为伸入距离。";
            }
        }
        catch(System.Exception ex)
        {
            RemoveShapes();
            Legend="临时高亮不可用："+ex.Message+"。";
        }
    }

    private void Stroke(Point2d a,Point2d b,double width,short color)=>
        Draw(a,b,width,color,false);

    private void Ring(Point2d center,double r,double width,short color)=>
        Draw(new Point2d(center.X-r,center.Y),new Point2d(center.X+r,center.Y),width,color,true);

    private void Draw(Point2d a,Point2d b,double width,short color,bool ring)
    {
        var shape=new Polyline(2);
        try
        {
            shape.AddVertexAt(0,a,ring?1:0,width,width);
            shape.AddVertexAt(1,b,ring?1:0,width,width);
            shape.Closed=ring;
            shape.ColorIndex=color;
            if(!TransientManager.CurrentTransientManager.AddTransient(shape,
                TransientDrawingMode.DirectTopmost,128,viewports))
                throw new InvalidOperationException("无法显示定位标记");
            shapes.Add(shape);
        }
        catch{shape.Dispose();throw;}
    }

    private void RemoveShapes()
    {
        foreach(var shape in shapes)
        {
            try{TransientManager.CurrentTransientManager.EraseTransient(shape,viewports);}
            catch(Autodesk.AutoCAD.Runtime.Exception ex){editor.WriteMessage("\n临时标记清理失败："+ex.Message);}
            finally{shape.Dispose();}
        }
        shapes.Clear();
    }

    public void Dispose()
    {
        RemoveShapes();
        editor.UpdateScreen();
    }
}
