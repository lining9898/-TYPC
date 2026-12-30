using System;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace CadDrawingNumber;

// Only the transient outline belongs to the jig. Each command still selects its own objects.
internal sealed class WindowPreview : DrawJig
{
    private readonly Matrix3d worldToPlane;
    private readonly Matrix3d planeToWorld;
    private readonly JigPromptPointOptions options;
    private readonly Point3d first;
    private Point3d last;
    private Point3d worldPoint;

    private WindowPreview(string message, Point3d origin, Matrix3d plane)
    {
        planeToWorld = plane;
        worldToPlane = plane.Inverse();
        first = last = origin.TransformBy(worldToPlane);
        options = new JigPromptPointOptions(message)
        {
            Cursor = CursorType.Crosshair,
            UserInputControls = UserInputControls.Accept3dCoordinates
        };
    }

    // Regular review windows use UCS axes. Block hit testing uses screen axes.
    internal static (PromptStatus Status, Point3d Value) Pick(Editor editor, string message,
        Point3d firstUcs, bool screenAxes = false)
    {
        var ucs = editor.CurrentUserCoordinateSystem;
        var plane = ucs;
        if (screenAxes)
        {
            using var view = editor.GetCurrentView();
            plane = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target)
                * Matrix3d.Displacement(view.Target - Point3d.Origin)
                * Matrix3d.PlaneToWorld(view.ViewDirection);
        }
        var start = firstUcs.TransformBy(ucs);
        while (true)
        {
            var jig = new WindowPreview(message, start, plane);
            var result = editor.Drag(jig);
            if (result.Status != PromptStatus.OK) return (result.Status, firstUcs);
            if (jig.HasArea) return (PromptStatus.OK, jig.worldPoint.TransformBy(ucs.Inverse()));
            editor.WriteMessage("\n矩形宽度和高度不能为零，请重新指定对角点。");
        }
    }

    private bool HasArea => Math.Abs(last.X - first.X) > Tolerance.Global.EqualPoint
                         && Math.Abs(last.Y - first.Y) > Tolerance.Global.EqualPoint;

    protected override SamplerStatus Sampler(JigPrompts prompts)
    {
        var point = prompts.AcquirePoint(options);
        if (point.Status != PromptStatus.OK) return SamplerStatus.Cancel;
        worldPoint = point.Value;
        var p = worldPoint.TransformBy(worldToPlane);
        var next = new Point3d(p.X, p.Y, first.Z);
        if (next.IsEqualTo(last)) return SamplerStatus.NoChange;
        last = next;
        return SamplerStatus.OK;
    }

    protected override bool WorldDraw(Autodesk.AutoCAD.GraphicsInterface.WorldDraw draw)
    {
        if (!HasArea) return true;
        var a = first.TransformBy(planeToWorld);
        var b = new Point3d(last.X, first.Y, first.Z).TransformBy(planeToWorld);
        var c = last.TransformBy(planeToWorld);
        var d = new Point3d(first.X, last.Y, first.Z).TransformBy(planeToWorld);
        draw.SubEntityTraits.Color = 4;
        draw.SubEntityTraits.LineWeight = LineWeight.LineWeight035;
        using var outline = new Point3dCollection(new[] { a, b, c, d, a });
        return draw.Geometry.Polyline(outline, planeToWorld.CoordinateSystem3d.Zaxis, IntPtr.Zero);
    }
}