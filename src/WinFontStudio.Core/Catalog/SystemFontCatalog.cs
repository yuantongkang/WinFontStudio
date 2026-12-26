using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.Catalog;

public static class SystemFontCatalog
{
    public static IReadOnlyList<OnlineFontPreset> OnlinePresets { get; } = new List<OnlineFontPreset>
    {
        new(
            Id: "oppo-sans-4",
            DisplayName: "OPPO Sans 4.0（可变字体）",
            Vendor: "OPPO",
            SizeHint: "15.6 MB · ZIP",
            Description: "29,197 字符，支持简繁中文，提供 100–700 连续字重。",
            DownloadUrl: "https://coloroswebsitefs.coloros.com/coloroswebsite-coloros-com/website/20241126122233/OPPO_Sans_4.0.zip",
            RefererUrl: "https://www.coloros.com/",
            RecommendedHint: "推荐 · 体积小，支持可变字重",
            PreferredPathHint: "OPPO Sans 4.0"),
        new(
            Id: "harmonyos-sans",
            DisplayName: "HarmonyOS Sans（鸿蒙黑体）",
            Vendor: "华为 Huawei",
            SizeHint: "49.7 MB · ZIP",
            Description: "包含 Thin 到 Black 多个静态字重，会自动匹配系统字重。",
            DownloadUrl: "https://developer.huawei.com/images/download/general/HarmonyOS-Sans.zip",
            RefererUrl: "https://developer.huawei.com/",
            RecommendedHint: "多字重 · 自动匹配",
            PreferredPathHint: "HarmonyOS_Sans_SC"),
        new(
            Id: "misans",
            DisplayName: "MiSans（小米字体）",
            Vendor: "小米 Xiaomi",
            SizeHint: "217 MB · ZIP",
            Description: "29,608 字符，包含 10 个静态字重和可变字体。",
            DownloadUrl: "https://hyperos.mi.com/font-download/MiSans.zip",
            RefererUrl: "https://hyperos.mi.com/",
            RecommendedHint: "字重齐全",
            PreferredPathHint: "MiSans"),
        new(
            Id: "noto-sans-cjk-sc-vf",
            DisplayName: "思源黑体 / Noto Sans CJK SC",
            Vendor: "Google / Adobe",
            SizeHint: "34.5 MB · TTF",
            Description: "开源 OFL 字体，覆盖简繁中文与日韩文字，单文件可变字重。",
            DownloadUrl: "https://github.com/notofonts/noto-cjk/raw/main/Sans/Variable/TTF/NotoSansCJKsc-VF.ttf",
            RefererUrl: "https://github.com/",
            RecommendedHint: "单文件 · 字符覆盖广"),
        new(
            Id: "lxgw-wenkai-screen",
            DisplayName: "霞鹜文楷 · 屏幕阅读版",
            Vendor: "LXGW 开源",
            SizeHint: "24.9 MB · TTF",
            Description: "针对屏幕阅读调整过字重，适合长时间阅读。",
            DownloadUrl: "https://github.com/lxgw/LxgwWenKai-Screen/releases/latest/download/LXGWWenKaiScreen.ttf",
            RefererUrl: "https://github.com/",
            RecommendedHint: "楷体 · 适合阅读"),
        new(
            Id: "lxgw-wenkai-regular",
            DisplayName: "霞鹜文楷 · 标准版",
            Vendor: "LXGW 开源",
            SizeHint: "24.7 MB · TTF",
            Description: "标准字重的霞鹜文楷，适合高分屏使用。",
            DownloadUrl: "https://github.com/lxgw/LxgwWenKai/releases/latest/download/LXGWWenKai-Regular.ttf",
            RefererUrl: "https://github.com/",
            RecommendedHint: "楷体 · 高分屏")
    };

