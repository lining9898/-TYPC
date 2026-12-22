using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using App=Autodesk.AutoCAD.ApplicationServices.Application;
using Forms=System.Windows.Forms;

namespace CadDrawingNumber;

public sealed partial class BeamSectionCommands
{
    sealed class DrawingHealth
    {
        readonly Database db;
        internal string Summary="";
        internal readonly List<HealthRow> Rows=new();
        internal readonly Dictionary<HealthRow,ObjectId> Styles=new();
        internal readonly Dictionary<HealthRow,(ObjectId Id,ObjectId Owner)> Places=new();
        internal readonly Dictionary<ObjectId,(ObjectId Root,Matrix3d Matrix)> Instances=new();
        readonly Dictionary<ObjectId,(string Name,bool Missing)> fonts=new();
        readonly Dictionary<string,bool> found=new(StringComparer.OrdinalIgnoreCase);
        internal readonly List<ObjectId> Apps=new(),Unused=new();
        readonly Dictionary<ObjectId,string> names=new();
        int skipped;

        bool Exists(string file)
        {
            if(file.Length==0)return true;
            if(found.TryGetValue(file,out bool ok))return ok;
            try
            {
                string located=HostApplicationServices.Current.FindFile(file,db,FindFileHint.Default);
                ok=File.Exists(located)&&Path.GetFileName(located).Equals(Path.GetFileName(file),StringComparison.OrdinalIgnoreCase);
            }
            catch(Autodesk.AutoCAD.Runtime.Exception){ok=false;}
            if(!ok&&file.EndsWith(".ttf",StringComparison.OrdinalIgnoreCase))
                ok=File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),Path.GetFileName(file)));
            return found[file]=ok;
        }
        internal bool CanUse(ObjectId id)=>fonts.TryGetValue(id,out var f)&&!f.Missing;
        void ReadFonts(Transaction tr)
        {
            foreach(ObjectId id in (TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead))
            {
                var s=(TextStyleTableRecord)tr.GetObject(id,OpenMode.ForRead);
                if(s.IsShapeFile||s.IsDependent)continue;
                string main=HealthRules.FontFile(s.FileName),big=HealthRules.FontFile(s.BigFontFileName);
                string Status(string file)=>file+(Exists(file)?"":" [未找到]");
                bool missing=!Exists(main)||!Exists(big);
                fonts[id]=(s.Name,missing);
                var row=new HealthRow(missing?"缺字体":"文字样式",s.Name,(main.Length==0?"系统字体（未核验）":Status(main))+(big.Length==0?"":" / "+Status(big)),id.Handle.ToString());
                Rows.Add(row);Styles[row]=id;
            }
        }

        static string Point(Point3d p)=>HealthRules.Point(p.X,p.Y,p.Z);
        static string? Geometry(Entity e)
        {
            if(e is Line line)return HealthRules.Line(Point(line.StartPoint),Point(line.EndPoint));
            if(e is Circle c)return "C"+Point(c.Center)+"|"+HealthRules.Number(c.Radius)+"|"+c.Normal.ToString();
            if(e is Polyline p&&p.NumberOfVertices>=2)
            {
                var parts=new string[p.NumberOfVertices];
                for(int i=0;i<parts.Length;i++)parts[i]=Point(p.GetPoint3dAt(i))+"/"+HealthRules.Number(p.GetBulgeAt(i))+"/"+
                    HealthRules.Number(p.GetStartWidthAt(i))+"/"+HealthRules.Number(p.GetEndWidthAt(i));
                return "P"+p.Closed+p.Normal.ToString()+string.Join("|",parts);
            }
            return null;
        }

        void TextInfo(Entity e,ObjectId owner,string where)
        {
            ObjectId id;string value;
            if(e is DBText t){id=t.TextStyleId;value=t.TextString;}
            else if(e is MText m){id=m.TextStyleId;value=m.Text;}
            else return;
            if(!fonts.TryGetValue(id,out var style))return;
            var row=new HealthRow(HealthRules.Issue(value,style.Missing),value,style.Name+"  ·  "+e.Layer,where+" / "+e.Handle);
            Rows.Add(row);Styles[row]=id;Places[row]=(e.ObjectId,owner);
        }

        internal DrawingHealth(Database database)
        {
            db=database;
            using var tr=db.TransactionManager.StartOpenCloseTransaction();
            ReadFonts(tr);
            var graph=new Dictionary<ObjectId,List<ObjectId>>();
            var refs=new Dictionary<ObjectId,List<ObjectId>>();
            int objects=0,duplicates=0,anonymous=0;
            foreach(ObjectId id in (BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead))
            {
                var b=(BlockTableRecord)tr.GetObject(id,OpenMode.ForRead);
                names[id]=b.Name;
                if(b.IsFromExternalReference||b.IsFromOverlayReference||b.IsDependent)
                {Rows.Add(new HealthRow("外部参照",b.Name,"不展开外部定义",id.Handle.ToString()));continue;}
                if(b.IsAnonymous)anonymous++;
                if(!b.IsLayout&&!b.IsAnonymous&&!b.IsDynamicBlock)Unused.Add(id);
                var keys=new Dictionary<string,ObjectId>();
                graph[id]=new List<ObjectId>();refs[id]=new List<ObjectId>();
                foreach(ObjectId member in b)
                {
                    objects++;
                    try
                    {
                        if(tr.GetObject(member,OpenMode.ForRead) is not Entity e)continue;
                        if(e is BlockReference br)
                        {
                            graph[id].Add(br.BlockTableRecord);refs[id].Add(member);
                            foreach(ObjectId attr in br.AttributeCollection)
                                TextInfo((Entity)tr.GetObject(attr,OpenMode.ForRead),id,b.Name);
                            continue;
                        }
                        TextInfo(e,id,b.Name);
                        string? geometry=Geometry(e);
                        if(geometry==null)continue;
                        string key=e.LayerId.Handle+"|"+geometry;
                        if(!keys.TryGetValue(key,out var first)){keys.Add(key,member);continue;}
                        duplicates++;
                        var row=new HealthRow("疑似重合",e.GetType().Name,e.Layer+"  ·  与 "+first.Handle+" 重合",b.Name+" / "+e.Handle);
                        Rows.Add(row);Places[row]=(member,id);
                    }
                    catch(Autodesk.AutoCAD.Runtime.Exception){skipped++;}
                }
            }
            var queue=new Queue<ObjectId>();queue.Enqueue(db.CurrentSpaceId);
            Instances[db.CurrentSpaceId]=(ObjectId.Null,Matrix3d.Identity);
            while(queue.Count>0)
            {
                var owner=queue.Dequeue();
                if(!refs.TryGetValue(owner,out var children))continue;
                var parent=Instances[owner];
                foreach(var child in children)
                {
                    var br=(BlockReference)tr.GetObject(child,OpenMode.ForRead);
                    if(Instances.ContainsKey(br.BlockTableRecord))continue;
                    Instances[br.BlockTableRecord]=(parent.Root.IsNull?child:parent.Root,parent.Matrix*br.BlockTransform);
                    queue.Enqueue(br.BlockTableRecord);
                }
            }
            var depths=HealthRules.Depths(graph);
            foreach(var pair in depths.Where(x=>x.Value>0).OrderByDescending(x=>x.Value))
            {
                var row=new HealthRow("嵌套图块",names[pair.Key],$"向下 {pair.Value} 层，直接插入 {graph[pair.Key].Count} 个",pair.Key.Handle.ToString());
                Rows.Add(row);
                if(Instances.TryGetValue(pair.Key,out var pos)&&!pos.Root.IsNull)Places[row]=(pos.Root,db.CurrentSpaceId);
            }
            int blockCount=names.Count;
            void Collect(ObjectId table,List<ObjectId> list)
            {
                foreach(ObjectId id in (SymbolTable)tr.GetObject(table,OpenMode.ForRead))
                {
                    var rec=(SymbolTableRecord)tr.GetObject(id,OpenMode.ForRead);
                    if(rec.IsDependent||rec.Name=="0"||rec.Name.Equals("ACAD",StringComparison.OrdinalIgnoreCase)||
                        rec.Name.Equals("Standard",StringComparison.OrdinalIgnoreCase)||rec.Name.Equals("Defpoints",StringComparison.OrdinalIgnoreCase)||
                        rec is LayerTableRecord l&&l.IsLocked||rec is TextStyleTableRecord st&&st.IsShapeFile)continue;
                    names[id]=rec.Name;list.Add(id);
                }
            }
            Collect(db.RegAppTableId,Apps);Collect(db.LayerTableId,Unused);Collect(db.TextStyleTableId,Unused);
            void Check(List<ObjectId> list,string kind)
            {
                using var ids=new ObjectIdCollection(list.ToArray());
                db.Purge(ids);list.Clear();
                foreach(ObjectId id in ids){list.Add(id);Rows.Add(new HealthRow(kind,names[id],id.ObjectClass.DxfName,id.Handle.ToString()));}
            }
            Check(Apps,"闲置注册应用");Check(Unused,"闲置定义");
            Summary=$"图元 {objects}    块表记录 {blockCount}    匿名块 {anonymous}    最大嵌套 {depths.Values.DefaultIfEmpty().Max()} 层    疑似重合 {duplicates}    跳过 {skipped}\r\n"+
                $"未找到字体文件 {found.Count(x=>!x.Value)}    疑似乱码 {Rows.Count(x=>x.Kind=="疑似乱码")}    可清理注册应用 {Apps.Count}    闲置定义 {Unused.Count}    只读扫描";
            Rows.Sort((a,b)=>Rank(a.Kind).CompareTo(Rank(b.Kind)));
            int Rank(string kind)=>kind=="缺字体"?0:kind=="疑似乱码"?1:kind=="文字样式"?2:kind=="嵌套图块"?3:4;
        }
    }
}
