using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace CadDrawingNumber;

/// <summary>
/// 按「有效块名」查找 / 过滤块参照。
///
/// 不能直接用 ssget 的 (2 . 块名) 过滤器：该值按 wcmatch 通配模式解释，
/// 块名里的 # @ * ? [ ] 等字符会被当成通配符（例如字面量 "1#2#12" 永远
/// 匹配不到它自己），动态块返回的匿名名也与显示名对不上。
/// 这里改为遍历块参照并用忽略大小写的精确字符串比较。
/// </summary>
internal static class BlockNameSupport
{
    /// <summary>动态块返回块定义名（有效名），普通块返回 Name。</summary>
    public static string GetEffectiveName(
        BlockReference block, Transaction transaction)
    {
        if (block.IsDynamicBlock)
        {
            try
            {
                if (transaction.GetObject(
                        block.DynamicBlockTableRecord, OpenMode.ForRead, false)
                    is BlockTableRecord definition)
                    return definition.Name;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // 定义不可用时退回 Name。
            }
        }
        return block.Name;
    }

    /// <summary>自行开启事务，在当前空间查找有效名命中的顶层块参照。</summary>
    public static List<ObjectId> FindInCurrentSpace(
        Database database, ICollection<string> names)
    {
        using Transaction tr = database.TransactionManager.StartTransaction();
        List<ObjectId> ids = FindInCurrentSpace(tr, database, names);
        tr.Commit();
        return ids;
    }

    /// <summary>在已有事务中遍历当前空间，查找有效名命中的顶层块参照。</summary>
    public static List<ObjectId> FindInCurrentSpace(
        Transaction transaction, Database database, ICollection<string> names)
    {
        var result = new List<ObjectId>();
        HashSet<string> lookup = ToLookup(names);
        if (lookup.Count == 0)
            return result;

        BlockTableRecord space = (BlockTableRecord)transaction.GetObject(
            database.CurrentSpaceId, OpenMode.ForRead, false);
        foreach (ObjectId id in space)
        {
            if (transaction.GetObject(id, OpenMode.ForRead, false)
                    is BlockReference block &&
                lookup.Contains(GetEffectiveName(block, transaction)))
                result.Add(id);
        }
        return result;
    }

    /// <summary>对已有 ObjectId 集合按有效块名精确过滤（用于框选结果二次筛选）。</summary>
    public static List<ObjectId> FilterByIds(
        Database database, IEnumerable<ObjectId> ids, ICollection<string> names)
    {
        using Transaction tr = database.TransactionManager.StartTransaction();
        List<ObjectId> result = FilterByIds(tr, ids, names);
        tr.Commit();
        return result;
    }

    /// <summary>在已有事务中按有效块名精确过滤给定 ObjectId 集合。</summary>
    public static List<ObjectId> FilterByIds(
        Transaction transaction, IEnumerable<ObjectId> ids,
        ICollection<string> names)
    {
        var result = new List<ObjectId>();
        HashSet<string> lookup = ToLookup(names);
        if (lookup.Count == 0)
            return result;

        foreach (ObjectId id in ids)
        {
            try
            {
                if (transaction.GetObject(id, OpenMode.ForRead, false)
                        is BlockReference block &&
                    lookup.Contains(GetEffectiveName(block, transaction)))
                    result.Add(id);
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                // 忽略不可读的对象。
            }
        }
        return result;
    }

    private static HashSet<string> ToLookup(ICollection<string> names)
    {
        var lookup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            if (!string.IsNullOrWhiteSpace(name))
                lookup.Add(name);
        }
        return lookup;
    }
}
