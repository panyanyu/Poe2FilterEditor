using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    /// <summary>三方合并中某条规则的处置选项。</summary>
    public static class MergeChoices
    {
        public const string UseMine = "UseMine";
        public const string UseUpstream = "UseUpstream";
        public const string Skip = "Skip";

        public static readonly NamedChoice[] Options =
        {
            new NamedChoice(UseMine, "用我的版本"),
            new NamedChoice(UseUpstream, "用上游新版"),
            new NamedChoice(Skip, "跳过（不写此规则）")
        };
    }

    public enum MergeRowCategory
    {
        MineAdded,
        MineModified,
        MineDeleted,
        Conflict
    }

    /// <summary>三方对比中的一条可处置规则（我的版本与上游版本不一致且不能安全自动合并）。</summary>
    public sealed class MergePlanItem : ObservableObject
    {
        private string _choice = MergeChoices.UseMine;

        public string Key { get; set; } = string.Empty;

        public string Title { get; set; } = string.Empty;

        public MergeRowCategory Category { get; set; }

        public string CategoryText => Category switch
        {
            MergeRowCategory.MineAdded => "我新增的规则",
            MergeRowCategory.MineModified => "我修改了规则（上游未改）",
            MergeRowCategory.MineDeleted => "我删除了规则",
            _ => "双方改动冲突（上游也变了）"
        };

        public bool IsConflict => Category == MergeRowCategory.Conflict;

        public string Choice
        {
            get => _choice;
            set
            {
                if (SetProperty(ref _choice, value ?? MergeChoices.UseUpstream))
                {
                    RaisePropertyChanged(nameof(ActionHint));
                }
            }
        }

        public string ActionHint
        {
            get
            {
                var hasMine = MineRule != null;
                var hasUpstream = UpstreamRule != null;
                return Choice switch
                {
                    MergeChoices.UseMine => hasMine ? "合并结果：采用我的版本" : "合并结果：不保留此规则（与我的删除一致）",
                    MergeChoices.UseUpstream => hasUpstream ? "合并结果：采用上游新版本" : "合并结果：不保留此规则（跟随上游删除）",
                    _ => "合并结果：跳过，不写入这条规则"
                };
            }
        }

        public string BaselineText { get; set; } = string.Empty;

        public string MineText { get; set; } = string.Empty;

        public string UpstreamText { get; set; } = string.Empty;

        public IReadOnlyList<NamedChoice> ChoiceOptions => MergeChoices.Options;

        internal FilterRule? MineRule { get; set; }

        internal FilterRule? UpstreamRule { get; set; }

        internal string MineTitle { get; set; } = string.Empty;
    }

    public sealed class FilterMergePlan
    {
        public List<MergePlanItem> Items { get; } = new();

        public int AutoUpstreamCount { get; set; }

        public int AutoSameCount { get; set; }

        public int BaselineRuleCount { get; set; }

        public int MineRuleCount { get; set; }

        public int UpstreamRuleCount { get; set; }

        public string SummaryText =>
            $"基线 {BaselineRuleCount} 条 · 我的工作副本 {MineRuleCount} 条 · 上游新版 {UpstreamRuleCount} 条；自动采用上游更新 {AutoUpstreamCount} 条，需确认差异 {Items.Count} 条";

        public string UpstreamBaselineText { get; set; } = string.Empty;

        public string ConflictCountText => $"其中双方冲突 {Items.Count(i => i.IsConflict)} 条（默认采用上游新版，可逐条改为“用我的版本”）";

        internal FilterDocument UpstreamDocument { get; set; } = new();

        internal FilterDocument MineDocument { get; set; } = new();
    }

    /// <summary>
    /// 上游过滤器更新三方合并引擎：以首次打开时的原始文件为基线 B，当前工作文档为 M，新上游文件为 U，
    /// 按“紧邻规则标题注释优先、条件+动作签名回退”匹配整条规则块。纯逻辑、不弹窗、不碰 UI 状态。
    /// </summary>
    public static class FilterBaselineService
    {
        public static string GetSnapshotPath(string keyPath, string storageDirectory)
        {
            var full = Path.GetFullPath(keyPath).Trim().ToLowerInvariant();
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full))).Substring(0, 24);
            return Path.Combine(storageDirectory, hash + ".baseline.txt");
        }

        /// <summary>首次打开某工作文件时自动记录原始基线（已存在则不覆盖，保护原始基线）。返回快照路径。</summary>
        public static string? EnsureBaselineSnapshot(string sourceFilePath, string storageDirectory)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            {
                return null;
            }

            var snapshotPath = GetSnapshotPath(sourceFilePath, storageDirectory);
            if (File.Exists(snapshotPath))
            {
                return snapshotPath;
            }

            var doc = FilterFileService.Load(sourceFilePath);
            var text = FilterWriter.Write(doc, false);
            WriteTextAtomic(snapshotPath, text);
            return snapshotPath;
        }

        public static void SaveBaselineText(string keyPath, string text, string storageDirectory) =>
            WriteTextAtomic(GetSnapshotPath(keyPath, storageDirectory), text);

        public static string? LoadBaselineText(string keyPath, string storageDirectory)
        {
            var path = GetSnapshotPath(keyPath, storageDirectory);
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }

        public static FilterMergePlan ComputeMergePlan(FilterDocument baseline, FilterDocument mine, FilterDocument upstream)
        {
            var plan = new FilterMergePlan
            {
                UpstreamDocument = upstream,
                MineDocument = mine,
                UpstreamBaselineText = FilterWriter.Write(upstream, false),
                BaselineRuleCount = baseline.Rules.Count(),
                MineRuleCount = mine.Rules.Count(),
                UpstreamRuleCount = upstream.Rules.Count()
            };

            var bList = ExtractEntries(baseline);
            var mList = ExtractEntries(mine);
            var uList = ExtractEntries(upstream);
            var bMap = bList.ToDictionary(e => e.Key, StringComparer.Ordinal);
            var mMap = mList.ToDictionary(e => e.Key, StringComparer.Ordinal);
            var uMap = uList.ToDictionary(e => e.Key, StringComparer.Ordinal);

            // 遍历顺序：上游顺序 -> 基线剩余 -> 我的剩余（保证三方都能对齐到稳定顺序）。
            var orderedKeys = new List<string>();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var list in new[] { uList, bList, mList })
            {
                foreach (var entry in list)
                {
                    if (seenKeys.Add(entry.Key))
                    {
                        orderedKeys.Add(entry.Key);
                    }
                }
            }

            foreach (var key in orderedKeys)
            {
                bMap.TryGetValue(key, out var b);
                mMap.TryGetValue(key, out var m);
                uMap.TryGetValue(key, out var u);

                var bc = b?.Canonical ?? string.Empty;
                var mc = m?.Canonical ?? string.Empty;
                var uc = u?.Canonical ?? string.Empty;

                // 双方结果一致（包括都没这条、或都改成了同一份）：无需人工介入。
                if (mc == uc)
                {
                    plan.AutoSameCount++;
                    continue;
                }

                // 我相对基线没改：自动采用上游的新版/新增/删除。
                if (mc == bc)
                {
                    plan.AutoUpstreamCount++;
                    continue;
                }

                var item = new MergePlanItem
                {
                    Key = key,
                    Title = m?.Title ?? u?.Title ?? b?.Title ?? "未命名规则",
                    MineRule = m?.Rule,
                    UpstreamRule = u?.Rule,
                    MineTitle = m?.Title ?? string.Empty,
                    BaselineText = FormatRuleText(b?.Rule),
                    MineText = m == null ? "（我的版本中已删除此规则）" : FormatRuleText(m.Rule),
                    UpstreamText = u == null ? "（上游新版已删除此规则）" : FormatRuleText(u.Rule)
                };

                if (b == null && u == null && m != null)
                {
                    item.Category = MergeRowCategory.MineAdded;
                    item.Choice = MergeChoices.UseMine;
                }
                else if (m == null && b != null && u != null)
                {
                    // 我删了它：若上游没改则默认尊重我的删除；若上游也改了则标记冲突默认跟上游。
                    if (uc == bc)
                    {
                        item.Category = MergeRowCategory.MineDeleted;
                        item.Choice = MergeChoices.UseMine;
                    }
                    else
                    {
                        item.Category = MergeRowCategory.Conflict;
                        item.Choice = MergeChoices.UseUpstream;
                    }
                }
                else if (u == null && b != null && m != null)
                {
                    item.Category = MergeRowCategory.Conflict;
                    item.Choice = MergeChoices.UseUpstream;
                }
                else if (b != null && m != null && u != null && uc == bc)
                {
                    item.Category = MergeRowCategory.MineModified;
                    item.Choice = MergeChoices.UseMine;
                }
                else
                {
                    item.Category = MergeRowCategory.Conflict;
                    item.Choice = MergeChoices.UseUpstream;
                }

                plan.Items.Add(item);
            }

            return plan;
        }

        /// <summary>按用户调整后的 Choice 生成合并后的新工作文档：保留上游注释/编码/BOM/换行，FilePath 留空避免直接覆盖上游原件。</summary>
        private enum RuleOutcome
        {
            Upstream,
            Mine,
            Omit
        }

        public static FilterDocument BuildMergedDocument(FilterMergePlan plan)
        {
            var upstream = plan.UpstreamDocument;
            var uEntries = ExtractEntries(upstream);
            var mEntries = ExtractEntries(plan.MineDocument);

            var uKeyByRule = new Dictionary<FilterRule, string>();
            foreach (var entry in uEntries)
            {
                uKeyByRule[entry.Rule] = entry.Key;
            }

            var uKeySet = new HashSet<string>(uKeyByRule.Values, StringComparer.Ordinal);
            var mineRuleByKey = mEntries.ToDictionary(e => e.Key, e => e.Rule, StringComparer.Ordinal);

            // 所有在上游存在的 key 默认采用上游（自动合并分支均已保证安全），再由用户确认项覆盖。
            var outcomeByKey = new Dictionary<string, RuleOutcome>(StringComparer.Ordinal);
            foreach (var key in uKeySet)
            {
                outcomeByKey[key] = RuleOutcome.Upstream;
            }

            // 上游没有的 key 只可能来自我新增或我选择保留我的版本：逐条显式收集，绝不把“上游已删而我没改”的旧规则复活。
            var mineOnlyToInsert = new Dictionary<string, (string Title, FilterRule Rule)>(StringComparer.Ordinal);
            foreach (var item in plan.Items)
            {
                switch (item.Choice)
                {
                    case MergeChoices.UseMine when item.MineRule != null:
                        if (uKeySet.Contains(item.Key))
                        {
                            outcomeByKey[item.Key] = RuleOutcome.Mine;
                        }
                        else
                        {
                            mineOnlyToInsert[item.Key] = (item.MineTitle, item.MineRule);
                        }

                        break;
                    case MergeChoices.UseMine:
                        outcomeByKey[item.Key] = RuleOutcome.Omit;
                        break;
                    case MergeChoices.Skip:
                        outcomeByKey[item.Key] = RuleOutcome.Omit;
                        break;
                    default:
                        outcomeByKey[item.Key] = item.UpstreamRule != null ? RuleOutcome.Upstream : RuleOutcome.Omit;
                        break;
                }
            }

            // 给上游缺失的我的规则寻找在 M 顺序里最近、且结果中确实存活的上游锚点。
            var insertAfter = new Dictionary<string, List<(string Title, FilterRule Rule)>>(StringComparer.Ordinal);
            var prepend = new List<(string Title, FilterRule Rule)>();
            var lastAnchorKey = string.Empty;
            foreach (var entry in mEntries)
            {
                if (uKeySet.Contains(entry.Key))
                {
                    if (outcomeByKey[entry.Key] != RuleOutcome.Omit)
                    {
                        lastAnchorKey = entry.Key;
                    }

                    continue;
                }

                if (!mineOnlyToInsert.TryGetValue(entry.Key, out var tuple))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(lastAnchorKey))
                {
                    if (!insertAfter.TryGetValue(lastAnchorKey, out var bucket))
                    {
                        bucket = new List<(string Title, FilterRule Rule)>();
                        insertAfter[lastAnchorKey] = bucket;
                    }

                    bucket.Add(tuple);
                }
                else
                {
                    prepend.Add(tuple);
                }
            }

            var tempDoc = new FilterDocument
            {
                NewLine = upstream.NewLine,
                EndsWithNewLine = upstream.EndsWithNewLine
            };

            var emittedAnyRule = false;
            foreach (var node in upstream.Nodes)
            {
                if (node is FilterRule ur)
                {
                    if (!emittedAnyRule && prepend.Count > 0)
                    {
                        AppendMineBatch(tempDoc.Nodes, prepend, ref emittedAnyRule);
                    }

                    var key = uKeyByRule[ur];
                    switch (outcomeByKey[key])
                    {
                        case RuleOutcome.Upstream:
                            tempDoc.Nodes.Add(ur);
                            emittedAnyRule = true;
                            break;
                        case RuleOutcome.Mine:
                            tempDoc.Nodes.Add(mineRuleByKey[key].Clone(modified: true));
                            emittedAnyRule = true;
                            break;
                    }

                    if (insertAfter.TryGetValue(key, out var batch))
                    {
                        AppendMineBatch(tempDoc.Nodes, batch, ref emittedAnyRule);
                    }
                }
                else
                {
                    tempDoc.Nodes.Add(node);
                }
            }

            if (!emittedAnyRule && prepend.Count > 0)
            {
                AppendMineBatch(tempDoc.Nodes, prepend, ref emittedAnyRule);
            }

            var mergedText = FilterWriter.Write(tempDoc, false);
            var result = FilterParser.Parse(mergedText, null);
            result.HasBom = upstream.HasBom;
            result.Encoding = upstream.Encoding;
            result.NewLine = upstream.NewLine;
            result.EndsWithNewLine = upstream.EndsWithNewLine;
            result.FilePath = null;
            return result;
        }

        private static void AppendMineBatch(List<FilterNode> nodes, List<(string Title, FilterRule Rule)> batch,
            ref bool emittedAnyRule)
        {
            foreach (var (title, rule) in batch)
            {
                if (nodes.LastOrDefault() is FilterRule)
                {
                    nodes.Add(new BlankNode { Count = 1 });
                }

                if (!string.IsNullOrWhiteSpace(title))
                {
                    nodes.Add(new CommentNode { Lines = { "# " + title } });
                }

                nodes.Add(rule.Clone(modified: true));
                emittedAnyRule = true;
            }
        }

        private static string FormatRuleText(FilterRule? rule) =>
            rule == null ? string.Empty : string.Join("\n", FilterWriter.WriteRule(rule, false));

        private static string CanonicalRule(FilterRule rule) => FormatRuleText(rule.Clone(modified: true));

        private static List<RuleEntry> ExtractEntries(FilterDocument document)
        {
            var result = new List<RuleEntry>();
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            var nodes = document.Nodes;

            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] is not FilterRule rule)
                {
                    continue;
                }

                var title = string.Empty;
                if (i > 0 && nodes[i - 1] is CommentNode comment && comment.Lines.Count > 0)
                {
                    var lastLine = comment.Lines[comment.Lines.Count - 1].TrimStart('#').Trim();
                    if (lastLine.Length > 0 && !lastLine.All(ch => ch is '=' or '-' or '*'))
                    {
                        title = lastLine.Length > 200 ? lastLine.Substring(0, 200) : lastLine;
                    }
                }

                var canonical = CanonicalRule(rule);
                var baseKey = title.Length > 0 ? "T:" + title : "K:" + canonical;
                occurrences.TryGetValue(baseKey, out var seen);
                occurrences[baseKey] = seen + 1;

                result.Add(new RuleEntry
                {
                    Key = $"{baseKey}#{seen}",
                    Title = title,
                    Canonical = canonical,
                    Rule = rule
                });
            }

            return result;
        }

        private static void WriteTextAtomic(string path, string text)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); } catch { }
                }
            }
        }

        private sealed class RuleEntry
        {
            public string Key { get; set; } = string.Empty;

            public string Title { get; set; } = string.Empty;

            public string Canonical { get; set; } = string.Empty;

            public FilterRule Rule { get; set; } = null!;
        }
    }

}
