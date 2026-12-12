using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace CadDrawingNumber;

public sealed class TextPrefixSuffixCommands
{
    private const string PreferredAttributeTag = "图纸编号";

    [CommandMethod("WZQF", CommandFlags.Modal | CommandFlags.NoBlockEditor)]
    [CommandMethod("TEXTAFFIX", CommandFlags.Modal | CommandFlags.NoBlockEditor)]
    public void AddPrefixSuffix()
    {
        Document? document = AcApplication.DocumentManager.MdiActiveDocument;
        if (document is null)
            return;

        Editor editor = document.Editor;
        Database database = document.Database;

        // 1. 选择处理对象：普通文字 / 图块属性标记
        var targetOptions = new PromptKeywordOptions(
            "\n选择处理对象 [文字(W)/图块属性(A)] <文字>: ")
        {
            AllowNone = true,
            AppendKeywordsToMessage = false
        };
        targetOptions.Keywords.Add("W", "W", "文字(W)");
        targetOptions.Keywords.Add("A", "A", "图块属性(A)");
        targetOptions.Keywords.Default = "W";

        PromptResult targetResult = ToolboxPrompt.Keywords(editor,targetOptions);
        if (targetResult.Status == PromptStatus.Cancel)
            return;
        bool attributeMode = targetResult.Status == PromptStatus.OK &&
            string.Equals(targetResult.StringResult, "A",
                StringComparison.OrdinalIgnoreCase);

        // 2. 选择加注方式
        var modeOptions = new PromptKeywordOptions(
            "\n选择加注方式 [前缀(P)/后缀(S)/都加(B)] <都加>: ")
        {
            AllowNone = true,
            AppendKeywordsToMessage = false
        };
        modeOptions.Keywords.Add("P", "P", "前缀(P)");
        modeOptions.Keywords.Add("S", "S", "后缀(S)");
        modeOptions.Keywords.Add("B", "B", "都加(B)");
        modeOptions.Keywords.Default = "B";
        PromptResult modeResult = ToolboxPrompt.Keywords(editor,modeOptions);
        if (modeResult.Status == PromptStatus.Cancel)
            return;

        bool defaultBoth = modeResult.Status == PromptStatus.None;
        bool addPrefix = defaultBoth ||
            !string.Equals(modeResult.StringResult, "S",
                StringComparison.OrdinalIgnoreCase);
        bool addSuffix = defaultBoth ||
            !string.Equals(modeResult.StringResult, "P",
                StringComparison.OrdinalIgnoreCase);

        string prefix = string.Empty;
        string suffix = string.Empty;

        if (addPrefix)
        {
            var prefixOptions = new PromptStringOptions(
                "\n输入前缀: ")
            {
                AllowSpaces = true
            };
            PromptResult prefixResult = editor.GetString(prefixOptions);
            if (prefixResult.Status != PromptStatus.OK)
                return;
            prefix = prefixResult.StringResult ?? string.Empty;
        }

        if (addSuffix)
        {
            var suffixOptions = new PromptStringOptions(
                "\n输入后缀: ")
            {
                AllowSpaces = true
            };
            PromptResult suffixResult = editor.GetString(suffixOptions);
            if (suffixResult.Status != PromptStatus.OK)
                return;
            suffix = suffixResult.StringResult ?? string.Empty;
        }

        if (prefix.Length == 0 && suffix.Length == 0)
        {
            editor.WriteMessage("\n前缀和后缀都为空，操作取消。");
            return;
        }

        // 3. 收集处理目标
        ObjectId[] targetIds;
        if (attributeMode)
        {
            if (!TryCollectAttributeTargets(document, out targetIds))
                return;
        }
        else
        {
            var selectionOptions = new PromptSelectionOptions
            {
                MessageForAdding = "\n选择要处理的文字（可框选或点选）: "
            };
            var filter = new SelectionFilter(new[]
            {
                new TypedValue((int)DxfCode.Start, "TEXT,MTEXT,ATTRIB")
            });
            PromptSelectionResult selection =
                editor.GetSelection(selectionOptions, filter);
            if (selection.Status != PromptStatus.OK || selection.Value.Count == 0)
            {
                editor.WriteMessage("\n未选择任何文字。");
                return;
            }
            targetIds = selection.Value.GetObjectIds();
        }

        // 4. 写入
        int changed = 0;
        int skipped = 0;

        using (Transaction transaction =
            database.TransactionManager.StartTransaction())
        {
            foreach (ObjectId id in targetIds)
            {
                try
                {
                    DBObject entity = transaction.GetObject(
                        id, OpenMode.ForRead, false);
                    if (ApplyPrefixSuffix(entity, prefix, suffix))
                        changed++;
                    else
                        skipped++;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    skipped++;
                }
            }

            transaction.Commit();
        }

        editor.WriteMessage(
            $"\n完成：{changed} 个{(attributeMode ? "图块属性" : "文字")}已修改，" +
            $"{skipped} 个已跳过。");
    }

