using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>
    /// 物品 / 类别标签：界面显示中文名，底层保存英文内部名。
    /// </summary>
    public sealed class ItemChipViewModel : ObservableObject
    {
        public ItemChipViewModel(ItemEntry entry, bool showChinese, ConditionChipGroupViewModel? group = null)
        {
            Entry = entry;
            ShowChinese = showChinese;
            Group = group;
        }

        public ItemEntry Entry { get; }

        /// <summary>所属比较符分组：点 ✕ 或点击标签编辑时只修改这一组，不影响其它比较符的同名条件行。</summary>
        public ConditionChipGroupViewModel? Group { get; }

        public string NameEn => Entry.NameEn;

        public bool ShowChinese { get; set; }

        public string Display => ShowChinese ? Entry.NameCn : Entry.NameEn;

        public string EnglishName => Entry.NameEn;

        public bool IsUnknown => Entry.IsUnknown;

        public bool IsRemoved => Entry.IsRemoved;

        public string ToolTipText => (string.IsNullOrEmpty(Entry.ClassCn)
            ? $"{Entry.NameCn}（{Entry.NameEn}）"
            : $"{Entry.NameCn}（{Entry.NameEn}）\n类别：{Entry.ClassCn}（{Entry.ClassEn}）")
            + (Entry.IsRemoved ? "\n⚠ 在官方 Removed 清单中：请确认当前版本是否仍掉落（部分旧基底仍用于特定传奇）。" : string.Empty)
            + (Group != null ? "\n点击标签可编辑本比较符组；点 ✕ 只从本组移除这一项。" : "\n点击标签可编辑；点 ✕ 移除这一项。");

        public void RefreshDisplay()
        {
            RaisePropertyChanged(nameof(Display));
        }
    }
}
