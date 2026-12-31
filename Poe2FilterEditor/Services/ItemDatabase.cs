using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Poe2FilterEditor.Models;

namespace Poe2FilterEditor.Services
{
    public sealed class ClassEntry
    {
        public ClassEntry(string en, string cn)
        {
            En = en;
            Cn = string.IsNullOrWhiteSpace(cn) ? en : cn;
        }

        public string En { get; }

        public string Cn { get; }

        public string Display => string.Equals(En, Cn, StringComparison.OrdinalIgnoreCase) ? Cn : $"{Cn}（{En}）";

        public override string ToString() => Display;
    }

    /// <summary>
    /// 物品中英映射数据库：内置 items.json（外部文件或嵌入资源兜底）+ 用户覆盖 items.user.json。
    /// </summary>
    public sealed class ItemDatabase
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly Dictionary<string, ItemEntry> _byEnglishName = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<ItemEntry>> _byChineseName = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ClassEntry> _classes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ClassEntry> _userClasses = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<ItemEntry> _userEntries = new();
        private readonly List<UniqueEntry> _uniques = new();
        private readonly List<UniqueEntry> _userUniques = new();
        private readonly Dictionary<string, List<UniqueEntry>> _uniquesByBase = new(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyList<ClassEntry>? _classesCache;

        public ItemDatabase(string? userFilePath)
        {
            UserFilePath = userFilePath;
        }

        public string? UserFilePath { get; }

        public string? Version { get; private set; }

        public string? Source { get; private set; }

        public List<string> LoadWarnings { get; } = new();

        public int ItemCount => _byEnglishName.Count;

        public int UniqueCount => _uniques.Count;

        public IReadOnlyList<UniqueEntry> Uniques => _uniques;

        public IReadOnlyList<ClassEntry> Classes =>
            _classesCache ??= _classes.Values.OrderBy(c => c.Cn, StringComparer.CurrentCulture).ToList();

        public static ItemDatabase Load(string appDirectory, string? userFilePath)
        {
            var database = new ItemDatabase(userFilePath);

            var candidates = new[]
            {
                Path.Combine(appDirectory, "Resources", "items.json"),
                Path.Combine(appDirectory, "items.json")
            };

            var builtIn = candidates.FirstOrDefault(File.Exists);
            try
            {
                if (builtIn != null)
                {
                    database.MergeFromFile(builtIn, false);
                }
                else if (!database.MergeEmbeddedBuiltIn())
                {
                    database.LoadWarnings.Add("未找到内置物品映射 Resources/items.json，物品将无法显示中文名。");
                }
            }
            catch (Exception ex)
            {
                database.LoadWarnings.Add($"内置映射表读取失败：{ex.Message}");
            }

            if (!string.IsNullOrWhiteSpace(userFilePath) && File.Exists(userFilePath))
            {
                try
                {
                    database.MergeFromFile(userFilePath!, true);
                }
                catch (Exception ex)
                {
                    // 用户文件损坏不能让整个程序无法启动；备份隔离后继续使用内置表。
                    database.LoadWarnings.Add($"用户映射文件读取失败，已忽略该文件并继续使用内置映射：{ex.Message}");
                    try
                    {
                        var backup = userFilePath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak";
                        File.Copy(userFilePath, backup, overwrite: false);
                    }
                    catch
                    {
                        // 备份失败只记录警告
                    }
                }
            }

            return database;
        }

        private bool MergeEmbeddedBuiltIn()
        {
            var assembly = typeof(ItemDatabase).Assembly;
            var resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("Resources.items.json", StringComparison.OrdinalIgnoreCase));
            if (resourceName == null)
            {
                return false;
            }

            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream == null)
            {
                return false;
            }

            var dto = JsonSerializer.Deserialize<ItemsFileDto>(stream, JsonOptions);
            if (dto == null)
            {
                return false;
            }

