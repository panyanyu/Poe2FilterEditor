using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using Poe2FilterEditor.Infrastructure;
using Poe2FilterEditor.Models;
using Poe2FilterEditor.Services;

namespace Poe2FilterEditor.ViewModels
{
    /// <summary>规则的外观与音效（颜色、字号、光柱、小地图图标、提示音）。</summary>
    public sealed partial class RuleViewModel
    {
        private string? _fontSizeDraft;
        private bool _hasFontSizeError;
        private bool _hasVolumeError;
        private string? _volumeDraft;
        private string? _builtinSoundIdDraft;
        private bool _hasBuiltinSoundIdError;
        private string? _builtinSoundVolumeDraft;
        private bool _hasBuiltinSoundVolumeError;

        // ==================== 外观 ====================

        public bool HasBorderColor => Model.HasAction("SetBorderColor");

        public bool HasBackgroundColor => Model.HasAction("SetBackgroundColor");

        public bool HasTextColor => Model.HasAction("SetTextColor");

        public bool HasFontSize => Model.HasAction("SetFontSize");

        public bool HasEffect => Model.GetAction("PlayEffect") is { } effect && !FilterCatalog.IsNone(effect.ArgAt(0));

        public bool HasMinimap => Model.GetAction("MinimapIcon") is { } icon && icon.ArgAt(0) != "-1";

        public bool HasCustomSound => Model.HasAction("CustomAlertSound") || Model.HasAction("CustomAlertSoundOptional");

        public bool HasSound => HasCustomSound || HasBuiltinSound || HasPositionalSound;

        public FilterColor BorderColor
        {
            get => ReadColor("SetBorderColor");
            set => WriteColor("SetBorderColor", value);
        }

        public FilterColor BackgroundColor
        {
            get => ReadColor("SetBackgroundColor");
            set => WriteColor("SetBackgroundColor", value);
        }

        public FilterColor TextColor
        {
            get => ReadColor("SetTextColor");
            set => WriteColor("SetTextColor", value);
        }

        public string BorderColorHex => BorderColor.ToHexText();

        public string BackgroundColorHex => BackgroundColor.ToHexText();

        public string TextColorHex => TextColor.ToHexText();

        public Brush BorderColorBrush => BorderColor.ToBrush();

        public Brush BackgroundColorBrush => BackgroundColor.ToBrush();

        public Brush TextColorBrush => TextColor.ToBrush();

