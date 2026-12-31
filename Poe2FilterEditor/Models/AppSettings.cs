using System.Collections.Generic;

namespace Poe2FilterEditor.Models
{
    /// <summary>
    /// 用户设置，保存在 %APPDATA%\Poe2FilterEditor\settings.json。
    /// </summary>
    public sealed class AppSettings
    {
        public string? LastFilePath { get; set; }

        public string? LastDirectory { get; set; }

        /// <summary>音效文件的根目录，默认使用过滤器所在目录。</summary>
        public string? SoundRootDirectory { get; set; }

        /// <summary>界面是否显示国服中文名。</summary>
        public bool ShowChineseNames { get; set; } = true;

        /// <summary>已废弃：== / &gt;= 与隐式写法语义不同，不再在保存时删除比较符。仅为兼容旧设置文件保留字段。</summary>
        public bool NormalizeOperatorsOnSave { get; set; }

        /// <summary>导出到游戏时的目标目录（留空则自动探测 Documents 下的 POE2 目录）。</summary>
        public string? GameFilterDirectory { get; set; }

        /// <summary>「一键同步到游戏目录」记住的游戏内 .filter 目标完整路径（不随工作副本路径改变）。</summary>
        public string? GameExportTargetPath { get; set; }

        /// <summary>旧版左栏折叠分组行号（仅用于一次性迁移到 CollapsedSectionKeys）。</summary>
        public List<int> CollapsedSectionLines { get; set; } = new();

        /// <summary>左栏被折叠分组的稳定 key（分组序号 + 标题），不受增删规则行号漂移影响。</summary>
        public List<string> CollapsedSectionKeys { get; set; } = new();

        public double WindowWidth { get; set; } = 1440;

        public double WindowHeight { get; set; } = 900;

        public double? WindowLeft { get; set; }

        public double? WindowTop { get; set; }

        public bool WindowMaximized { get; set; }

        public bool PreviewCollapsed { get; set; }

        public double RulesPaneWidth { get; set; } = 310;

        public double PreviewPaneWidth { get; set; } = 430;

        /// <summary>用户自定义映射文件路径（默认位于设置目录）。</summary>
        public string? UserMappingFile { get; set; }
    }
}
