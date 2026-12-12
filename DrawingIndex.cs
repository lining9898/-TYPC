using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace CadDrawingNumber;

internal static class DrawingIndex
{
    internal static readonly string[] Headings={"序号","图号","图名","图纸比例","图幅"};
    private const string SheetNs="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelNs="http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    internal static void WriteExcel(Stream stream,PrintSheet[] pages,int firstNumber=1)
    {
        using var zip=new ZipArchive(stream,ZipArchiveMode.Create,true);
        void Part(string path,string data)
        {
            using var writer=new StreamWriter(zip.CreateEntry(path).Open(),new UTF8Encoding(false));
            writer.Write(data.Replace((char)39,(char)34));
        }
        Part("[Content_Types].xml","<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>"+
            "<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>"+
            "<Override PartName='/xl/workbook.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml'/>"+
            "<Override PartName='/xl/worksheets/sheet1.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml'/></Types>");
        string Rel(string type,string target)=>"<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'>"+
            $"<Relationship Id='rId1' Type='{RelNs}/{type}' Target='{target}'/></Relationships>";
        Part("_rels/.rels",Rel("officeDocument","xl/workbook.xml"));
        Part("xl/_rels/workbook.xml.rels",Rel("worksheet","worksheets/sheet1.xml"));
        Part("xl/workbook.xml",$"<workbook xmlns='{SheetNs}' xmlns:r='{RelNs}'><sheets><sheet name='图纸目录' sheetId='1' r:id='rId1'/></sheets></workbook>");
        using var entry=zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
        using var x=XmlWriter.Create(entry,new XmlWriterSettings{Encoding=new UTF8Encoding(false)});
        void Start(string tag)=>x.WriteStartElement(tag,SheetNs);
        void Attr(string key,string value)=>x.WriteAttributeString(key,value);
        Start("worksheet");
        Start("sheetViews");Start("sheetView");Attr("workbookViewId","0");
        Start("pane");Attr("ySplit","1");Attr("topLeftCell","A2");Attr("state","frozen");
        x.WriteEndElement();x.WriteEndElement();x.WriteEndElement();
        Start("cols");
        int col=0;
        foreach(int width in new[]{10,26,55,20,28})
        {
            Start("col");Attr("min",(++col).ToString());Attr("max",col.ToString());
            Attr("width",width.ToString());Attr("customWidth","1");x.WriteEndElement();
        }
        x.WriteEndElement();
        Start("sheetData");
        for(int i=0;i<=pages.Length;i++)
        {
            Start("row");Attr("r",(i+1).ToString());
            var cells=i==0?Headings:pages[i-1].IndexRow(firstNumber+i-1);
            for(int j=0;j<cells.Length;j++)
            {
                Start("c");Attr("r","ABCDE"[j]+(i+1).ToString());
                if(i>0&&j==0)x.WriteElementString("v",SheetNs,cells[j]);
                else
                {
                    Attr("t","inlineStr");Start("is");
                    x.WriteElementString("t",SheetNs,new string(cells[j].Where(XmlConvert.IsXmlChar).ToArray()));
                    x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            x.WriteEndElement();
        }
        x.WriteEndElement();
        Start("autoFilter");Attr("ref","A1:E"+(pages.Length+1));x.WriteEndElement();
        x.WriteEndElement();
    }
}
