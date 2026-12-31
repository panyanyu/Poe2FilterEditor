using System;
using System.Collections.Generic;
using System.Linq;

namespace Poe2FilterEditor.Models
{
    /// <summary>
    /// 一条 Show / Hide 规则。
    /// </summary>
    public sealed class FilterRule : FilterNode
    {
        public bool IsShow { get; set; } = true;

        /// <summary>整块被注释掉的规则（停用）。</summary>
        public bool IsDisabled { get; set; }

        /// <summary>
        /// 解析时是否就是停用状态。用来判断「用户改动过停用状态」，
        /// 避免每次保存都重排文件里本来就注释掉的规则。
        /// </summary>
        public bool OriginallyDisabled { get; set; }

        public List<FilterCondition> Conditions { get; } = new();

        public List<FilterAction> Actions { get; } = new();

        /// <summary>解析器无法识别的行 / 规则内注释 / 规则内空白占位（与 BodyEntries 中的 Extra 同步）。</summary>
        public List<string> ExtraLines { get; } = new();

        /// <summary>有序规则体条目。修改规则写回时优先按此顺序输出，保证注释与未知行位置不漂移。</summary>
        public List<FilterBodyEntry> BodyEntries { get; } = new();

        /// <summary>原始文本行（含缩进），规则未被修改时原样写回。</summary>
        public List<string> OriginalLines { get; } = new();

        /// <summary>规则头（Show / Hide 行）上的行尾注释，例如 <c>Show    # 说明</c>。</summary>
        public string? HeaderComment { get; set; }

        /// <summary>规则头是否存在行尾 #（包含空注释 #）。</summary>
        public bool HasHeaderComment { get; set; }

        /// <summary>规则摘要（取自紧邻的注释行）。</summary>
        public string? Title { get; set; }

        public bool IsModified { get; set; }

        public void MarkModified() => IsModified = true;

        public FilterCondition? FindCondition(string keyword) =>
            Conditions.FirstOrDefault(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));

