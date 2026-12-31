using System;
using System.IO;
using System.Linq;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.Tests
{
    public class ItemDatabaseTests
    {
        private static ItemDatabase CreateDatabase()
        {
            var userFile = Path.Combine(Path.GetTempPath(), "poe2-items-" + Guid.NewGuid().ToString("N") + ".json");
            return ItemDatabase.Load(AppContext.BaseDirectory, userFile);
        }

        [Fact]
        public void 内置映射表中英双向可查()
        {
            var database = CreateDatabase();

            Assert.True(database.ItemCount > 100);

            var divine = database.Lookup("Divine Orb");
            Assert.False(divine.IsUnknown);
            Assert.Equal("神圣石", divine.NameCn);
            Assert.Equal("可堆叠通货", divine.ClassCn);

            var byChinese = database.TryLookupChinese("混沌石");
            Assert.NotNull(byChinese);
            Assert.Equal("Chaos Orb", byChinese!.NameEn);

            Assert.Equal("通货", database.ChineseClassName("Currency"));
            Assert.Equal("Currency", database.EnglishClassName("通货"));
            Assert.Equal("通货", database.Lookup("Mystery Leaguestone").ClassCn);
        }

        [Fact]
        public void 传奇数据可按名称与基底查询()
        {
            var database = CreateDatabase();

            Assert.True(database.UniqueCount > 400, $"传奇数量偏少：{database.UniqueCount}");

            var headhunter = database.Uniques.First(u => u.NameEn == "Headhunter");
            Assert.Equal("猎首", headhunter.NameCn);
            Assert.Equal("Heavy Belt", headhunter.BaseEn);
            Assert.Equal("重革腰带", headhunter.BaseCn);

            var belts = database.UniquesForBase("Heavy Belt");
            Assert.Contains(belts, u => u.NameEn == "Headhunter");
            Assert.Contains(belts, u => u.NameEn == "Waistgate");

            Assert.Equal("Utility Belt", database.Uniques.First(u => u.NameEn == "Mageblood").BaseEn);

            Assert.Contains(database.SearchUniques("猎首"), u => u.NameEn == "Headhunter");
            Assert.Contains(database.SearchUniques("重革腰带"), u => u.BaseEn == "Heavy Belt");
            Assert.All(database.SearchUniques(null, "Belts"), u => Assert.Equal("Belts", u.ClassEn));
        }

        [Fact]
        public void 每件传奇的基底都能在物品表里找到()
        {
            var database = CreateDatabase();

            var missing = database.Uniques
                .Where(u => database.Lookup(u.BaseEn).IsUnknown)
                .Select(u => u.NameEn + " -> " + u.BaseEn)
                .ToList();

            Assert.Empty(missing);
        }

        [Fact]
        public void 物品库已覆盖全部主要类型()
        {
            var database = CreateDatabase();

            Assert.True(database.ItemCount > 2000, $"物品数偏少：{database.ItemCount}");
            Assert.Contains(database.Classes, c => c.En == "Body Armours" && c.Cn == "护甲");
            Assert.Contains(database.Classes, c => c.En == "Augment" && c.Cn == "增幅器");
            Assert.Contains(database.Classes, c => c.En == "Tablet" && c.Cn == "石板");
            Assert.Contains(database.Classes, c => c.En == "Stackable Currency" && c.Cn == "可堆叠通货");
        }

        [Fact]
        public void 数据版本与1点0新增内容一致()
        {
            var database = CreateDatabase();

            Assert.Equal("1.0", database.Version);
            Assert.True(database.UniqueCount > 500, $"传奇数量偏少：{database.UniqueCount}");

            var crimsonIron = database.Lookup("Crimson Iron");
            Assert.Equal("赤红之铁", crimsonIron.NameCn);
            Assert.Equal("Stackable Currency", crimsonIron.ClassEn);
            Assert.False(database.Lookup("Sanguar Resin").IsUnknown);
            Assert.False(database.Lookup("Sanguar Thread").IsUnknown);
            Assert.False(database.Lookup("Sanguar Oil").IsUnknown);

            Assert.Equal("Tower Shields", database.Lookup("Splintered Tower Shield").ClassEn);
            Assert.Equal("塔盾", database.ChineseClassName("Tower Shields"));
            Assert.Equal("Crest Shields", database.Lookup("Blazon Crest Shield").ClassEn);
            Assert.Equal("纹章盾", database.ChineseClassName("Crest Shields"));
            Assert.Equal("Targes", database.Lookup("Hardwood Targe").ClassEn);
            Assert.Equal("圆盾", database.ChineseClassName("Targes"));
            Assert.Equal("Traps", database.Lookup("Jaw Trap").ClassEn);
            Assert.Equal("陷阱", database.ChineseClassName("Traps"));

            var coin = database.Lookup("Prospero's Coin");
            Assert.Equal("普洛斯彼罗的硬币", coin.NameCn);
            Assert.Equal("硬币", coin.ClassCn);

            Assert.Contains(database.Uniques, u => u.NameEn == "Echo of Kalandra");
            Assert.DoesNotContain(database.Classes, c => c.En == "Shields");
            Assert.DoesNotContain(database.Classes, c => c.En == "Rune" || c.En == "Soul Core");
        }

        [Fact]
        public void 新版样例过滤器的类别与物品都能在1点0数据中找到()
        {
            var database = CreateDatabase();
            var classNames = database.Classes.Select(c => c.En).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var document = FilterParser.Parse(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "xx-1.0.filter")), null);

            Assert.True(document.RuleCount > 40, $"规则数偏少：{document.RuleCount}");

            foreach (var rule in document.Rules)
            {
                var classes = rule.FindCondition("Class")?.Values.ToList() ?? new System.Collections.Generic.List<string>();
                Assert.All(classes, c => Assert.Contains(c, classNames));

                var bases = rule.FindCondition("BaseType")?.Values.ToList() ?? new System.Collections.Generic.List<string>();
                Assert.All(bases, b => Assert.False(database.Lookup(b).IsUnknown, $"未收录：{b}"));

                if (classes.Count > 0)
                {
                    foreach (var entry in bases.Select(b => database.Lookup(b)))
                    {
                        Assert.Contains(entry.ClassEn, classes);
                    }
                }
            }
        }

        [Fact]
        public void 校验服务会提示1点0已拆分的Shields类别()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Class \"Shields\"\n    BaseType \"Splintered Tower Shield\"\n    SetTextColor 1 2 3 4\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning
                && i.Message.Contains("Shields") && i.Message.Contains("Tower Shields"));
        }

        [Fact]
        public void 数据表结构完整()
        {
            var database = CreateDatabase();
            var classNames = database.Classes.Select(c => c.En).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in database.Search(null))
            {
                Assert.False(string.IsNullOrWhiteSpace(item.NameEn));
                Assert.False(string.IsNullOrWhiteSpace(item.NameCn));
                Assert.True(classNames.Contains(item.ClassEn), $"类别缺失：{item.NameEn} -> {item.ClassEn}");
                Assert.True(seenItems.Add(item.NameEn), $"基底重复：{item.NameEn}");
            }

            var seenUniques = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var unique in database.Uniques)
            {
                Assert.False(string.IsNullOrWhiteSpace(unique.NameCn));
                Assert.True(seenUniques.Add(unique.NameEn), $"传奇重复：{unique.NameEn}");
                Assert.True(classNames.Contains(unique.ClassEn), $"传奇类别缺失：{unique.NameEn}");
                Assert.False(database.Lookup(unique.BaseEn).IsUnknown, $"传奇基底不存在：{unique.NameEn} -> {unique.BaseEn}");
            }
        }

        [Fact]
        public void 未收录物品返回占位条目且不丢失原名()
        {
            var database = CreateDatabase();

            var unknown = database.Lookup("Some Unknown Base");
            Assert.True(unknown.IsUnknown);
            Assert.Equal("Some Unknown Base", unknown.NameEn);
        }

        [Fact]
        public void 样例过滤器中的物品名大多能翻译为中文()
        {
            var database = CreateDatabase();
            var document = FilterParser.Parse(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "xx-0.4.filter")), null);

            var names = document.Rules
                .SelectMany(r => r.Conditions.Where(c => c.Keyword == "BaseType"))
                .SelectMany(c => c.Values)
                .Distinct()
                .ToList();

            var translated = names.Count(n => !database.Lookup(n).IsUnknown);

            Assert.True(translated >= names.Count * 0.9,
                $"仅翻译了 {translated}/{names.Count} 个物品名");
        }

        [Fact]
        public void 搜索支持中文英文与类别()
        {
            var database = CreateDatabase();

            Assert.Contains(database.Search("神圣"), e => e.NameEn == "Divine Orb");
            Assert.Contains(database.Search("Divine"), e => e.NameEn == "Divine Orb");
            Assert.All(database.Search(null, "Omen"), e => Assert.Equal("Omen", e.ClassEn));
        }

        [Fact]
        public void 补录条目写入用户文件并覆盖内置条目()
        {
            var database = CreateDatabase();
            var userFile = database.UserFilePath!;

            database.AddOrUpdateUserItem("Divine Orb", "神圣宝珠", "Currency");

            Assert.Equal("神圣宝珠", database.Lookup("Divine Orb").NameCn);
            Assert.True(File.Exists(userFile));

            var reloaded = ItemDatabase.Load(AppContext.BaseDirectory, userFile);
            Assert.Equal("神圣宝珠", reloaded.Lookup("Divine Orb").NameCn);

            File.Delete(userFile);
        }

        [Fact]
        public void 重复补录同一物品会更新用户文件而不是保留旧值()
        {
            var database = CreateDatabase();
            var userFile = database.UserFilePath!;

            try
            {
                database.AddOrUpdateUserItem("Divine Orb", "神圣宝珠", "Currency");
                database.AddOrUpdateUserItem("Divine Orb", "神圣之石", "Currency");

                var reloaded = ItemDatabase.Load(AppContext.BaseDirectory, userFile);
                Assert.Equal("神圣之石", reloaded.Lookup("Divine Orb").NameCn);
            }
            finally
            {
                if (File.Exists(userFile))
                {
                    File.Delete(userFile);
                }
            }
        }

        [Fact]
        public void 校验服务能发现非法字体大小且不误报标准比较符()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Class == \"Currency\"\n    ItemLevel >= 80\n    SetFontSize 99\n    SetBorderColor 300 0 0 255\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.Contains(issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("字体大小"));
            Assert.Contains(issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("边框颜色"));
            Assert.DoesNotContain(issues, i => i.Message.Contains("非标准比较符"));
        }

        [Fact]
        public void Currency保留特殊类别不误报废弃而Shields仍提示拆分且未收录基底去重()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Class \"Currency\"\n\nShow\n    Class \"Shields\"\n\nShow\n    BaseType == \"Totally Unknown Orb XYZ\"\n\nShow\n    BaseType == \"Totally Unknown Orb XYZ\"\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.DoesNotContain(issues, i => i.Message.Contains("类别「Currency」"));
            Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("Shields") && i.Message.Contains("已废弃"));
            Assert.Single(issues.Where(i => i.Message.Contains("Totally Unknown Orb XYZ")));
        }

        [Fact]
        public void 无条件启用规则给出通配警告而停用草稿不报()
        {
            var database = CreateDatabase();
            const string text = "Show\n    SetFontSize 36\n\n# Show\n#   SetFontSize 36\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.Single(issues.Where(i => i.Message.Contains("没有任何过滤条件")));
        }

        [Fact]
        public void 音效音量校验统一为0到300()
        {
            var database = CreateDatabase();
            var document = FilterParser.Parse("Show\n    BaseType == \"Gold\"\n    CustomAlertSound \"a.mp3\" 350\n", null);
            var issues = ValidationService.Validate(document, database, null);
            Assert.Contains(issues, i => i.Message.Contains("0-300"));

            var ok = FilterParser.Parse("Show\n    BaseType == \"Gold\"\n    CustomAlertSound \"a.mp3\" 300\n", null);
            Assert.DoesNotContain(ValidationService.Validate(ok, database, null), i => i.Message.Contains("0-300"));
        }

        [Fact]
        public void 多类别规则中的物品只要命中任一类别就不误报()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Class \"Currency\" \"Belts\"\n    BaseType \"Heavy Belt\"\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.DoesNotContain(issues, i => i.Message.Contains("与本规则中的类别不一致"));
        }

        [Fact]
        public void 未知类别会给出警告()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Class \"HelmetXYZ\"\n    BaseType \"Heavy Belt\"\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("HelmetXYZ"));
        }

        [Fact]
        public void 重复条件会提示合并()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Class \"Currency\"\n    Class \"Belts\"\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("重复出现"));
        }

        [Fact]
        public void 新增的1点0条件与Sockets写法可被识别()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Sockets >= 3\n    UnidentifiedItemTier >= 3\n    TwiceCorrupted True\n    AlwaysShow True\n    HasVaalUniqueMod True\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.DoesNotContain(issues, i => i.Message.Contains("未识别"));
            Assert.Contains(document.Rules.Single().Conditions, c => c.Keyword == "Sockets" && c.Values.Contains("3") && c.Op == CompareOp.GreaterOrEqual);
        }

        [Fact]
        public void Sockets条件值是非法文本时会给出警告()
        {
            var database = CreateDatabase();
            const string text = "Show\n    Sockets \"xyz\"\n";
            var document = FilterParser.Parse(text, null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("Sockets"));
        }

        [Fact]
        public void 中文重名条目会全部保留并可查询()
        {
            var database = CreateDatabase();

            var entries = database.LookupChinese("隐士束衣");

            Assert.Equal(2, entries.Count);
            Assert.Contains(entries, e => e.NameEn == "Anchorite Garb");
            Assert.Contains(entries, e => e.NameEn == "Hermit Garb");
            Assert.NotNull(database.TryLookupChinese("隐士束衣"));
        }

        [Fact]
        public void 补录同名中文条目会覆盖旧条目的中文索引()
        {
            var database = CreateDatabase();
            var userFile = database.UserFilePath!;

            try
            {
                database.AddOrUpdateUserItem("Anchorite Garb", "自定义束衣", "Body Armours");
                Assert.Single(database.LookupChinese("自定义束衣"));
                Assert.DoesNotContain(database.LookupChinese("隐士束衣"), e => e.NameEn == "Anchorite Garb");

                database.AddOrUpdateUserItem("Anchorite Garb", "另一件束衣", "Body Armours");
                Assert.Empty(database.LookupChinese("自定义束衣"));
                Assert.Single(database.LookupChinese("另一件束衣"));
            }
            finally
            {
                if (File.Exists(userFile))
                {
                    File.Delete(userFile);
                }
            }
        }

        [Fact]
        public void 新版样例过滤器不再触发未识别条件警告()
        {
            var database = CreateDatabase();
            var document = FilterParser.Parse(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "xx-1.0.filter")), null);

            var issues = ValidationService.Validate(document, database, null);

            Assert.DoesNotContain(issues, i => i.Message.Contains("未识别"));
            Assert.DoesNotContain(issues, i => i.Message.Contains("Sockets"));
        }
    }
}