    /// <summary>
    /// 图块属性模式：点选一个图块 → 列出属性标记后直接输入标记文字 →
    /// 作用于框选的图块或当前空间全部同名图块，返回待处理的属性参照。
    /// 使用字符串输入，支持中文标记和数字标记。
    /// </summary>
    private static bool TryCollectAttributeTargets(
        Document document, out ObjectId[] targetIds)
    {
        Editor editor = document.Editor;
        Database database = document.Database;
        targetIds = new ObjectId[0];

        var entOpts = new PromptEntityOptions(
            "\n点选一个图块，以读取其属性标记: ");
        entOpts.SetRejectMessage("\n请选择块参照。");
        entOpts.AddAllowedClass(typeof(BlockReference), true);
        PromptEntityResult entRes = editor.GetEntity(entOpts);
        if (entRes.Status != PromptStatus.OK)
            return false;

        string blockName;
        var tags = new List<string>();
        var values = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (Transaction tr = database.TransactionManager.StartTransaction())
        {
            if (tr.GetObject(entRes.ObjectId, OpenMode.ForRead, false)
                is not BlockReference sample)
                return false;

            blockName = BlockNameSupport.GetEffectiveName(sample, tr);
            foreach (ObjectId attrId in sample.AttributeCollection)
            {
                if (attrId.IsNull ||
                    tr.GetObject(attrId, OpenMode.ForRead, false)
                        is not AttributeReference attr ||
                    !seen.Add(attr.Tag))
                    continue;

                tags.Add(attr.Tag);
                values.Add(NumberingAttributeSupport.ReadText(attr));
            }
            tr.Commit();
        }

        if (tags.Count == 0)
        {
            editor.WriteMessage("\n该图块没有属性。");
            return false;
        }

        editor.WriteMessage($"\n图块 [{blockName}] 的属性标记：");
        for (int i = 0; i < tags.Count; i++)
        {
            editor.WriteMessage(
                $"\n  {tags[i]} = {values[i]}");
        }

        int preferredIndex = tags.FindIndex(tag =>
            string.Equals(tag, PreferredAttributeTag,
                StringComparison.OrdinalIgnoreCase));
        int defaultIndex = preferredIndex < 0 ? 0 : preferredIndex;

        string selectedTag;
        if (tags.Count == 1)
        {
            selectedTag = tags[0];
            editor.WriteMessage($"\n只有一个属性标记 [{selectedTag}]，已自动选中。");
        }
        else
        {
            while (true)
            {
                var tagOptions = new PromptStringOptions(
                    $"\n输入要处理的属性标记文字 <{tags[defaultIndex]}>: ")
                {
                    AllowSpaces = true
                };
                PromptResult tagResult = editor.GetString(tagOptions);
                if (tagResult.Status != PromptStatus.OK &&
                    tagResult.Status != PromptStatus.None)
                    return false;

                string enteredTag = tagResult.StringResult ?? "";
                if (tagResult.Status == PromptStatus.None || enteredTag.Length == 0)
                {
                    selectedTag = tags[defaultIndex];
                    break;
                }

                int matchIndex = tags.FindIndex(tag =>
                    string.Equals(tag, enteredTag, StringComparison.OrdinalIgnoreCase));
                if (matchIndex >= 0)
                {
                    selectedTag = tags[matchIndex];
                    break;
                }
                editor.WriteMessage($"\n未找到属性标记 [{enteredTag}]，请按上方列表输入标记文字（等号左侧）。");
            }
        }

        // 作用范围：框选若干图块；直接回车则取当前空间全部同名图块。
        var blockSelOptions = new PromptSelectionOptions
        {
            MessageForAdding =
                "\n选择要处理的图块（可框选多个；回车=全部同名图块）: "
        };
        var blockFilter = new SelectionFilter(new[]
        {
            new TypedValue((int)DxfCode.Start, "INSERT")
        });
        PromptSelectionResult blockSel =
            editor.GetSelection(blockSelOptions, blockFilter);
        if (blockSel.Status == PromptStatus.Cancel)
            return false;

        List<ObjectId> blockIds;
        string scope;
        if (blockSel.Status == PromptStatus.OK &&
            blockSel.Value != null && blockSel.Value.Count > 0)
        {
            blockIds = new List<ObjectId>(blockSel.Value.GetObjectIds());
            scope = $"框选的 {blockIds.Count} 个图块";
        }
        else
        {
            blockIds = BlockNameSupport.FindInCurrentSpace(
                database, new[] { blockName });
            scope = $"当前空间全部同名图块 [{blockName}]";
        }

        var matched = new List<ObjectId>();
        using (Transaction tr = database.TransactionManager.StartTransaction())
        {
            foreach (ObjectId blockId in blockIds)
            {
                try
                {
                    if (tr.GetObject(blockId, OpenMode.ForRead, false)
                        is not BlockReference block)
                        continue;

                    foreach (ObjectId attrId in block.AttributeCollection)
                    {
                        if (attrId.IsNull ||
                            tr.GetObject(attrId, OpenMode.ForRead, false)
                                is not AttributeReference attr ||
                            !string.Equals(attr.Tag, selectedTag,
                                StringComparison.OrdinalIgnoreCase))
                            continue;

                        matched.Add(attrId);
                        break;
                    }
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // 忽略不可读的图块。
                }
            }
            tr.Commit();
        }

        if (matched.Count == 0)
        {
            editor.WriteMessage(
                $"\n{scope} 中没有属性标记 [{selectedTag}]。");
            return false;
        }

        targetIds = matched.ToArray();
        editor.WriteMessage(
            $"\n{scope} 中共 {matched.Count} 个属性 [{selectedTag}] 待处理。");
        return true;
    }

    private static bool ApplyPrefixSuffix(
        DBObject entity,
        string prefix,
        string suffix)
    {
        entity.UpgradeOpen();

        switch (entity)
        {
            case AttributeReference attribute:
            {
                string current = NumberingAttributeSupport.ReadText(attribute);
                if (string.IsNullOrWhiteSpace(current))
                    return false;
                NumberingAttributeSupport.WriteText(
                    attribute, prefix + current + suffix);
                return true;
            }
            case DBText text:
            {
                if (string.IsNullOrWhiteSpace(text.TextString))
                    return false;
                text.TextString = prefix + text.TextString + suffix;
                text.AdjustAlignment(text.Database);
                return true;
            }
            case MText mtext:
            {
                if (string.IsNullOrWhiteSpace(mtext.Contents))
                    return false;
                mtext.Contents = prefix + mtext.Contents + suffix;
                return true;
            }
            default:
                return false;
        }
    }
}
