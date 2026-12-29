using Poe2FilterEditor.Infrastructure;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>
    /// 左栏列表条目：区块标题或规则。
    /// </summary>
    public abstract class PaneEntry : ObservableObject
    {
        public abstract bool IsSelectableRule { get; }
    }

    /// <summary>
    /// 注释块形成的分组标题（可折叠，不可被选中为规则）。
    /// </summary>
    public sealed class SectionEntry : PaneEntry
    {
        private bool _isExpanded = true;
        private int _ruleCount;

        public SectionEntry(string title, int lineNumber)
        {
            Title = title;
            LineNumber = lineNumber;
        }

        public string Title { get; }

        public int LineNumber { get; }

        /// <summary>跨行号变化的稳定分组标识（序号 + 标题），用于持久化折叠状态。</summary>
        public string SectionKey { get; set; } = string.Empty;

        public override bool IsSelectableRule => false;

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (SetProperty(ref _isExpanded, value))
                {
                    RaisePropertyChanged(nameof(CollapseGlyph));
                }
            }
        }

        public string CollapseGlyph => _isExpanded ? "▾" : "▸";

        public int RuleCount
        {
            get => _ruleCount;
            set
            {
                if (SetProperty(ref _ruleCount, value))
                {
                    RaisePropertyChanged(nameof(CountText));
                }
            }
        }

        public string CountText => $"{RuleCount} 条";
    }
}