        public IEnumerable<FilterCondition> FindConditions(string keyword) =>
            Conditions.Where(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));

        public FilterCondition GetOrCreateCondition(string keyword)
        {
            var existing = FindCondition(keyword);
            if (existing != null)
            {
                return existing;
            }

            var created = new FilterCondition(keyword);
            AddCondition(created);
            return created;
        }

        public void AddCondition(FilterCondition condition)
        {
            Conditions.Add(condition);
            InsertNewConditionEntry(condition);
            MarkModified();
        }

        public void RemoveCondition(string keyword)
        {
            var removed = Conditions
                .Where(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (removed.Count == 0)
            {
                return;
            }

            Conditions.RemoveAll(c => c.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));
            var removedSet = new HashSet<FilterCondition>(removed);
            BodyEntries.RemoveAll(e => e.Kind == FilterBodyEntryKind.Condition && e.Condition != null && removedSet.Contains(e.Condition));
            MarkModified();
        }

        /// <summary>只移除指定的这一条条件实例（保留同关键字的其它行与比较符），并同步清理 BodyEntries 中的引用位置。</summary>
        public void RemoveConditionInstance(FilterCondition condition)
        {
            if (!Conditions.Remove(condition))
            {
                return;
            }

            var entry = BodyEntries.FirstOrDefault(e =>
                e.Kind == FilterBodyEntryKind.Condition && ReferenceEquals(e.Condition, condition));
            if (entry != null)
            {
                BodyEntries.Remove(entry);
            }

            MarkModified();
        }

        /// <summary>在条件原位置用新实例替换旧实例（保留 BodyEntries 相对顺序与周围注释），返回是否找到并替换。</summary>
        public bool ReplaceConditionInstance(FilterCondition oldCondition, FilterCondition newCondition)
        {
            var index = Conditions.FindIndex(c => ReferenceEquals(c, oldCondition));
            if (index < 0)
            {
                return false;
            }

            Conditions[index] = newCondition;
            var bodyIndex = BodyEntries.FindIndex(e =>
                e.Kind == FilterBodyEntryKind.Condition && ReferenceEquals(e.Condition, oldCondition));
            if (bodyIndex >= 0)
            {
                BodyEntries[bodyIndex] = FilterBodyEntry.ForCondition(newCondition);
            }

            MarkModified();
            return true;
        }

        /// <summary>只移除指定的这一条动作实例（同名多条动作保留其它行），并同步清理 BodyEntries。</summary>
        public void RemoveActionInstance(FilterAction action)
        {
            var index = Actions.FindIndex(a => ReferenceEquals(a, action));
            if (index < 0)
            {
                return;
            }

            Actions.RemoveAt(index);
            var entry = BodyEntries.FirstOrDefault(e =>
                e.Kind == FilterBodyEntryKind.Action && ReferenceEquals(e.Action, action));
            if (entry != null)
            {
                BodyEntries.Remove(entry);
            }

            MarkModified();
        }

        /// <summary>在动作原位置用新实例替换旧实例（保留 BodyEntries 相对顺序），返回是否找到并替换。</summary>
        public bool ReplaceActionInstance(FilterAction oldAction, FilterAction newAction)
        {
            var index = Actions.FindIndex(a => ReferenceEquals(a, oldAction));
            if (index < 0)
            {
                return false;
            }

            Actions[index] = newAction;
            var bodyIndex = BodyEntries.FindIndex(e =>
                e.Kind == FilterBodyEntryKind.Action && ReferenceEquals(e.Action, oldAction));
            if (bodyIndex >= 0)
            {
                BodyEntries[bodyIndex] = FilterBodyEntry.ForAction(newAction);
            }

            MarkModified();
            return true;
        }

        /// <summary>设置单值条件；value 为 null/空则移除该条件。</summary>
        public void SetConditionValue(string keyword, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                RemoveCondition(keyword);
                return;
            }

            var existing = FindCondition(keyword);
            var condition = GetOrCreateCondition(keyword);
            if (existing != null && condition.Values.Count == 1 && condition.Values[0] == value)
            {
                return;
            }

            condition.Values.Clear();
            condition.Values.Add(value);
            MarkModified();
        }

        /// <summary>设置多值条件（Class / BaseType）。只合并同名字段并保留首行比较符，不改写 != 等算符。</summary>
        public void SetConditionValues(string keyword, IEnumerable<string> values)
        {
            var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var matches = FindConditions(keyword).ToList();

            if (list.Count == 0)
            {
                RemoveCondition(keyword);
                return;
            }

            var changed = matches.Count > 1;
            var condition = matches.FirstOrDefault();
            if (condition == null)
            {
                condition = new FilterCondition(keyword);
                AddCondition(condition);
            }
            else
            {
                // 清理同名多余行（同时清理 BodyEntries 中的对应条目），合并进第一条。
                var extra = matches.Skip(1).ToList();
                if (extra.Count > 0)
                {
                    var extraSet = new HashSet<FilterCondition>(extra);
                    Conditions.RemoveAll(c => extraSet.Contains(c));
                    BodyEntries.RemoveAll(e => e.Kind == FilterBodyEntryKind.Condition && e.Condition != null && extraSet.Contains(e.Condition));
                }
            }

            if (!condition.Values.SequenceEqual(list, StringComparer.OrdinalIgnoreCase))
            {
                condition.Values.Clear();
                condition.Values.AddRange(list);
                changed = true;
            }

            if (changed)
            {
                MarkModified();
            }
        }

        public FilterAction? GetAction(string keyword) =>
            Actions.FirstOrDefault(a => a.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));

        public FilterAction GetOrCreateAction(string keyword)
        {
            var existing = GetAction(keyword);
            if (existing != null)
            {
                return existing;
            }

            var created = new FilterAction(keyword);
            AddAction(created);
            return created;
        }

        public void AddAction(FilterAction action)
        {
            Actions.Add(action);
            InsertNewActionEntry(action);
            MarkModified();
        }

        public void RemoveAction(string keyword)
        {
            var removed = Actions
                .Where(a => a.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (removed.Count == 0)
            {
                return;
            }

            Actions.RemoveAll(a => a.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));
            var removedSet = new HashSet<FilterAction>(removed);
            BodyEntries.RemoveAll(e => e.Kind == FilterBodyEntryKind.Action && e.Action != null && removedSet.Contains(e.Action));
            MarkModified();
        }

        public bool HasAction(string keyword) => GetAction(keyword) != null;

        public void AddExtraLine(string text)
        {
            ExtraLines.Add(text);
            BodyEntries.Add(FilterBodyEntry.ForExtra(text));
            MarkModified();
        }

        public void RemoveExtraLineAt(int index)
        {
            if (index < 0 || index >= ExtraLines.Count)
            {
                return;
            }

            var value = ExtraLines[index];
            ExtraLines.RemoveAt(index);
            var entry = BodyEntries.FirstOrDefault(e => e.Kind == FilterBodyEntryKind.Extra && e.Text == value);
            if (entry != null)
            {
                BodyEntries.Remove(entry);
            }
            MarkModified();
        }

        /// <summary>非空白的规则内原始语句（排除注释与空白占位），供通配判断、签名和搜索使用。</summary>
        public IEnumerable<string> EffectiveExtraStatements() =>
            ExtraLines.Where(e =>
                !e.StartsWith(Services.FilterParser.BlankBodyLinePrefix, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(e)
                && !e.TrimStart().StartsWith("#", StringComparison.Ordinal));

        /// <summary>深拷贝规则（含规则头注释、原始行顺序与未知行）。</summary>
        public FilterRule Clone(bool modified = true)
        {
            var copy = new FilterRule
            {
                IsShow = IsShow,
                IsDisabled = IsDisabled,
                OriginallyDisabled = IsDisabled,
                HeaderComment = HeaderComment,
                HasHeaderComment = HasHeaderComment,
                Title = Title,
                LineNumber = LineNumber,
                IsModified = modified
            };

            var conditionMap = new Dictionary<FilterCondition, FilterCondition>();
            foreach (var c in Conditions)
            {
                var clone = c.Clone();
                conditionMap[c] = clone;
                copy.Conditions.Add(clone);
            }

            var actionMap = new Dictionary<FilterAction, FilterAction>();
            foreach (var a in Actions)
            {
                var clone = a.Clone();
                actionMap[a] = clone;
                copy.Actions.Add(clone);
            }

            copy.ExtraLines.AddRange(ExtraLines);
            foreach (var entry in BodyEntries)
            {
                switch (entry.Kind)
                {
                    case FilterBodyEntryKind.Condition when entry.Condition != null && conditionMap.TryGetValue(entry.Condition, out var cc):
                        copy.BodyEntries.Add(FilterBodyEntry.ForCondition(cc));
                        break;
                    case FilterBodyEntryKind.Action when entry.Action != null && actionMap.TryGetValue(entry.Action, out var ac):
                        copy.BodyEntries.Add(FilterBodyEntry.ForAction(ac));
                        break;
                    case FilterBodyEntryKind.Extra:
                        copy.BodyEntries.Add(FilterBodyEntry.ForExtra(entry.Text));
                        break;
                }
            }

            foreach (var c in copy.Conditions.Where(c => !copy.BodyEntries.Any(e => ReferenceEquals(e.Condition, c))))
            {
                copy.BodyEntries.Add(FilterBodyEntry.ForCondition(c));
            }

            foreach (var a in copy.Actions.Where(a => !copy.BodyEntries.Any(e => ReferenceEquals(e.Action, a))))
            {
                copy.BodyEntries.Add(FilterBodyEntry.ForAction(a));
            }

            return copy;
        }

        /// <summary>用于「规则重复」检测的签名：包含未知原始语句，区分停用状态。</summary>
        public string Signature()
        {
            var builder = new List<string> { IsDisabled ? "Disabled" : IsShow ? "Show" : "Hide" };
            foreach (var condition in Conditions.OrderBy(c => c.Keyword, StringComparer.OrdinalIgnoreCase))
            {
                builder.Add($"{condition.Keyword.ToUpperInvariant()}{condition.OpSymbol}[{string.Join(",", condition.Values.OrderBy(v => v, StringComparer.OrdinalIgnoreCase))}]");
            }

            foreach (var extra in EffectiveExtraStatements().Select(e => e.Trim()).OrderBy(e => e, StringComparer.Ordinal))
            {
                builder.Add("raw:" + extra);
            }

            return string.Join("|", builder);
        }

        private void InsertNewConditionEntry(FilterCondition condition)
        {
            var lastConditionIndex = -1;
            for (var i = 0; i < BodyEntries.Count; i++)
            {
                if (BodyEntries[i].Kind == FilterBodyEntryKind.Condition)
                {
                    lastConditionIndex = i;
                }
            }

            if (lastConditionIndex >= 0)
            {
                BodyEntries.Insert(lastConditionIndex + 1, FilterBodyEntry.ForCondition(condition));
                return;
            }

            var firstActionIndex = BodyEntries.FindIndex(e => e.Kind == FilterBodyEntryKind.Action);
            var index = firstActionIndex >= 0 ? firstActionIndex : BodyEntries.Count;
            BodyEntries.Insert(index, FilterBodyEntry.ForCondition(condition));
        }

        private void InsertNewActionEntry(FilterAction action)
        {
            for (var i = BodyEntries.Count - 1; i >= 0; i--)
            {
                if (BodyEntries[i].Kind == FilterBodyEntryKind.Action)
                {
                    BodyEntries.Insert(i + 1, FilterBodyEntry.ForAction(action));
                    return;
                }
            }

            // 没有动作时放在最后一个条件之后、尾部说明注释之前。
            for (var i = BodyEntries.Count - 1; i >= 0; i--)
            {
                if (BodyEntries[i].Kind == FilterBodyEntryKind.Condition)
                {
                    BodyEntries.Insert(i + 1, FilterBodyEntry.ForAction(action));
                    return;
                }
            }

            BodyEntries.Add(FilterBodyEntry.ForAction(action));
        }
    }
}