    public static List<FontTargetEntry> CreateDefaultCatalog()
    {
        var list = new List<FontTargetEntry>
        {
            // ==================== Win11 Segoe UI Variable ====================
            new()
            {
                FileName = "SegUIVar.ttf",
                DisplayTitle = "Segoe UI Variable（主字体）",
                Description = "Windows 11 设置、任务栏、开始菜单等界面字体",
                Category = TargetCategory.Win11Variable,
                Action = TargetActionKind.ReplaceVariable,
                DefaultCoreEnabled = true,
                DefaultAggressiveEnabled = true,
                RegistryValueName = "Segoe UI Variable (TrueType)",
                Faces = new[] { new FaceSpec(400, "Segoe UI Variable", "Regular", "Segoe UI Variable", "SegoeUIVariable", "Segoe UI Variable", "Regular") }
            },
            new()
            {
                FileName = "SegUIVarText.ttf",
                DisplayTitle = "Segoe UI Variable Text（正文）",
                Description = "界面正文字体",
                Category = TargetCategory.Win11Variable,
                Action = TargetActionKind.AddVariable,
                DefaultCoreEnabled = true,
                DefaultAggressiveEnabled = true,
                RegistryValueName = "Segoe UI Variable Text (TrueType)",
                Faces = new[] { new FaceSpec(400, "Segoe UI Variable Text", "Regular", "Segoe UI Variable Text", "SegoeUIVariableText", "Segoe UI Variable Text", "Regular") }
            },
            new()
            {
                FileName = "SegUIVarDisplay.ttf",
                DisplayTitle = "Segoe UI Variable Display（标题）",
                Description = "大标题字体",
                Category = TargetCategory.Win11Variable,
                Action = TargetActionKind.AddVariable,
                DefaultCoreEnabled = true,
                DefaultAggressiveEnabled = true,
                RegistryValueName = "Segoe UI Variable Display (TrueType)",
                Faces = new[] { new FaceSpec(400, "Segoe UI Variable Display", "Regular", "Segoe UI Variable Display", "SegoeUIVariableDisplay", "Segoe UI Variable Display", "Regular") }
            },
            new()
            {
                FileName = "SegUIVarSmall.ttf",
                DisplayTitle = "Segoe UI Variable Small（小字）",
                Description = "小字号界面字体",
                Category = TargetCategory.Win11Variable,
                Action = TargetActionKind.AddVariable,
                DefaultCoreEnabled = true,
                DefaultAggressiveEnabled = true,
                RegistryValueName = "Segoe UI Variable Small (TrueType)",
                Faces = new[] { new FaceSpec(400, "Segoe UI Variable Small", "Regular", "Segoe UI Variable Small", "SegoeUIVariableSmall", "Segoe UI Variable Small", "Regular") }
            },

            // ==================== Segoe UI Static Weights ====================
            Single("segoeui.ttf", "Segoe UI Regular (400)", "Windows 默认西文界面字体", TargetCategory.SegoeUI, true, true,
                new FaceSpec(400, "Segoe UI", "Regular", "Segoe UI", "SegoeUI", FsSelectionOverride: 0x0040)),
            Single("segoeuib.ttf", "Segoe UI Bold (700)", "Segoe UI 粗体", TargetCategory.SegoeUI, true, true,
                new FaceSpec(700, "Segoe UI", "Bold", "Segoe UI Bold", "SegoeUI-Bold", FsSelectionOverride: 0x0020, MacStyleOverride: 0x0001)),
            Single("segoeuil.ttf", "Segoe UI Light (300)", "Segoe UI 细体", TargetCategory.SegoeUI, true, true,
                new FaceSpec(300, "Segoe UI Light", "Regular", "Segoe UI Light", "SegoeUI-Light", "Segoe UI", "Light", FsSelectionOverride: 0x0000)),
            Single("segoeuisl.ttf", "Segoe UI Semilight (350)", "Segoe UI 半细体", TargetCategory.SegoeUI, true, true,
                new FaceSpec(350, "Segoe UI Semilight", "Regular", "Segoe UI Semilight", "SegoeUI-Semilight", "Segoe UI", "Semilight", FsSelectionOverride: 0x0000)),
            Single("seguisb.ttf", "Segoe UI Semibold (600)", "Segoe UI 半粗体", TargetCategory.SegoeUI, true, true,
                new FaceSpec(600, "Segoe UI Semibold", "Regular", "Segoe UI Semibold", "SegoeUI-Semibold", "Segoe UI", "Semibold", FsSelectionOverride: 0x0000)),
            Single("seguibl.ttf", "Segoe UI Black (900)", "Segoe UI 特粗体", TargetCategory.SegoeUI, true, true,
                new FaceSpec(900, "Segoe UI Black", "Regular", "Segoe UI Black", "SegoeUIBlack", "Segoe UI", "Black", FsSelectionOverride: 0x0040, InstanceWeightOverride: 700)),

            // ==================== Microsoft YaHei & UI (Dual-Face TTC) ====================
            Ttc("msyh.ttc", "微软雅黑 / Microsoft YaHei UI Regular", "中文界面主字体", TargetCategory.YaHei, true, true,
                new FaceSpec(400, "Microsoft YaHei", "Regular", "Microsoft YaHei", "MicrosoftYaHei", FamilyZhCn: "微软雅黑", FullNameZhCn: "微软雅黑"),
                new FaceSpec(400, "Microsoft YaHei UI", "Regular", "Microsoft YaHei UI", "MicrosoftYaHeiUI", FamilyZhCn: "Microsoft YaHei UI", FullNameZhCn: "Microsoft YaHei UI")),
            Ttc("msyhbd.ttc", "微软雅黑 / Microsoft YaHei UI Bold", "微软雅黑粗体", TargetCategory.YaHei, true, true,
                new FaceSpec(700, "Microsoft YaHei", "Bold", "Microsoft YaHei Bold", "MicrosoftYaHei-Bold", FamilyZhCn: "微软雅黑", FullNameZhCn: "微软雅黑 Bold"),
                new FaceSpec(700, "Microsoft YaHei UI", "Bold", "Microsoft YaHei UI Bold", "MicrosoftYaHeiUI-Bold", FamilyZhCn: "Microsoft YaHei UI", FullNameZhCn: "Microsoft YaHei UI Bold")),
            Ttc("msyhl.ttc", "微软雅黑 / Microsoft YaHei UI Light", "微软雅黑细体", TargetCategory.YaHei, true, true,
                new FaceSpec(300, "Microsoft YaHei Light", "Regular", "Microsoft YaHei Light", "MicrosoftYaHeiLight", "Microsoft YaHei", "Light", FamilyZhCn: "微软雅黑 Light", FullNameZhCn: "微软雅黑 Light", FsSelectionOverride: 0x0000),
                new FaceSpec(300, "Microsoft YaHei UI Light", "Regular", "Microsoft YaHei UI Light", "MicrosoftYaHeiUILight", "Microsoft YaHei UI", "Light", FamilyZhCn: "Microsoft YaHei UI Light", FullNameZhCn: "Microsoft YaHei UI Light", FsSelectionOverride: 0x0000)),

            // ==================== SimSun / SimHei / DengXian / KaiTi / FangSong ====================
            Ttc("simsun.ttc", "宋体 / 新宋体（SimSun & NSimSun）", "老程序与控制台常用中文字体", TargetCategory.CjkSystem, true, true,
                new FaceSpec(400, "SimSun", "Regular", "SimSun", "SimSun", FamilyZhCn: "宋体", FullNameZhCn: "宋体"),
                new FaceSpec(400, "NSimSun", "Regular", "NSimSun", "NSimSun", FamilyZhCn: "新宋体", FullNameZhCn: "新宋体")),
            Single("simhei.ttf", "黑体（SimHei）", "中文黑体", TargetCategory.CjkSystem, true, true,
                new FaceSpec(400, "SimHei", "Regular", "SimHei", "SimHei", FamilyZhCn: "黑体", FullNameZhCn: "黑体")),
            Single("Deng.ttf", "等线 Regular（DengXian）", "Office 文档默认中文字体", TargetCategory.CjkSystem, true, true,
                new FaceSpec(400, "DengXian", "Regular", "DengXian Regular", "DengXian", FamilyZhCn: "等线", FullNameZhCn: "等线")),
            Single("Dengb.ttf", "等线 Bold（DengXian Bold）", "等线粗体", TargetCategory.CjkSystem, true, true,
                new FaceSpec(700, "DengXian", "Bold", "DengXian Bold", "DengXian-Bold", FamilyZhCn: "等线", FullNameZhCn: "等线 Bold")),
            Single("Dengl.ttf", "等线 Light（DengXian Light）", "等线细体", TargetCategory.CjkSystem, true, true,
                new FaceSpec(300, "DengXian Light", "Regular", "DengXian Light", "DengXian-Light", "DengXian", "Light", FamilyZhCn: "等线 Light", FullNameZhCn: "等线 Light", FsSelectionOverride: 0x0000)),
            Single("simfang.ttf", "仿宋（FangSong）", "仿宋（仅全量模式）", TargetCategory.CjkSystem, false, true,
                new FaceSpec(400, "FangSong", "Regular", "FangSong", "FangSong", FamilyZhCn: "仿宋", FullNameZhCn: "仿宋")),
            Single("simkai.ttf", "楷体（KaiTi）", "楷体（仅全量模式）", TargetCategory.CjkSystem, false, true,
                new FaceSpec(400, "KaiTi", "Regular", "KaiTi", "KaiTi", FamilyZhCn: "楷体", FullNameZhCn: "楷体")),
            new()
            {
                FileName = "NotoSansSC-VF.ttf",
                DisplayTitle = "Noto Sans SC（思源黑体）",
                Description = "思源黑体可变字体（仅全量模式）",
                Category = TargetCategory.CjkSystem,
                Action = TargetActionKind.ReplaceVariable,
                DefaultCoreEnabled = false,
                DefaultAggressiveEnabled = true,
                Faces = new[] { new FaceSpec(400, "Noto Sans SC", "Regular", "Noto Sans SC", "NotoSansSC", "Noto Sans SC", "Regular") }
            },

            // ==================== Microsoft JhengHei (Traditional Chinese) ====================
            Ttc("msjh.ttc", "微软正黑体 / JhengHei UI Regular", "繁体中文系统与回退字体", TargetCategory.TraditionalCjk, true, true,
                new FaceSpec(400, "Microsoft JhengHei", "Regular", "Microsoft JhengHei", "MicrosoftJhengHeiRegular", FamilyZhTw: "微軟正黑體", FullNameZhTw: "微軟正黑體"),
                new FaceSpec(400, "Microsoft JhengHei UI", "Regular", "Microsoft JhengHei UI", "MicrosoftJhengHeiUIRegular", FamilyZhTw: "Microsoft JhengHei UI", FullNameZhTw: "Microsoft JhengHei UI")),
            Ttc("msjhbd.ttc", "微软正黑体 / JhengHei UI Bold", "繁体中文粗体", TargetCategory.TraditionalCjk, true, true,
                new FaceSpec(700, "Microsoft JhengHei", "Bold", "Microsoft JhengHei Bold", "MicrosoftJhengHeiBold", FamilyZhTw: "微軟正黑體", FullNameZhTw: "微軟正黑體 Bold"),
                new FaceSpec(700, "Microsoft JhengHei UI", "Bold", "Microsoft JhengHei UI Bold", "MicrosoftJhengHeiUIBold", FamilyZhTw: "Microsoft JhengHei UI", FullNameZhTw: "Microsoft JhengHei UI Bold")),
            Ttc("msjhl.ttc", "微软正黑体 / JhengHei UI Light", "繁体中文细体", TargetCategory.TraditionalCjk, true, true,
                new FaceSpec(300, "Microsoft JhengHei Light", "Regular", "Microsoft JhengHei Light", "MicrosoftJhengHeiLight", "Microsoft JhengHei", "Light", FamilyZhTw: "微軟正黑體 Light", FullNameZhTw: "微軟正黑體 Light", FsSelectionOverride: 0x0000),
                new FaceSpec(300, "Microsoft JhengHei UI Light", "Regular", "Microsoft JhengHei UI Light", "MicrosoftJhengHeiUILight", "Microsoft JhengHei UI", "Light", FamilyZhTw: "Microsoft JhengHei UI Light", FullNameZhTw: "Microsoft JhengHei UI Light", FsSelectionOverride: 0x0000)),

            // ==================== Legacy Win32 Dialogs ====================
            Single("tahoma.ttf", "Tahoma Regular", "MS Shell Dlg 2 经典对话框字体", TargetCategory.LegacyDialog, true, true,
                new FaceSpec(400, "Tahoma", "Regular", "Tahoma", "Tahoma")),
            Single("tahomabd.ttf", "Tahoma Bold", "Tahoma 粗体", TargetCategory.LegacyDialog, true, true,
                new FaceSpec(700, "Tahoma", "Bold", "Tahoma Bold", "Tahoma-Bold")),
            Single("micross.ttf", "Microsoft Sans Serif", "MS Shell Dlg 经典 Win32 控件字体", TargetCategory.LegacyDialog, true, true,
                new FaceSpec(400, "Microsoft Sans Serif", "Regular", "Microsoft Sans Serif", "MicrosoftSansSerif")),

            // ==================== Aggressive: Web & Office Common Latin Fonts ====================
            Single("arial.ttf", "Arial Regular", "常见网页与文档西文字体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Arial", "Regular", "Arial", "ArialMT")),
            Single("arialbd.ttf", "Arial Bold", "Arial 粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(700, "Arial", "Bold", "Arial Bold", "Arial-BoldMT")),
            Single("ariblk.ttf", "Arial Black", "Arial 特粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(900, "Arial Black", "Regular", "Arial Black", "Arial-Black", "Arial", "Black", InstanceWeightOverride: 700)),
            Single("calibri.ttf", "Calibri Regular", "Office 默认西文字体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Calibri", "Regular", "Calibri", "Calibri")),
            Single("calibrib.ttf", "Calibri Bold", "Calibri 粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(700, "Calibri", "Bold", "Calibri Bold", "Calibri-Bold")),
            Single("calibril.ttf", "Calibri Light", "Calibri 细体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(300, "Calibri Light", "Regular", "Calibri Light", "Calibri-Light", "Calibri", "Light", FsSelectionOverride: 0x0000)),
            Single("verdana.ttf", "Verdana Regular", "网页/经典程序常用无衬线字体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Verdana", "Regular", "Verdana", "Verdana")),
            Single("verdanab.ttf", "Verdana Bold", "Verdana 粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(700, "Verdana", "Bold", "Verdana Bold", "Verdana-Bold")),
            Single("trebuc.ttf", "Trebuchet MS Regular", "常见网页无衬线字体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Trebuchet MS", "Regular", "Trebuchet MS", "TrebuchetMS")),
            Single("trebucbd.ttf", "Trebuchet MS Bold", "Trebuchet MS 粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(700, "Trebuchet MS", "Bold", "Trebuchet MS Bold", "TrebuchetMS-Bold")),
            Single("times.ttf", "Times New Roman Regular", "网页/文档默认衬线字体（激进覆盖）", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Times New Roman", "Regular", "Times New Roman", "TimesNewRomanPSMT")),
            Single("timesbd.ttf", "Times New Roman Bold", "Times New Roman 粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(700, "Times New Roman", "Bold", "Times New Roman Bold", "TimesNewRomanPS-BoldMT")),
            Single("georgia.ttf", "Georgia Regular", "网页常用衬线字体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Georgia", "Regular", "Georgia", "Georgia")),
            Single("georgiab.ttf", "Georgia Bold", "Georgia 粗体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(700, "Georgia", "Bold", "Georgia Bold", "Georgia-Bold")),
            Single("candara.ttf", "Candara Regular", "ClearType 字体集", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Candara", "Regular", "Candara", "Candara")),
            Single("corbel.ttf", "Corbel Regular", "ClearType 字体集", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Corbel", "Regular", "Corbel", "Corbel")),
            Single("l_10646.ttf", "Lucida Sans Unicode", "经典 Unicode 回退字体", TargetCategory.WebAndOffice, false, true,
                new FaceSpec(400, "Lucida Sans Unicode", "Regular", "Lucida Sans Unicode", "LucidaSansUnicode")),

            // ==================== Optional Monospace (Dev-Aware) ====================
            Single("consola.ttf", "Consolas Regular", "记事本与终端等宽字体（替换后可能不等宽）", TargetCategory.Monospace, false, false,
                new FaceSpec(400, "Consolas", "Regular", "Consolas", "Consolas")),
            Single("consolab.ttf", "Consolas Bold", "Consolas 粗体", TargetCategory.Monospace, false, false,
                new FaceSpec(700, "Consolas", "Bold", "Consolas Bold", "Consolas-Bold")),
            Single("cour.ttf", "Courier New Regular", "经典等宽字体", TargetCategory.Monospace, false, false,
                new FaceSpec(400, "Courier New", "Regular", "Courier New", "CourierNewPSMT")),
            Single("courbd.ttf", "Courier New Bold", "Courier New 粗体", TargetCategory.Monospace, false, false,
                new FaceSpec(700, "Courier New", "Bold", "Courier New Bold", "CourierNewPS-BoldMT")),
            Single("lucon.TTF", "Lucida Console", "老版控制台等宽字体", TargetCategory.Monospace, false, false,
                new FaceSpec(400, "Lucida Console", "Regular", "Lucida Console", "LucidaConsole")),

            // ==================== Italic Cleanup (so Windows synthesizes oblique from new font) ====================
            RemoveItalic("segoeuii.ttf", "Segoe UI Italic (TrueType)", true, true),
            RemoveItalic("segoeuiz.ttf", "Segoe UI Bold Italic (TrueType)", true, true),
            RemoveItalic("seguili.ttf", "Segoe UI Light Italic (TrueType)", true, true),
            RemoveItalic("seguisli.ttf", "Segoe UI Semilight Italic (TrueType)", true, true),
            RemoveItalic("seguisbi.ttf", "Segoe UI Semibold Italic (TrueType)", true, true),
            RemoveItalic("seguibli.ttf", "Segoe UI Black Italic (TrueType)", true, true),
            RemoveItalic("ariali.ttf", "Arial Italic (TrueType)", false, true),
            RemoveItalic("arialbi.ttf", "Arial Bold Italic (TrueType)", false, true),
            RemoveItalic("calibrii.ttf", "Calibri Italic (TrueType)", false, true),
            RemoveItalic("calibriz.ttf", "Calibri Bold Italic (TrueType)", false, true),
            RemoveItalic("calibrili.ttf", "Calibri Light Italic (TrueType)", false, true),
            RemoveItalic("verdanai.ttf", "Verdana Italic (TrueType)", false, true),
            RemoveItalic("verdanaz.ttf", "Verdana Bold Italic (TrueType)", false, true),
            RemoveItalic("timesi.ttf", "Times New Roman Italic (TrueType)", false, true),
            RemoveItalic("timesbi.ttf", "Times New Roman Bold Italic (TrueType)", false, true),
            RemoveItalic("consolai.ttf", "Consolas Italic (TrueType)", false, false),
            RemoveItalic("consolaz.ttf", "Consolas Bold Italic (TrueType)", false, false),

            // ==================== Strictly Protected System Icons & Symbols ====================
            Protected("SegoeIcons.ttf", "Segoe Fluent Icons", "Windows 11 系统图标字体，已锁定"),
            Protected("segmdl2.ttf", "Segoe MDL2 Assets", "现代应用图标字体，已锁定"),
            Protected("seguiemj.ttf", "Segoe UI Emoji", "彩色 Emoji 字体，已锁定"),
            Protected("seguisym.ttf", "Segoe UI Symbol", "系统符号字体，已锁定"),
            Protected("seguihis.ttf", "Segoe UI Historic", "历史文字回退字体，已锁定"),
            Protected("marlett.ttf", "Marlett", "窗口按钮符号字体，已锁定"),
            Protected("symbol.ttf", "Symbol", "数学符号字体，已锁定"),
            Protected("wingding.ttf", "Wingdings", "符号字体，已锁定"),
            Protected("webdings.ttf", "Webdings", "符号字体，已锁定")
        };

        ApplyPreset(list, ReplacementPreset.AggressiveFull, includeMonospace: false, cleanNativeItalics: true);
        return list;
    }

    public static void ApplyPreset(
        IEnumerable<FontTargetEntry> entries,
        ReplacementPreset preset,
        bool includeMonospace,
        bool cleanNativeItalics)
    {
        foreach (var entry in entries)
        {
            if (entry.IsProtected)
            {
                entry.IsEnabled = false;
                continue;
            }

            if (entry.Category == TargetCategory.Monospace)
            {
                entry.IsEnabled = includeMonospace;
                continue;
            }

            if (entry.Category == TargetCategory.ItalicCleanup)
            {
                if (!cleanNativeItalics)
                {
                    entry.IsEnabled = false;
                    continue;
                }

                bool isConsolas = entry.FileName.StartsWith("consola", StringComparison.OrdinalIgnoreCase);
                if (isConsolas)
                {
                    entry.IsEnabled = includeMonospace;
                    continue;
                }
            }

            entry.IsEnabled = preset switch
            {
                ReplacementPreset.CoreSystemUi => entry.DefaultCoreEnabled,
                ReplacementPreset.AggressiveFull => entry.DefaultAggressiveEnabled,
                _ => entry.IsEnabled
            };
        }
    }

    private static FontTargetEntry Single(
        string fileName, string title, string desc, TargetCategory category,
        bool coreDefault, bool aggressiveDefault, FaceSpec face) => new()
        {
            FileName = fileName,
            DisplayTitle = title,
            Description = desc,
            Category = category,
            Action = TargetActionKind.ReplaceSingle,
            DefaultCoreEnabled = coreDefault,
            DefaultAggressiveEnabled = aggressiveDefault,
            Faces = new[] { face }
        };

    private static FontTargetEntry Ttc(
        string fileName, string title, string desc, TargetCategory category,
        bool coreDefault, bool aggressiveDefault, params FaceSpec[] faces) => new()
        {
            FileName = fileName,
            DisplayTitle = title,
            Description = desc,
            Category = category,
            Action = TargetActionKind.ReplaceTtc,
            DefaultCoreEnabled = coreDefault,
            DefaultAggressiveEnabled = aggressiveDefault,
            Faces = faces
        };

    private static FontTargetEntry RemoveItalic(string fileName, string regValueName, bool coreDefault, bool aggressiveDefault) => new()
    {
        FileName = fileName,
        DisplayTitle = $"清理斜体 {fileName}",
        Description = "移除原版斜体文件，由系统自动合成斜体",
        Category = TargetCategory.ItalicCleanup,
        Action = TargetActionKind.RemoveFile,
        DefaultCoreEnabled = coreDefault,
        DefaultAggressiveEnabled = aggressiveDefault,
        RegistryValueName = regValueName
    };

    private static FontTargetEntry Protected(string fileName, string title, string desc) => new()
    {
        FileName = fileName,
        DisplayTitle = title,
        Description = desc,
        Category = TargetCategory.ProtectedIcon,
        Action = TargetActionKind.ReplaceSingle,
        IsProtected = true,
        IsEnabled = false
    };
}
