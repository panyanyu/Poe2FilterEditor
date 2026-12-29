using System;

namespace Poe2FilterEditor.Models
{
    public enum FilterBodyEntryKind
    {
        Condition,
        Action,
        Extra
    }

    /// <summary>
    /// 规则体中的一个有序行：条件、动作或原始行（注释/未知指令/空白占位）。
    /// 保留原始相对位置，避免修改规则后注释和未知行被整体挪到动作之后。
    /// </summary>
    public sealed class FilterBodyEntry
    {
        private FilterBodyEntry(FilterBodyEntryKind kind, FilterCondition? condition, FilterAction? action, string text)
        {
            Kind = kind;
            Condition = condition;
            Action = action;
            Text = text;
        }

        public FilterBodyEntryKind Kind { get; }

        public FilterCondition? Condition { get; }

        public FilterAction? Action { get; }

        /// <summary>Extra 行去掉外层缩进后的原始文本（也同步保存在 ExtraLines 中）。</summary>
        public string Text { get; }

        public static FilterBodyEntry ForCondition(FilterCondition condition) =>
            new(FilterBodyEntryKind.Condition, condition ?? throw new ArgumentNullException(nameof(condition)), null, string.Empty);

        public static FilterBodyEntry ForAction(FilterAction action) =>
            new(FilterBodyEntryKind.Action, null, action ?? throw new ArgumentNullException(nameof(action)), string.Empty);

        public static FilterBodyEntry ForExtra(string text) =>
            new(FilterBodyEntryKind.Extra, null, null, text ?? string.Empty);
    }
}
