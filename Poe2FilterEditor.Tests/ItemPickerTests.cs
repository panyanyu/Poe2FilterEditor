using System;
using System.IO;
using System.Linq;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;
using Poe2FilterEditor.ViewModels;

namespace Poe2FilterEditor.Tests
{
    public class ItemPickerTests
    {
        private static ItemDatabase CreateDatabase() =>
            ItemDatabase.Load(AppContext.BaseDirectory,
                Path.Combine(Path.GetTempPath(), "poe2-picker-" + Guid.NewGuid().ToString("N") + ".json"));

        [Fact]
        public void 传奇选择器可按中文名搜索并多选()
        {
            var vm = new ItemPickerViewModel(CreateDatabase(), PickerMode.Uniques);

            Assert.Equal("添加传奇物品", vm.Title);
            Assert.False(vm.ShowCustomEntry);
            Assert.True(vm.Rows.Count > 400);

            vm.SearchText = "猎首";
            var row = Assert.Single(vm.Rows);
            Assert.True(row.IsUnique);
            Assert.Equal("猎首", row.Display);

            row.IsSelected = true;
            var picked = Assert.Single(vm.PickedUniques);
            Assert.Equal("Heavy Belt", picked.BaseEn);
        }

        [Fact]
        public void 传奇选择器可按类别筛选()
        {
            var vm = new ItemPickerViewModel(CreateDatabase(), PickerMode.Uniques);
            vm.SelectedClassFilter = vm.ClassFilters.First(c => c.En == "Belts");

            Assert.All(vm.Rows, r => Assert.Equal("Belts", r.Unique!.ClassEn));
            Assert.Contains(vm.Rows, r => r.Unique!.NameEn == "Headhunter");
        }

        [Fact]
        public void 切换搜索与类别后已勾选的条目不丢失()
        {
            var vm = new ItemPickerViewModel(CreateDatabase(), PickerMode.Items);

            vm.SearchText = "Divine Orb";
            vm.Rows.First(r => r.Item!.NameEn == "Divine Orb").IsSelected = true;

            vm.SearchText = "Chaos Orb";
            vm.Rows.First(r => r.Item!.NameEn == "Chaos Orb").IsSelected = true;
            Assert.Equal(2, vm.SelectedCount);

            // 切到完全不同的筛选，之前的勾选仍然保留
            vm.SearchText = string.Empty;
            vm.SelectedClassFilter = vm.ClassFilters.First(c => c.En == "Augment");

            Assert.Equal(2, vm.SelectedCount);
            var picked = vm.PickedItems;
            Assert.Equal(2, picked.Count);
            Assert.Contains(picked, i => i.NameEn == "Divine Orb");
            Assert.Contains(picked, i => i.NameEn == "Chaos Orb");
        }

        [Fact]
        public void 取消当前不影响隐藏的已选而清空已选清掉全部()
        {
            var vm = new ItemPickerViewModel(CreateDatabase(), PickerMode.Items);

            vm.SearchText = "Divine Orb";
            vm.Rows.First(r => r.Item!.NameEn == "Divine Orb").IsSelected = true;
            vm.SearchText = "Chaos Orb";
            vm.Rows.First(r => r.Item!.NameEn == "Chaos Orb").IsSelected = true;
            Assert.Equal(2, vm.SelectedCount);

            // 「取消当前」只取消当前筛选可见的 Chaos Orb，隐藏起来的 Divine Orb 保留
            vm.ClearSelectionCommand.Execute(null);
            Assert.Equal(1, vm.SelectedCount);
            Assert.Single(vm.PickedItems, i => i.NameEn == "Divine Orb");

            vm.ClearAllSelectionCommand.Execute(null);
            Assert.Equal(0, vm.SelectedCount);
            Assert.Empty(vm.PickedItems);
        }

        [Fact]
        public void 管理模式预勾选已有物品含未收录名称并允许清空()
        {
            var vm = new ItemPickerViewModel(CreateDatabase(), PickerMode.Items,
                new[] { "Divine Orb", "Unmapped Custom Orb XYZ" }, manageExisting: true);

            Assert.Equal("管理规则物品", vm.Title);
            Assert.Equal(2, vm.SelectedCount);
            Assert.Equal(2, vm.PickedItems.Count);
            Assert.Contains(vm.PickedItems, i => i.NameEn == "Unmapped Custom Orb XYZ" && i.IsUnknown);

            // 未收录的已选物品也会出现在可见列表顶部，不会隐形残留
            Assert.Contains(vm.Rows, r => r.Item!.NameEn == "Unmapped Custom Orb XYZ" && r.IsSelected);

            vm.ClearAllSelection();
            Assert.Empty(vm.PickedItems);
        }

        [Fact]
        public void 搜索回车可以勾选当前第一条结果()
        {
            var vm = new ItemPickerViewModel(CreateDatabase(), PickerMode.Items) { SearchText = "Divine Orb" };
            Assert.True(vm.ToggleFirstVisibleRow());
            Assert.True(vm.Rows[0].IsSelected);
            Assert.Contains(vm.PickedItems, i => i.NameEn == "Divine Orb");
        }

        [Fact]
        public void 物品选择器仍然可以补录未收录名称()
        {
            var database = CreateDatabase();
            var before = database.ItemCount;
            var vm = new ItemPickerViewModel(database, PickerMode.Items)
            {
                NewNameEn = "Custom Test Orb",
                NewNameCn = "测试宝珠"
            };

            vm.AddCustom();

            var entry = Assert.Single(database.Search("Custom Test Orb"));
            Assert.Equal("测试宝珠", entry.NameCn);
            Assert.Equal(before + 1, database.ItemCount);

            if (File.Exists(database.UserFilePath))
            {
                File.Delete(database.UserFilePath!);
            }
        }
    }
}