        private static readonly Brush DefaultPreviewBorderBrush = CreateFrozenBrush(Color.FromRgb(0x3A, 0x33, 0x2B));
        private static readonly Brush DefaultPreviewBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0xCC, 0x14, 0x11, 0x10));
        private static readonly Brush DefaultPreviewTextBrush = CreateFrozenBrush(Color.FromRgb(0xE8, 0xE2, 0xD6));

        private static Brush CreateFrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public Brush PreviewBorderBrush => HasBorderColor ? BorderColor.ToBrush() : DefaultPreviewBorderBrush;

        public Brush PreviewBackgroundBrush => HasBackgroundColor
            ? BackgroundColor.ToBrush()
            : DefaultPreviewBackgroundBrush;

        public Brush PreviewTextBrush => HasTextColor ? TextColor.ToBrush() : DefaultPreviewTextBrush;

        /// <summary>地面标签预览文字：取一个物品/类别名（地面标签不会显示过滤器类别元数据）。</summary>
        public string PreviewGroundText =>
            ItemChips.FirstOrDefault()?.Display
            ?? ClassChips.FirstOrDefault()?.Display
            ?? (string.IsNullOrWhiteSpace(Title) ? "物品名称预览" : Title);

        /// <summary>按比例缩放的字号预览（1~45 → 11~32px，保留 45 与 18 之间的明显大小差距）。</summary>
        public double PreviewFontSize => Math.Max(11, Math.Min(32, (FontSizeInt ?? 28) * 0.72));

        public Brush EffectColorBrush
        {
            get
            {
                var hex = NamedChoice.ColorSwatchHex(EffectColor);
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!) { Opacity = EffectTemp ? 0.55 : 1.0 };
                brush.Freeze();
                return brush;
            }
        }

        public Brush MinimapColorBrush
        {
            get
            {
                var hex = NamedChoice.ColorSwatchHex(MinimapColorValue);
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
                brush.Freeze();
                return brush;
            }
        }

        private int? FontSizeInt => int.TryParse(FontSizeText, out var size) && size is >= 1 and <= 45 ? size : null;

        public string FontSizeText
        {
            get => _fontSizeDraft ?? Model.GetAction("SetFontSize")?.ArgAt(0) ?? string.Empty;
            set
            {
                value ??= string.Empty;
                _fontSizeDraft = value;
                if (string.IsNullOrWhiteSpace(value))
                {
                    _hasFontSizeError = false;
                    RaisePropertyChanged(nameof(HasFontSizeError), nameof(FontSizeText));
                    RemoveAction("SetFontSize");
                    _fontSizeDraft = null;
                    RaisePropertyChanged(nameof(FontSizeText));
                    return;
                }

                if (!int.TryParse(value, out var size) || size < 1 || size > 45)
                {
                    // 不回写也不强改用户正在输入的文本，只标红提示，便于继续修改
                    _hasFontSizeError = true;
                    RaisePropertyChanged(nameof(HasFontSizeError), nameof(FontSizeText), nameof(PreviewFontSize), nameof(HasInvalidEditorInput));
                    return;
                }

                _hasFontSizeError = false;
                _fontSizeDraft = null;
                RaisePropertyChanged(nameof(HasFontSizeError), nameof(FontSizeText));

                BeforeEdit?.Invoke(true);
                var action = Model.GetOrCreateAction("SetFontSize");
                action.Args.Clear();
                action.Args.Add(size.ToString());
                Model.MarkModified();
                RaisePropertyChanged(nameof(FontSizeText), nameof(HasFontSize), nameof(PreviewFontSize));
                OnChanged();
            }
        }

        public bool HasFontSizeError => _hasFontSizeError;

        public string EffectColor
        {
            get => Model.GetAction("PlayEffect")?.ArgAt(0) ?? string.Empty;
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    RemoveAction("PlayEffect");
                    return;
                }

                BeforeEdit?.Invoke(false);
                var action = Model.GetOrCreateAction("PlayEffect");
                action.Args.Clear();
                action.Args.Add(value);
                // PlayEffect None 是关闭值，不附加 Temp。
                if (EffectTemp && !FilterCatalog.IsNone(value))
                {
                    action.Args.Add("Temp");
                }

                Model.MarkModified();
                RaisePropertyChanged(nameof(EffectColor), nameof(HasEffect), nameof(EffectColorBrush), nameof(EffectTemp));
                OnChanged();
            }
        }

        public bool EffectTemp
        {
            get => Model.GetAction("PlayEffect")?.Args.Any(a => a.Equals("Temp", StringComparison.OrdinalIgnoreCase)) == true;
            set
            {
                var action = Model.GetAction("PlayEffect");
                if (action == null)
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                action.Args.RemoveAll(a => a.Equals("Temp", StringComparison.OrdinalIgnoreCase));
                if (value && !FilterCatalog.IsNone(action.ArgAt(0)))
                {
                    action.Args.Add("Temp");
                }

                Model.MarkModified();
                RaisePropertyChanged(nameof(EffectTemp), nameof(EffectColorBrush));
                OnChanged();
            }
        }

        public string MinimapSize
        {
            get => Model.GetAction("MinimapIcon")?.ArgAt(0) ?? string.Empty;
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    RemoveAction("MinimapIcon");
                    return;
                }

                WriteMinimap(value, MinimapColorValue, MinimapShapeValue);
            }
        }

        public string MinimapColorValue
        {
            get => Model.GetAction("MinimapIcon") is { Args.Count: >= 2 } icon ? icon.ArgAt(1) : "Red";
            set => WriteMinimap(MinimapSize, value, MinimapShapeValue);
        }

        public string MinimapShapeValue
        {
            get => Model.GetAction("MinimapIcon") is { Args.Count: >= 3 } icon ? icon.ArgAt(2) : "Circle";
            set => WriteMinimap(MinimapSize, MinimapColorValue, value);
        }

        private void WriteMinimap(string size, string color, string shape)
        {
            BeforeEdit?.Invoke(false);
            var action = Model.GetOrCreateAction("MinimapIcon");
            action.Args.Clear();
            action.Args.Add(string.IsNullOrEmpty(size) ? "0" : size);
            // 官方关闭写法是单参数 MinimapIcon -1。
            if (size != "-1")
            {
                action.Args.Add(string.IsNullOrEmpty(color) ? "Red" : color);
                action.Args.Add(string.IsNullOrEmpty(shape) ? "Circle" : shape);
            }

            Model.MarkModified();
            RaisePropertyChanged(nameof(MinimapSize), nameof(MinimapColorValue), nameof(MinimapShapeValue),
                nameof(HasMinimap), nameof(CanEditMinimap), nameof(MinimapColorBrush));
            OnChanged();
        }

        /// <summary>没有选图标大小或处于 -1 关闭状态时，颜色/形状下拉不可编辑，避免误建 MinimapIcon。</summary>
        public bool CanEditMinimap => !string.IsNullOrEmpty(MinimapSize) && MinimapSize != "-1";

        // ==================== 音效 ====================

        public string SoundPath
        {
            get => Model.GetAction("CustomAlertSound")?.ArgAt(0)
                   ?? Model.GetAction("CustomAlertSoundOptional")?.ArgAt(0)
                   ?? string.Empty;
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    RemoveCustomSound();
                    return;
                }

                BeforeEdit?.Invoke(false);

                // 先读出音量，再清空参数（否则清空后就读不到了）
                var volumeText = VolumeText;

                // 已经有 CustomAlertSoundOptional 时沿用，避免同一条规则里并存两条音效动作
                var action = Model.GetAction("CustomAlertSound")
                             ?? Model.GetAction("CustomAlertSoundOptional")
                             ?? Model.GetOrCreateAction("CustomAlertSound");
                action.Args.Clear();
                action.Args.Add(value.Trim().Replace('\\', '/'));
                if (int.TryParse(volumeText, out var volume) && volume is >= 0 and <= 300)
                {
                    action.Args.Add(volume.ToString());
                }

                Model.MarkModified();
                RaisePropertyChanged(nameof(SoundPath), nameof(HasCustomSound), nameof(HasSound), nameof(SoundStatus));
                OnChanged();
            }
        }

        /// <summary>音效状态提示（区分内置音效与自定义音效，不再把 PlayAlertSound 说成未设置）。</summary>
        public string SoundStatus
        {
            get
            {
                var notes = new List<string>();
                if (!string.IsNullOrWhiteSpace(SoundPath))
                {
                    var paths = SoundService.SplitPaths(SoundPath);
                    var missing = SoundService.FindMissingPaths(SoundPath, FilterFilePath, SoundRootDirectory);
                    if (FilterCatalog.IsNone(SoundPath))
                    {
                        notes.Add("自定义音效设为关闭（None）。");
                    }
                    else if (missing.Count == 0 && paths.Length > 1)
                    {
                        notes.Add($"已找到全部 {paths.Length} 个本地音效文件（游戏内随机播放）。");
                    }
                    else if (missing.Count == 0)
                    {
                        notes.Add("已找到本地音效文件。");
                    }
                    else
                    {
                        notes.Add($"本地有 {missing.Count} 个自定义音效文件未找到（若音频在游戏目录内仍能播放，请确保路径与目录结构一致）。");
                    }
                }

                if (HasBuiltinSound)
                {
                    notes.Add($"已设置游戏内置提示音（ID {Model.GetAction("PlayAlertSound")?.ArgAt(0)}，音量 {BuiltinSoundVolume}），内置音效请进游戏试听。");
                }

                if (HasPositionalSound)
                {
                    notes.Add("已设置位置内置提示音（PlayAlertSoundPositional），详情见条件页其他动作或文本预览。");
                }

                if (DisableDropSoundEnabled)
                {
                    notes.Add("已关闭游戏默认掉落音（DisableDropSound）。");
                }

                return notes.Count == 0 ? "未单独设置提示音（规则命中时使用游戏默认掉落音）。" : string.Join("\n", notes);
            }
        }

        /// <summary>按物品中文名生成 sounds/中文名.mp3 路径（仅生成路径文本，不生成音频文件）。</summary>
        public string? SuggestSoundPath()
        {
            var name = ItemChips.FirstOrDefault()?.Entry.NameCn
                       ?? ClassChips.FirstOrDefault()?.Entry.NameCn
                       ?? "掉落提示";
            return SoundService.SuggestPath(name);
        }

        public bool HasPositionalSound => Model.HasAction("PlayAlertSoundPositional");

        public bool HasBuiltinSound
        {
            get => Model.GetAction("PlayAlertSound") is { } action && !FilterCatalog.IsNone(action.ArgAt(0));
            set
            {
                if (HasBuiltinSound == value)
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                if (value)
                {
                    var action = Model.GetOrCreateAction("PlayAlertSound");
                    if (string.IsNullOrWhiteSpace(action.ArgAt(0)) || FilterCatalog.IsNone(action.ArgAt(0)))
                    {
                        action.Args.Clear();
                        action.Args.Add("1");
                        action.Args.Add("50");
                    }
                }
                else
                {
                    Model.RemoveAction("PlayAlertSound");
                }

                Model.MarkModified();
                _builtinSoundIdDraft = null;
                _hasBuiltinSoundIdError = false;
                _builtinSoundVolumeDraft = null;
                _hasBuiltinSoundVolumeError = false;
                RaisePropertyChanged(nameof(HasBuiltinSound), nameof(BuiltinSoundId), nameof(BuiltinSoundVolume),
                    nameof(HasBuiltinSoundVolumeError),
                    nameof(HasBuiltinSoundIdError), nameof(HasSound), nameof(SoundStatus), nameof(HasSoundIndicator));
                OnChanged();
            }
        }

        public string BuiltinSoundId
        {
            get => _builtinSoundIdDraft ?? Model.GetAction("PlayAlertSound")?.ArgAt(0) ?? string.Empty;
            set
            {
                value ??= string.Empty;
                _builtinSoundIdDraft = value;
                if (!int.TryParse(value, out var id) || id is < 1 or > 16)
                {
                    _hasBuiltinSoundIdError = true;
                    RaisePropertyChanged(nameof(HasBuiltinSoundIdError), nameof(BuiltinSoundId), nameof(HasInvalidEditorInput));
                    return;
                }

                _hasBuiltinSoundIdError = false;
                _builtinSoundIdDraft = null;
                RaisePropertyChanged(nameof(HasBuiltinSoundIdError), nameof(BuiltinSoundId));
                BeforeEdit?.Invoke(true);
                var action = Model.GetOrCreateAction("PlayAlertSound");
                while (action.Args.Count < 1)
                {
                    action.Args.Add("1");
                }

                action.Args[0] = id.ToString();
                Model.MarkModified();
                RaisePropertyChanged(nameof(SoundStatus));
                OnChanged();
            }
        }

        public bool HasBuiltinSoundIdError => _hasBuiltinSoundIdError;

        public string BuiltinSoundVolume
        {
            // PlayAlertSound 官方缺省音量是 50（CustomAlertSound 缺省才是 100）。
            get => _builtinSoundVolumeDraft ?? Model.GetAction("PlayAlertSound")?.Args.ElementAtOrDefault(1) ?? "50";
            set
            {
                value ??= string.Empty;
                _builtinSoundVolumeDraft = value;
                var action = Model.GetAction("PlayAlertSound");
                if (action == null)
                {
                    _hasBuiltinSoundVolumeError = false;
                    RaisePropertyChanged(nameof(BuiltinSoundVolume), nameof(HasBuiltinSoundVolumeError));
                    return;
                }

                if (!int.TryParse(value, out var volume) || volume is < 0 or > 300)
                {
                    _hasBuiltinSoundVolumeError = true;
                    RaisePropertyChanged(nameof(HasBuiltinSoundVolumeError), nameof(BuiltinSoundVolume), nameof(HasInvalidEditorInput));
                    return;
                }

                _hasBuiltinSoundVolumeError = false;
                _builtinSoundVolumeDraft = null;
                RaisePropertyChanged(nameof(HasBuiltinSoundVolumeError), nameof(BuiltinSoundVolume));

                BeforeEdit?.Invoke(true);
                while (action.Args.Count < 2)
                {
                    action.Args.Add("50");
                }

                action.Args[1] = volume.ToString();
                Model.MarkModified();
                RaisePropertyChanged(nameof(BuiltinSoundVolume), nameof(SoundStatus), nameof(HasInvalidEditorInput));
                OnChanged();
            }
        }

        public bool HasBuiltinSoundVolumeError => _hasBuiltinSoundVolumeError;

        public bool DisableDropSoundEnabled
        {
            get
            {
                var action = Model.GetAction("DisableDropSound");
                if (action == null)
                {
                    return false;
                }

                // 官方/ NeverSink 写法 DisableDropSound True；省略参数等同 True，显式 False 不能勾成已关闭。
                return action.Args.Count == 0
                    || (action.Args.Count == 1 && action.Args[0].Equals("True", StringComparison.OrdinalIgnoreCase));
            }
            set
            {
                if (DisableDropSoundEnabled == value)
                {
                    return;
                }

                BeforeEdit?.Invoke(false);
                if (value)
                {
                    var action = Model.GetOrCreateAction("DisableDropSound");
                    action.Args.Clear();
                    action.Args.Add("True");
                }
                else
                {
                    Model.RemoveAction("DisableDropSound");
                }

                Model.MarkModified();
                RaisePropertyChanged(nameof(DisableDropSoundEnabled), nameof(SoundStatus));
                OnChanged();
            }
        }

        public IReadOnlyList<NamedChoice> EffectColorChoices => NamedChoice.EffectColors;

        public IReadOnlyList<NamedChoice> IconSizeChoices => NamedChoice.IconSizes;

        public IReadOnlyList<NamedChoice> IconColorChoices => NamedChoice.IconColors;

        public IReadOnlyList<NamedChoice> IconShapeChoices => NamedChoice.IconShapes;

        public bool HasSoundIndicator => HasSound;

        public string VolumeText
        {
            get => _volumeDraft ?? (Model.GetAction("CustomAlertSound")?.ArgAt(1)
                   ?? Model.GetAction("CustomAlertSoundOptional")?.ArgAt(1)
                   ?? string.Empty);
            set
            {
                value ??= string.Empty;
                _volumeDraft = value;
                var action = Model.GetAction("CustomAlertSound") ?? Model.GetAction("CustomAlertSoundOptional");
                if (action == null)
                {
                    RaisePropertyChanged(nameof(VolumeText));
                    return;
                }

                if (!int.TryParse(value, out var volume) || volume < 0 || volume > 300)
                {
                    _hasVolumeError = true;
                    RaisePropertyChanged(nameof(VolumeHasError), nameof(VolumeText), nameof(HasInvalidEditorInput));
                    return;
                }

                _hasVolumeError = false;
                _volumeDraft = null;
                RaisePropertyChanged(nameof(VolumeHasError), nameof(VolumeText));
                BeforeEdit?.Invoke(true);
                if (action.Args.Count > 1)
                {
                    action.Args[1] = volume.ToString();
                }
                else
                {
                    action.Args.Add(volume.ToString());
                }

                Model.MarkModified();
                RaisePropertyChanged(nameof(VolumeText), nameof(SoundStatus));
                OnChanged();
            }
        }

        public bool VolumeHasError => _hasVolumeError;

        public void RemoveCustomSound()
        {
            var hasAny = Model.HasAction("CustomAlertSound") || Model.HasAction("CustomAlertSoundOptional");
            if (!hasAny)
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.RemoveAction("CustomAlertSound");
            Model.RemoveAction("CustomAlertSoundOptional");
            Model.MarkModified();
            NotifyAppearancePropertiesChanged();
            OnChanged();
        }

        public void RemoveAllSounds()
        {
            BeforeEdit?.Invoke(false);
            Model.RemoveAction("CustomAlertSound");
            Model.RemoveAction("CustomAlertSoundOptional");
            Model.RemoveAction("PlayAlertSound");
            Model.RemoveAction("PlayAlertSoundPositional");
            Model.MarkModified();
            _builtinSoundIdDraft = null;
            _hasBuiltinSoundIdError = false;
            _builtinSoundVolumeDraft = null;
            _hasBuiltinSoundVolumeError = false;
            NotifyAppearancePropertiesChanged();
            RaisePropertyChanged(nameof(HasBuiltinSound), nameof(BuiltinSoundId), nameof(HasBuiltinSoundIdError), nameof(BuiltinSoundVolume));
            OnChanged();
        }

        public void RemoveAction(string keyword)
        {
            if (!Model.HasAction(keyword))
            {
                return;
            }

            BeforeEdit?.Invoke(false);
            Model.RemoveAction(keyword);
            NotifyAppearancePropertiesChanged();
            OnChanged();
        }

        private void NotifyAppearancePropertiesChanged()
        {
            _fontSizeDraft = null;
            _volumeDraft = null;
            _hasFontSizeError = false;
            _hasVolumeError = false;
            _builtinSoundVolumeDraft = null;
            _hasBuiltinSoundVolumeError = false;
            RaisePropertyChanged(nameof(HasBorderColor), nameof(HasBackgroundColor), nameof(HasTextColor),
                nameof(HasFontSize), nameof(HasEffect), nameof(HasMinimap), nameof(HasSound), nameof(HasCustomSound),
                nameof(HasPositionalSound), nameof(HasBuiltinSound),
                nameof(CanEditMinimap), nameof(BorderColor), nameof(BorderColorBrush), nameof(BackgroundColor),
                nameof(BackgroundColorBrush), nameof(TextColor), nameof(TextColorBrush), nameof(FontSizeText),
                nameof(BorderColorHex), nameof(BackgroundColorHex), nameof(TextColorHex),
                nameof(EffectColor), nameof(EffectTemp), nameof(MinimapSize), nameof(MinimapColorValue), nameof(MinimapShapeValue),
                nameof(SoundPath), nameof(VolumeText), nameof(SoundStatus), nameof(PreviewBorderBrush),
                nameof(PreviewBackgroundBrush), nameof(PreviewTextBrush), nameof(PreviewFontSize),
                nameof(PreviewGroundText), nameof(EffectColorBrush), nameof(MinimapColorBrush),
                nameof(DisableDropSoundEnabled), nameof(HasSoundIndicator),
                nameof(HasFontSizeError), nameof(VolumeHasError), nameof(BuiltinSoundVolume),
                nameof(HasBuiltinSoundVolumeError), nameof(HasBuiltinSoundIdError), nameof(HasInvalidEditorInput));
        }

        private void NotifyPreviewChanged()
        {
            RaisePropertyChanged(nameof(PreviewGroundText));
        }

        /// <summary>官方默认透明度：SetBackgroundColor 缺省为 240，边框与文字缺省为 255。</summary>
        public static byte DefaultAlphaForColorAction(string keyword) =>
            keyword.Equals("SetBackgroundColor", StringComparison.OrdinalIgnoreCase) ? (byte)240 : (byte)255;

        private FilterColor ReadColor(string keyword)
        {
            var defaultAlpha = DefaultAlphaForColorAction(keyword);
            var action = Model.GetAction(keyword);
            if (action == null)
            {
                return keyword == "SetTextColor" ? FilterColor.White : new FilterColor(200, 200, 200, defaultAlpha);
            }

            // 透明度可省略（背景官方缺省 240，其它 255）：不能把缺参的空串传给 Parse 得到 Alpha=0。
            var alpha = action.Args.Count >= 4 ? action.ArgAt(3) : defaultAlpha.ToString();
            return FilterColor.Parse(action.ArgAt(0), action.ArgAt(1), action.ArgAt(2), alpha);
        }

        private void WriteColor(string keyword, FilterColor color)
        {
            BeforeEdit?.Invoke(false);
            var defaultAlpha = DefaultAlphaForColorAction(keyword);
            var action = Model.GetOrCreateAction(keyword);
            var hadThreeArgs = action.Args.Count == 3;
            action.Args.Clear();
            action.Args.Add(color.R.ToString());
            action.Args.Add(color.G.ToString());
            action.Args.Add(color.B.ToString());
            // 原本 3 参且透明度仍为该颜色默认缺省值时保持 3 参简洁写法；显式 4 参或改过透明度则写 4 参。
            if (!hadThreeArgs || color.A != defaultAlpha)
            {
                action.Args.Add(color.A.ToString());
            }
            Model.MarkModified();
            RaisePropertyChanged(nameof(BorderColor), nameof(BorderColorBrush), nameof(BackgroundColor),
                nameof(BackgroundColorBrush), nameof(TextColor), nameof(TextColorBrush), nameof(HasBorderColor),
                nameof(HasBackgroundColor), nameof(HasTextColor), nameof(PreviewBorderBrush),
                nameof(PreviewBackgroundBrush), nameof(PreviewTextBrush),
                nameof(BorderColorHex), nameof(BackgroundColorHex), nameof(TextColorHex));
            OnChanged();
        }
    }
}
