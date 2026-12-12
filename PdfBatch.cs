using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace CadDrawingNumber;

internal static class PdfBatch
{
    private static readonly Lazy<Assembly> Library=new Lazy<Assembly>(()=>{
        using var resource=typeof(PdfBatch).Assembly.GetManifestResourceStream("TYPC.PdfSharp.dll")
            ?? throw new IOException("找不到内嵌的 PDF 组件。");
        using var data=new MemoryStream();
        resource.CopyTo(data);
        return Assembly.Load(data.ToArray());
    });

    private static Assembly? Resolve(object sender,ResolveEventArgs args) =>
        string.Equals(args.Name,"PdfSharp, Version=1.50.5147.0, Culture=neutral, PublicKeyToken=f94615aa0424f9eb",StringComparison.OrdinalIgnoreCase) ? Library.Value : null;

    // Render each window separately so CAD never has to switch media in one job.
    internal static void Merge(string[] inputs,string target,Action<int> report)
    {
        string tmp=Path.Combine(Path.GetDirectoryName(target)!,"TYPC-"+Guid.NewGuid().ToString("N")+".pdf");
        AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        try
        {
            Write(inputs,tmp,report);
            report(inputs.Length);
            File.Move(tmp,target);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve-=Resolve;
            if(File.Exists(tmp))File.Delete(tmp);
        }
    }

    internal static void FitSheet(string input,string target,double width,double height)
    {
        string tmp=Path.Combine(Path.GetDirectoryName(target)!,"TYPC-"+Guid.NewGuid().ToString("N")+".pdf");
        AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        try
        {
            Fit(input,tmp,width,height);
            File.Move(tmp,target);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve-=Resolve;
            if(File.Exists(tmp))File.Delete(tmp);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Fit(string input,string output,double width,double height)
    {
        using var pdf=new PdfDocument();
        var page=pdf.AddPage();
        page.Width=XUnit.FromMillimeter(width);page.Height=XUnit.FromMillimeter(height);
        using var form=XPdfForm.FromFile(input);
        double w=page.Width.Point,h=page.Height.Point;
        if((form.PointWidth>form.PointHeight)!=(w>h))
            throw new IOException("PDF 方向与图框不一致，请检查打印驱动的旋转设置。");
        double factor=Math.Max(w/form.PointWidth,h/form.PointHeight);
        double fw=form.PointWidth*factor,fh=form.PointHeight*factor;
        using(var g=XGraphics.FromPdfPage(page))
            g.DrawImage(form,(w-fw)/2,(h-fh)/2,fw,fh);
        pdf.Save(output);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Write(string[] inputs,string path,Action<int> report)
    {
        using var result=new PdfDocument();
        report(0);
        foreach(string file in inputs)
        {
            using var source=PdfReader.Open(file,PdfDocumentOpenMode.Import);
            if(source.PageCount!=1)throw new IOException("单张打印的 PDF 页数异常。");
            result.AddPage(source.Pages[0]);
            report(result.PageCount);
        }
        result.Save(path);
    }
}