            ApplyDto(dto, markAsUser: false);
            return true;
        }

        private static ItemsFileDto ReadDto(string path)
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<ItemsFileDto>(json, JsonOptions)
                   ?? throw new InvalidDataException("映射 JSON 内容为空或格式不正确。");
        }

        /// <summary>合并映射文件；markAsUser 为 true 时写入用户条目集合（不落盘，落盘请用 ImportUserMappingFile / SaveUserEntries）。</summary>
        public int MergeFromFile(string path, bool markAsUser)
        {
            var dto = ReadDto(path);
            ApplyDto(dto, markAsUser);
            return CountValidItems(dto);
        }

        /// <summary>
        /// 事务导入外部用户映射：先把合并后的完整用户表（含自定义类别和传奇）原子写盘，成功后再更新内存。
        /// 返回本次文件中有效物品条数。
        /// </summary>
        public int ImportUserMappingFile(string path)
        {
            var incoming = ReadDto(path);
            if (string.IsNullOrWhiteSpace(UserFilePath))
            {
                throw new InvalidOperationException("未配置用户映射文件路径，无法导入。");
            }

            var candidate = BuildUserDto(
                _userEntries,
                _userClasses.Values,
                _userUniques,
                MergeUserItems(_userEntries, incoming.Items),
                MergeUserClasses(_userClasses.Values, incoming.Classes),
                MergeUserUniques(_userUniques, incoming.Uniques));

            WriteDtoAtomic(UserFilePath, candidate);
            ApplyDto(incoming, markAsUser: true);
            return CountValidItems(incoming);
        }

        private static int CountValidItems(ItemsFileDto dto) =>
            (dto.Items ?? new List<ItemDto>()).Count(i => !string.IsNullOrWhiteSpace(i.En));

        private static List<ItemDto> MergeUserItems(IEnumerable<ItemEntry> current, List<ItemDto>? incoming)
        {
            var result = current.Select(e => new ItemDto
            {
                En = e.NameEn,
                Cn = e.NameCn,
                Class = e.ClassEn,
                Unique = e.IsUnique,
                Removed = e.IsRemoved
            }).ToList();

            foreach (var item in incoming ?? Enumerable.Empty<ItemDto>())
            {
                if (string.IsNullOrWhiteSpace(item.En))
                {
                    continue;
                }

                var index = result.FindIndex(r => r.En.Equals(item.En.Trim(), StringComparison.OrdinalIgnoreCase));
                var copy = new ItemDto { En = item.En.Trim(), Cn = item.Cn, Class = item.Class, Unique = item.Unique, Removed = item.Removed };
                if (index >= 0)
                {
                    result[index] = copy;
                }
                else
                {
                    result.Add(copy);
                }
            }

            return result;
        }

        private static List<ClassDto> MergeUserClasses(IEnumerable<ClassEntry> current, List<ClassDto>? incoming)
        {
            var result = current.Select(c => new ClassDto { En = c.En, Cn = c.Cn }).ToList();
            foreach (var cls in incoming ?? Enumerable.Empty<ClassDto>())
            {
                if (string.IsNullOrWhiteSpace(cls.En))
                {
                    continue;
                }

                var index = result.FindIndex(r => r.En.Equals(cls.En.Trim(), StringComparison.OrdinalIgnoreCase));
                var copy = new ClassDto { En = cls.En.Trim(), Cn = cls.Cn };
                if (index >= 0)
                {
                    result[index] = copy;
                }
                else
                {
                    result.Add(copy);
                }
            }

            return result;
        }

        private static List<UniqueDto> MergeUserUniques(IEnumerable<UniqueEntry> current, List<UniqueDto>? incoming)
        {
            var result = current.Select(u => new UniqueDto
            {
                En = u.NameEn,
                Cn = u.NameCn,
                Base = u.BaseEn,
                BaseCn = u.BaseCn
            }).ToList();

            foreach (var unique in incoming ?? Enumerable.Empty<UniqueDto>())
            {
                if (string.IsNullOrWhiteSpace(unique.En) || string.IsNullOrWhiteSpace(unique.Base))
                {
                    continue;
                }

                var index = result.FindIndex(r => r.En.Equals(unique.En.Trim(), StringComparison.OrdinalIgnoreCase));
                var copy = new UniqueDto
                {
                    En = unique.En.Trim(),
                    Cn = unique.Cn,
                    Base = unique.Base.Trim(),
                    BaseCn = unique.BaseCn
                };
                if (index >= 0)
                {
                    result[index] = copy;
                }
                else
                {
                    result.Add(copy);
                }
            }

            return result;
        }

        private ItemsFileDto BuildUserDto(
            IEnumerable<ItemEntry> items, IEnumerable<ClassEntry> classes, IEnumerable<UniqueEntry> uniques,
            List<ItemDto>? overrideItems = null, List<ClassDto>? overrideClasses = null, List<UniqueDto>? overrideUniques = null)
        {
            var itemDtos = overrideItems ?? MergeUserItems(items, null);
            var classDtos = overrideClasses ?? MergeUserClasses(classes, null);
            var uniqueDtos = overrideUniques ?? MergeUserUniques(uniques, null);

            // 物品引用到的自定义类别若没有显式中文名，补齐当前类别表中文名。
            var knownClassNames = new HashSet<string>(classDtos.Select(c => c.En), StringComparer.OrdinalIgnoreCase);
            foreach (var clsEn in itemDtos.Select(i => i.Class).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (knownClassNames.Add(clsEn!))
                {
                    var en = clsEn!;
                    classDtos.Add(new ClassDto { En = en, Cn = ChineseClassName(en) });
                }
            }

            return new ItemsFileDto
            {
                Version = Version,
                Source = "用户自定义映射",
                Classes = classDtos,
                Items = itemDtos,
                Uniques = uniqueDtos
            };
        }

        private void ApplyDto(ItemsFileDto dto, bool markAsUser)
        {
            // 用户文件只补充/覆盖用户映射，不改写内置库的 Version / Source 摘要。
            if (!markAsUser && string.IsNullOrEmpty(Version))
            {
                Version = dto.Version ?? Version;
                Source = dto.Source ?? Source;
            }

            foreach (var cls in dto.Classes ?? Enumerable.Empty<ClassDto>())
            {
                if (string.IsNullOrWhiteSpace(cls.En))
                {
                    continue;
                }

                UpsertClass(new ClassEntry(cls.En.Trim(), cls.Cn ?? cls.En));
                if (markAsUser)
                {
                    _userClasses[cls.En.Trim()] = new ClassEntry(cls.En.Trim(), cls.Cn ?? cls.En);
                }
            }

            foreach (var item in dto.Items ?? Enumerable.Empty<ItemDto>())
            {
                if (string.IsNullOrWhiteSpace(item.En))
                {
                    continue;
                }

                var nameEn = item.En.Trim();
                var classEn = item.Class?.Trim() ?? string.Empty;
                if (classEn.Length > 0 && !_classes.ContainsKey(classEn))
                {
                    UpsertClass(new ClassEntry(classEn, classEn));
                }

                // 用户表未显式写 removed 时保留内置表已有的官方移除标记，导入旧格式用户 JSON 不会洗掉该元数据。
                var isRemoved = item.Removed || (markAsUser && Lookup(nameEn).IsRemoved);
                var entry = new ItemEntry(nameEn, item.Cn ?? nameEn, classEn, ChineseClassName(classEn), item.Unique, false, isRemoved);
                Register(entry, markAsUser);
            }

            foreach (var unique in dto.Uniques ?? Enumerable.Empty<UniqueDto>())
            {
                if (string.IsNullOrWhiteSpace(unique.En) || string.IsNullOrWhiteSpace(unique.Base))
                {
                    continue;
                }

                var baseEntry = Lookup(unique.Base.Trim());
                var entry = new UniqueEntry(unique.En.Trim(), unique.Cn ?? unique.En, unique.Base.Trim(),
                    unique.BaseCn ?? baseEntry.NameCn, baseEntry.ClassEn);

                UpsertByName(_uniques, entry, u => u.NameEn);
                if (markAsUser)
                {
                    UpsertByName(_userUniques, entry, u => u.NameEn);
                }
            }

            RebuildUniqueIndex();
        }

        private static void UpsertByName<T>(List<T> list, T value, Func<T, string> keySelector) where T : class
        {
            var key = keySelector(value);
            var index = list.FindIndex(item => keySelector(item).Equals(key, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                list[index] = value;
            }
            else
            {
                list.Add(value);
            }
        }

        private void UpsertClass(ClassEntry entry)
        {
            _classes[entry.En] = entry;
            _classesCache = null;
        }

        private void RebuildUniqueIndex()
        {
            _uniquesByBase.Clear();
            foreach (var unique in _uniques)
            {
                if (!_uniquesByBase.TryGetValue(unique.BaseEn, out var list))
                {
                    list = new List<UniqueEntry>();
                    _uniquesByBase[unique.BaseEn] = list;
                }

                list.Add(unique);
            }
        }

        public IEnumerable<UniqueEntry> SearchUniques(string? query, string? classEn = null)
        {
            IEnumerable<UniqueEntry> source = _uniques;

            if (!string.IsNullOrWhiteSpace(classEn))
            {
                source = source.Where(u => u.ClassEn.Equals(classEn, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                var q = query.Trim();
                source = source.Where(u => u.Matches(q));
            }

            return source.OrderBy(u => u.NameCn, StringComparer.CurrentCulture);
        }

        public IReadOnlyList<UniqueEntry> UniquesForBase(string baseEn)
        {
            if (string.IsNullOrWhiteSpace(baseEn))
            {
                return Array.Empty<UniqueEntry>();
            }

            return _uniquesByBase.TryGetValue(baseEn, out var list)
                ? list.OrderBy(u => u.NameCn, StringComparer.CurrentCulture).ToList()
                : Array.Empty<UniqueEntry>();
        }

        public IReadOnlyList<UniqueEntry> UniquesForBases(IEnumerable<string> baseNames)
        {
            var result = new List<UniqueEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var baseName in baseNames)
            {
                foreach (var unique in UniquesForBase(baseName))
                {
                    if (seen.Add(unique.NameEn))
                    {
                        result.Add(unique);
                    }
                }
            }

            return result;
        }

        private void Register(ItemEntry entry, bool isUser)
        {
            if (_byEnglishName.TryGetValue(entry.NameEn, out var existing))
            {
                RemoveChineseIndex(existing);
                _byEnglishName.Remove(entry.NameEn);
            }

            _byEnglishName[entry.NameEn] = entry;
            if (!string.IsNullOrWhiteSpace(entry.NameCn))
            {
                if (!_byChineseName.TryGetValue(entry.NameCn, out var list))
                {
                    list = new List<ItemEntry>();
                    _byChineseName[entry.NameCn] = list;
                }

                list.RemoveAll(e => e.NameEn.Equals(entry.NameEn, StringComparison.OrdinalIgnoreCase));
                list.Insert(0, entry);
            }

            if (isUser)
            {
                UpsertByName(_userEntries, entry, e => e.NameEn);
            }
        }

        private void RemoveChineseIndex(ItemEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.NameCn)
                || !_byChineseName.TryGetValue(entry.NameCn, out var list))
            {
                return;
            }

            list.RemoveAll(e => e.NameEn.Equals(entry.NameEn, StringComparison.OrdinalIgnoreCase));
            if (list.Count == 0)
            {
                _byChineseName.Remove(entry.NameCn);
            }
        }

        public bool HasClass(string classNameOrEn)
        {
            if (string.IsNullOrWhiteSpace(classNameOrEn))
            {
                return false;
            }

            return _classes.Values.Any(c =>
                c.En.Equals(classNameOrEn, StringComparison.OrdinalIgnoreCase)
                || c.Cn.Equals(classNameOrEn, StringComparison.OrdinalIgnoreCase));
        }

        public string ChineseClassName(string classEn)
        {
            if (string.IsNullOrWhiteSpace(classEn))
            {
                return string.Empty;
            }

            return _classes.TryGetValue(classEn, out var cls) ? cls.Cn : classEn;
        }

        public string EnglishClassName(string className)
        {
            var match = _classes.Values.FirstOrDefault(c =>
                c.Cn.Equals(className, StringComparison.OrdinalIgnoreCase) || c.En.Equals(className, StringComparison.OrdinalIgnoreCase));
            return match?.En ?? className;
        }

        public ItemEntry Lookup(string nameEn)
        {
            if (string.IsNullOrWhiteSpace(nameEn))
            {
                return new ItemEntry(string.Empty, string.Empty, string.Empty, string.Empty);
            }

            if (_byEnglishName.TryGetValue(nameEn, out var entry))
            {
                return entry;
            }

            return new ItemEntry(nameEn, nameEn, string.Empty, string.Empty, false, true);
        }

        public ItemEntry? TryLookupChinese(string nameCn) =>
            _byChineseName.TryGetValue(nameCn, out var list) && list.Count > 0 ? list[0] : null;

        public IReadOnlyList<ItemEntry> LookupChinese(string nameCn) =>
            _byChineseName.TryGetValue(nameCn, out var list) ? list.ToList() : Array.Empty<ItemEntry>();

        public IEnumerable<ItemEntry> Search(string? query, string? classEn = null, bool includeRemoved = true)
        {
            IEnumerable<ItemEntry> source = _byEnglishName.Values;

            if (!includeRemoved)
            {
                source = source.Where(e => !e.IsRemoved);
            }

            if (!string.IsNullOrWhiteSpace(classEn))
            {
                source = source.Where(e => e.ClassEn.Equals(classEn, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                var q = query.Trim();
                source = source.Where(e => e.Matches(q));
            }

            return source
                .OrderBy(e => e.IsRemoved)
                .ThenByDescending(e => e.IsUnique)
                .ThenBy(e => e.NameCn, StringComparer.CurrentCulture);
        }

        /// <summary>补录或修正一条映射：先原子写用户文件，成功后更新内存；写盘失败不改变内存。</summary>
        public void AddOrUpdateUserItem(string nameEn, string nameCn, string classEn)
        {
            if (string.IsNullOrWhiteSpace(nameEn))
            {
                throw new ArgumentException("英文内部名不能为空。", nameof(nameEn));
            }

            nameEn = nameEn.Trim();
            classEn = classEn?.Trim() ?? string.Empty;
            var effectiveCn = string.IsNullOrWhiteSpace(nameCn) ? nameEn : nameCn.Trim();
            var entry = new ItemEntry(nameEn, effectiveCn, classEn, ChineseClassName(classEn), false, false, Lookup(nameEn).IsRemoved);

            if (!string.IsNullOrWhiteSpace(UserFilePath))
            {
                var candidateItems = _userEntries
                    .Where(e => !e.NameEn.Equals(nameEn, StringComparison.OrdinalIgnoreCase))
                    .Append(entry)
                    .ToList();
                var candidateClasses = new Dictionary<string, ClassEntry>(_userClasses, StringComparer.OrdinalIgnoreCase);
                if (classEn.Length > 0 && !_classes.ContainsKey(classEn))
                {
                    candidateClasses[classEn] = new ClassEntry(classEn, classEn);
                }

                WriteDtoAtomic(UserFilePath!, BuildUserDto(candidateItems, candidateClasses.Values, _userUniques));
            }

            if (classEn.Length > 0 && !_classes.ContainsKey(classEn))
            {
                var cls = new ClassEntry(classEn, classEn);
                UpsertClass(cls);
                _userClasses[classEn] = cls;
            }

            Register(entry, true);
        }

        public void SaveUserEntries()
        {
            if (string.IsNullOrWhiteSpace(UserFilePath))
            {
                return;
            }

            WriteDtoAtomic(UserFilePath, BuildUserDto(_userEntries, _userClasses.Values, _userUniques));
        }

        private static void WriteDtoAtomic(string path, ItemsFileDto dto)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(dto, JsonOptions), new UTF8Encoding(false));
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }
                }
                catch
                {
                    // 忽略临时文件清理失败
                }
            }
        }

        internal sealed class ItemsFileDto
        {
            [JsonPropertyName("version")]
            public string? Version { get; set; }

            [JsonPropertyName("source")]
            public string? Source { get; set; }

            [JsonPropertyName("classes")]
            public List<ClassDto>? Classes { get; set; }

            [JsonPropertyName("items")]
            public List<ItemDto>? Items { get; set; }

            [JsonPropertyName("uniques")]
            public List<UniqueDto>? Uniques { get; set; }
        }

        internal sealed class UniqueDto
        {
            [JsonPropertyName("en")]
            public string En { get; set; } = string.Empty;

            [JsonPropertyName("cn")]
            public string? Cn { get; set; }

            [JsonPropertyName("base")]
            public string Base { get; set; } = string.Empty;

            [JsonPropertyName("baseCn")]
            public string? BaseCn { get; set; }
        }

        internal sealed class ClassDto
        {
            [JsonPropertyName("en")]
            public string En { get; set; } = string.Empty;

            [JsonPropertyName("cn")]
            public string? Cn { get; set; }
        }

        internal sealed class ItemDto
        {
            [JsonPropertyName("en")]
            public string En { get; set; } = string.Empty;

            [JsonPropertyName("cn")]
            public string? Cn { get; set; }

            [JsonPropertyName("class")]
            public string? Class { get; set; }

            [JsonPropertyName("unique")]
            public bool Unique { get; set; }

            [JsonPropertyName("removed")]
            public bool Removed { get; set; }
        }
    }
}
