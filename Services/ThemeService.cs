using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Mosytool.Services;

/// <summary>
/// 界面主题模式。
///
/// 名字刻意不叫 ThemeMode：<c>System.Windows.ThemeMode</c> 已经占了这个名字，
/// 页面里同时 using 两个命名空间时会 CS0104。
/// </summary>
public enum AppTheme
{
    /// <summary>跟随系统深浅色设置。</summary>
    System,

    Light,

    Dark,
}

/// <summary>
/// 主题切换。
///
/// 界面里所有颜色都走 <c>{DynamicResource ...}</c> 引用 App.xaml 里那套设计令牌，
/// 所以切主题不需要动任何页面：把令牌的值换掉，DynamicResource 会自己刷新。
/// WPF-UI 自带的控件（Button / TextBox / NavigationView …）则由
/// <see cref="ApplicationThemeManager"/> 切到对应的 Light / Dark 资源字典。
/// </summary>
public static class ThemeService
{
    /// <summary>当前模式（可能是「跟随系统」）。</summary>
    public static AppTheme Mode { get; private set; } = AppTheme.System;

    /// <summary>当前实际是否深色（跟随系统时已解析成具体结果）。</summary>
    public static bool IsDark { get; private set; }

    /// <summary>供强调色管理器使用：强调色在不同主题下要取不同的对比色。</summary>
    public static ApplicationTheme CurrentTheme => IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;

    /// <summary>主题变化后触发（页面若有自绘颜色可订阅重新取色）。</summary>
    public static event Action? Changed;

    /// <summary>启动时调用：恢复上次选择的主题（不写配置、不触发事件）。</summary>
    public static void Initialize() => Apply(ParseMode(SettingsService.ThemeMode), persist: false, notify: false);

    /// <summary>用户在「关于 → 外观」里切换主题。</summary>
    public static void SetMode(AppTheme mode) => Apply(mode, persist: true, notify: true);

    public static AppTheme ParseMode(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "light" => AppTheme.Light,
        "dark"  => AppTheme.Dark,
        _       => AppTheme.System,
    };

    public static string ModeText(AppTheme mode) => mode switch
    {
        AppTheme.Light => "浅色",
        AppTheme.Dark  => "深色",
        _              => "跟随系统",
    };

    /// <summary>系统是否是深色（跟随系统模式用）。取不到时按浅色处理。</summary>
    public static bool IsSystemDark()
    {
        try
        {
            // 先刷新 WPF-UI 的系统主题缓存、再读值，否则拿到的是启动时的旧结果，
            // 「跟随系统」在系统切色后会一直停在旧主题上。
            SystemThemeManager.UpdateSystemThemeCache();
            return SystemThemeManager.GetCachedSystemTheme() == SystemTheme.Dark;
        }
        catch
        {
            return false;
        }
    }

    // ===================== 跟随系统主题（实时监听） =====================

    /// <summary>WM_SETTINGCHANGE：系统设置变化广播（含深浅色切换）。</summary>
    private const int WM_SETTINGCHANGE = 0x001A;

    private static HwndSource? _themeSource;
    private static HwndSourceHook? _themeHook;
    private static DispatcherTimer? _themeDebounce;
    private static Window? _pendingWindow;
    private static EventHandler? _pendingHandler;

    /// <summary>
    /// 开始监听系统的深浅色切换（Windows 设置 → 个性化 → 颜色）。
    ///
    /// 模式为「跟随系统」时，系统一换色就重新 Apply 一次；非跟随模式只收到消息、不重算。
    /// 窗口句柄尚未创建时先挂 <see cref="Window.SourceInitialized"/>，句柄就绪后再装钩子。
    /// 重复调用会先 <see cref="Unwatch"/> 再挂，保证同一时刻只有一个钩子。
    /// </summary>
    public static void WatchSystemTheme(Window window)
    {
        Unwatch();
        if (window is null) return;

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            AttachThemeHook(window);
            return;
        }

        EventHandler? handler = null;
        handler = (_, _) =>
        {
            window.SourceInitialized -= handler;
            if (ReferenceEquals(_pendingHandler, handler))
            {
                _pendingHandler = null;
                _pendingWindow = null;
            }

            AttachThemeHook(window);
        };

        _pendingWindow = window;
        _pendingHandler = handler;
        window.SourceInitialized += handler;
    }

    /// <summary>停止监听（应用退出时调用），释放窗口句柄钩子，避免句柄泄漏。</summary>
    public static void Unwatch()
    {
        if (_themeDebounce is not null)
        {
            _themeDebounce.Stop();
            _themeDebounce = null;
        }

        if (_themeSource is not null && _themeHook is not null)
            _themeSource.RemoveHook(_themeHook);

        _themeSource = null;
        _themeHook = null;

        if (_pendingWindow is not null && _pendingHandler is not null)
            _pendingWindow.SourceInitialized -= _pendingHandler;

        _pendingWindow = null;
        _pendingHandler = null;
    }

    private static void AttachThemeHook(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var source = HwndSource.FromHwnd(handle);
        if (source is null) return;

        _themeHook = ThemeHookProc;
        _themeSource = source;
        source.AddHook(_themeHook);
    }

    /// <summary>窗口消息钩子：只关心 WM_SETTINGCHANGE 中与颜色相关的那一类。</summary>
    private static IntPtr ThemeHookProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_SETTINGCHANGE) return IntPtr.Zero;

        // lParam 指向变化区域名称，深/浅色切换发的是 "ImmersiveColorSet"；
        // 部分场景 lParam 为空，按「通用设置变化」兼容处理。
        var area = lParam == IntPtr.Zero ? null : Marshal.PtrToStringUni(lParam);
        if (string.IsNullOrEmpty(area) ||
            string.Equals(area, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
        {
            ScheduleSystemThemeRefresh();
        }

        return IntPtr.Zero;
    }

    /// <summary>防抖：系统会连发多条 WM_SETTINGCHANGE，250ms 内只应用最后一次。</summary>
    private static void ScheduleSystemThemeRefresh()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        if (_themeDebounce is null)
        {
            _themeDebounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _themeDebounce.Tick += (_, _) =>
            {
                _themeDebounce?.Stop();

                // 只有「跟随系统」才需要重算；手动选定的主题不受系统影响。
                if (Mode == AppTheme.System)
                    Apply(AppTheme.System, persist: false, notify: true);
            };
        }

        _themeDebounce.Stop();
        _themeDebounce.Start();
    }

    private static void Apply(AppTheme mode, bool persist, bool notify)
    {
        var dark = mode == AppTheme.Dark || (mode == AppTheme.System && IsSystemDark());

        Mode   = mode;
        IsDark = dark;

        // 1) 切 WPF-UI 的控件资源字典（同时会把已打开窗口的标题栏一起换色）
        //
        // 不传 Acrylic：WPF-UI 会给已经打开的窗口套 DWM 系统背景（mica/acrylic），
        // 自绘窗口用不上，还会在窗口外那圈透明边距上留下痕迹。
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
                                      WindowBackdropType.None, updateAccent: false);

        // 2) 覆盖本应用自己的设计令牌
        ApplyPalette(dark);

        // 3) 强调色跟着换一套（深色下用更亮的一档，浅色下用深一档，保证对比度）
        App.ApplyAccent(SettingsService.AccentColor);

        // 4) 最后复位窗口的合成底色。WPF-UI 切主题时会把已打开窗口的
        //    CompositionTarget.BackgroundColor 设成 SystemColors.WindowColor（白），
        //    自绘窗口的阴影就靠窗口四周那圈 16px 透明边距透出来，
        //    合成底色一变白，四周就会糊出一圈白边，切回浅色也不会恢复。
        //    必须放在切主题和换强调色之后，否则会被它们重新写回白色。
        ResetWindowSurfaces();

        if (persist) SettingsService.SaveThemeMode(mode.ToString().ToLowerInvariant());
        if (notify) Changed?.Invoke();
    }

    // ===================== 调色板 =====================

    /// <summary>把每个自绘窗口的合成底色复位成透明，详见 <see cref="Controls.MtWindow.ResetWindowSurface"/>。</summary>
    private static void ResetWindowSurfaces()
    {
        if (Application.Current is null) return;

        foreach (Window window in Application.Current.Windows)
        {
            if (window is Controls.MtWindow mtWindow)
                mtWindow.ResetWindowSurface();
        }
    }

    private static void ApplyPalette(bool dark)
    {
        if (Application.Current is null) return;

        if (dark) ApplyDarkPalette();
        else ApplyLightPalette();
    }

    private static void ApplyLightPalette()
    {
        SetBrush("Mt.Accent.SoftBrush",                  "#1F3B91D8");
        SetBrush("Mt.Accent.SoftStrokeBrush",            "#3D3B91D8");

        SetGradient("Win12MicaBrush", "#FFF5F8FC", "#FFD3DCE9");

        SetBrush("CardBackgroundFillColorDefaultBrush",  "#E8FFFFFF");
        SetBrush("CardBackgroundFillColorSecondaryBrush", "#B8FFFFFF");
        SetBrush("CardStrokeColorDefaultBrush",          "#1F2C3E52");
        SetBrush("CardStrokeColorDefaultSolidBrush",     "#FF7C8794");

        SetBrush("Mt.InsetFillBrush",                    "#B8E9EDF3");
        SetBrush("Mt.InsetStrokeBrush",                  "#1A2C3E52");
        SetBrush("ControlFillColorSecondaryBrush",       "#D8E9EDF3");

        SetBrush("TextFillColorPrimaryBrush",            "#FF0F151C");
        SetBrush("TextFillColorSecondaryBrush",          "#FF4D575F");
        SetBrush("TextFillColorTertiaryBrush",           "#FF77808A");
        SetBrush("TextFillColorDisabledBrush",           "#FF8C959D");

        SetBrush("Mt.Status.IdleBrush",                  "#FF98A1AB");
        SetBrush("Mt.Status.BusyBrush",                  "#FF3B91D8");
        SetBrush("Mt.Status.OkBrush",                    "#FF2E9E6B");
        SetBrush("Mt.Status.WarnBrush",                  "#FFCC8A2F");
        SetBrush("Mt.Status.ErrorBrush",                 "#FFD1504E");

        SetBrush("ApplicationBackgroundBrush",           "#00FFFFFF");
        SetBrush("SolidBackgroundFillColorBaseBrush",    "#F7FFFFFF");
        SetBrush("SolidBackgroundFillColorSecondaryBrush", "#F7FFFFFF");
        SetBrush("SolidBackgroundFillColorTertiaryBrush",  "#F7FFFFFF");
        SetBrush("LayerFillColorDefaultBrush",           "#A6FFFFFF");
        SetBrush("LayerFillColorAltBrush",               "#A6FFFFFF");

        SetBrush("NavigationViewContentBackground",      "#99FFFFFF");
        SetBrush("NavigationViewContentGridBorderBrush", "#142C3E52");

        SetBrush("Mt.WindowStrokeBrush",                 "#2E2C3E52");
        SetBrush("Mt.CaptionHoverBrush",                 "#0F1A2430");
        SetBrush("Mt.CaptionPressedBrush",               "#1F1A2430");
        SetBrush("Mt.Button.SecondaryBackgroundBrush",   "#FFE9EDF3");
        SetBrush("Mt.Button.SecondaryBorderBrush",       "#1F2C3E52");
        SetBrush("Mt.Button.HoverOverlayBrush",          "#12000000");
        SetBrush("Mt.Button.PressedOverlayBrush",        "#22000000");
        SetBrush("Mt.Button.DisabledBackgroundBrush",    "#0A000000");
        SetBrush("Mt.Button.DisabledBorderBrush",        "#142C3E52");
        SetBrush("Mt.SideNav.ItemHoverBrush",             "#14000000");
        SetBrush("Mt.SideNav.ItemSelectedBrush",          "#1F3B91D8");
        SetBrush("Mt.TabItemHoverBrush",                  "#14000000");
        SetBrush("Mt.Input.StrokeHoverBrush",             "#3D2C3E52");

        SetBrush("SlimScrollBarThumbFill",               "#59000000");
        SetBrush("SlimScrollBarThumbFillHover",          "#8C000000");
        SetBrush("SlimScrollBarThumbFillDrag",           "#B3000000");
    }

    private static void ApplyDarkPalette()
    {
        // 深色不是「浅色反相」：底面保持冷调，分层靠三档亮度 + 白色低透明描边，
        // 强调色淡底降一点透明度，避免在深底上发脏。
        SetBrush("Mt.Accent.SoftBrush",                  "#2E3B91D8");
        SetBrush("Mt.Accent.SoftStrokeBrush",            "#593B91D8");

        SetGradient("Win12MicaBrush", "#FF1C2330", "#FF0C1017");

        SetBrush("CardBackgroundFillColorDefaultBrush",  "#D9181F29");
        SetBrush("CardBackgroundFillColorSecondaryBrush", "#99181F29");
        SetBrush("CardStrokeColorDefaultBrush",          "#26FFFFFF");
        SetBrush("CardStrokeColorDefaultSolidBrush",     "#FF3E4854");

        // 内凹面比卡片更暗，才能读出「凹进去」
        SetBrush("Mt.InsetFillBrush",                    "#B30B0F14");
        SetBrush("Mt.InsetStrokeBrush",                  "#1FFFFFFF");
        SetBrush("ControlFillColorSecondaryBrush",       "#14FFFFFF");

        SetBrush("TextFillColorPrimaryBrush",            "#FFE9EEF4");
        SetBrush("TextFillColorSecondaryBrush",          "#FFBCC6D1");
        SetBrush("TextFillColorTertiaryBrush",           "#FF98A3B0");
        SetBrush("TextFillColorDisabledBrush",           "#FF727C87");

        SetBrush("Mt.Status.IdleBrush",                  "#FF6D7783");
        SetBrush("Mt.Status.BusyBrush",                  "#FF4DA3EA");
        SetBrush("Mt.Status.OkBrush",                    "#FF43C08B");
        SetBrush("Mt.Status.WarnBrush",                  "#FFDCA44E");
        SetBrush("Mt.Status.ErrorBrush",                 "#FFE06A66");

        SetBrush("ApplicationBackgroundBrush",           "#00000000");
        SetBrush("SolidBackgroundFillColorBaseBrush",    "#F710141B");
        SetBrush("SolidBackgroundFillColorSecondaryBrush", "#F710141B");
        SetBrush("SolidBackgroundFillColorTertiaryBrush",  "#F710141B");
        SetBrush("LayerFillColorDefaultBrush",           "#A6181F29");
        SetBrush("LayerFillColorAltBrush",               "#A6181F29");

        SetBrush("NavigationViewContentBackground",      "#99101419");
        SetBrush("NavigationViewContentGridBorderBrush", "#1FFFFFFF");

        SetBrush("Mt.WindowStrokeBrush",                 "#33FFFFFF");
        SetBrush("Mt.CaptionHoverBrush",                 "#14FFFFFF");
        SetBrush("Mt.CaptionPressedBrush",               "#24FFFFFF");
        SetBrush("Mt.Button.SecondaryBackgroundBrush",   "#1AFFFFFF");
        SetBrush("Mt.Button.SecondaryBorderBrush",       "#26FFFFFF");
        SetBrush("Mt.Button.HoverOverlayBrush",          "#1CFFFFFF");
        SetBrush("Mt.Button.PressedOverlayBrush",        "#2EFFFFFF");
        SetBrush("Mt.Button.DisabledBackgroundBrush",    "#0DFFFFFF");
        SetBrush("Mt.Button.DisabledBorderBrush",        "#14FFFFFF");
        SetBrush("Mt.SideNav.ItemHoverBrush",             "#14FFFFFF");
        SetBrush("Mt.SideNav.ItemSelectedBrush",          "#333B91D8");
        SetBrush("Mt.TabItemHoverBrush",                  "#14FFFFFF");
        SetBrush("Mt.Input.StrokeHoverBrush",             "#4DFFFFFF");

        SetBrush("SlimScrollBarThumbFill",               "#5CFFFFFF");
        SetBrush("SlimScrollBarThumbFillHover",          "#8CFFFFFF");
        SetBrush("SlimScrollBarThumbFillDrag",           "#B3FFFFFF");
    }

    // ===================== 主题色背景染色 =====================

    /// <summary>
    /// 把主题色轻轻染进整个软件的背景。
    ///
    /// 主题色换的是背景而不是文字，而且不能把背景压深：
    /// 窗口底本来是一套固定的中性渐变（浅色 #F5F8FC→#D3DCE9，深色 #1C2330→#0C1017），
    /// 这里只按 7%~18% 的比例把主题色混进去，整个界面的氛围会跟着变，
    /// 但底色依然明亮（浅色）或保持原来的深色层次（深色），文字令牌不受影响。
    /// 强调色淡底（选中项、软底标签）同时换成主题色，避免换色后还残留旧蓝。
    /// 必须在 ApplyPalette 之后调用：调色板会先把底刷重置回中性色。
    /// </summary>
    public static void ApplyAccentTint(Color accent)
    {
        if (Application.Current is null) return;

        if (IsDark)
        {
            // 深色：混 10%~12%，只加色相不加亮度
            SetGradient("Win12MicaBrush",
                MixRgb(Color.FromRgb(0x1C, 0x23, 0x30), accent, 0.12),
                MixRgb(Color.FromRgb(0x0C, 0x10, 0x17), accent, 0.10));
            SetBrush("SolidBackgroundFillColorBaseBrush",      MixRgb(Color.FromArgb(0xF7, 0x10, 0x14, 0x1B), accent, 0.12));
            SetBrush("SolidBackgroundFillColorSecondaryBrush", MixRgb(Color.FromArgb(0xF7, 0x10, 0x14, 0x1B), accent, 0.12));
            SetBrush("SolidBackgroundFillColorTertiaryBrush",  MixRgb(Color.FromArgb(0xF7, 0x10, 0x14, 0x1B), accent, 0.12));
            SetBrush("NavigationViewContentBackground",        MixRgb(Color.FromArgb(0x99, 0x10, 0x14, 0x19), accent, 0.10));

            SetBrush("Mt.Accent.SoftBrush",          WithAlpha(accent, 0x2E));
            SetBrush("Mt.Accent.SoftStrokeBrush",    WithAlpha(accent, 0x59));
            SetBrush("Mt.SideNav.ItemSelectedBrush", WithAlpha(accent, 0x33));
        }
        else
        {
            // 浅色：混 7%~18%，保持浅底，绝不发暗
            SetGradient("Win12MicaBrush",
                MixRgb(Color.FromRgb(0xF5, 0xF8, 0xFC), accent, 0.14),
                MixRgb(Color.FromRgb(0xD3, 0xDC, 0xE9), accent, 0.18));
            SetBrush("SolidBackgroundFillColorBaseBrush",      MixRgb(Color.FromArgb(0xF7, 0xFF, 0xFF, 0xFF), accent, 0.08));
            SetBrush("SolidBackgroundFillColorSecondaryBrush", MixRgb(Color.FromArgb(0xF7, 0xFF, 0xFF, 0xFF), accent, 0.08));
            SetBrush("SolidBackgroundFillColorTertiaryBrush",  MixRgb(Color.FromArgb(0xF7, 0xFF, 0xFF, 0xFF), accent, 0.08));
            SetBrush("NavigationViewContentBackground",        MixRgb(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF), accent, 0.07));

            SetBrush("Mt.Accent.SoftBrush",          WithAlpha(accent, 0x1F));
            SetBrush("Mt.Accent.SoftStrokeBrush",    WithAlpha(accent, 0x3D));
            SetBrush("Mt.SideNav.ItemSelectedBrush", WithAlpha(accent, 0x1F));
        }
    }

    /// <summary>RGB 混合，alpha 保留 from 的（背景令牌的透明度不能被染色改掉）。</summary>
    private static Color MixRgb(Color from, Color to, double ratio) => Color.FromArgb(
        from.A,
        (byte)Math.Round(from.R + (to.R - from.R) * ratio),
        (byte)Math.Round(from.G + (to.G - from.G) * ratio),
        (byte)Math.Round(from.B + (to.B - from.B) * ratio));

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    /// <summary>
    /// 改一个画刷令牌。
    ///
    /// 优先「原地改色」而不是换新对象：代码里用 <c>FindResource</c> 取走画刷再赋给控件的地方
    /// （首页那些手工拼的卡片）拿到的是对象引用，换个新画刷它们不会刷新，
    /// 深色模式下就会留下浅色主题的墨色文字。原地改同一个实例，两边都能跟着变。
    /// 对象被 Freeze 过时无法改色，退回「替换资源」。
    /// </summary>
    private static void SetBrush(string key, string hex)
    {
        if (ColorConverter.ConvertFromString(hex) is Color color)
            SetBrush(key, color);
    }

    /// <summary>同上，直接给 Color（主题色背景染色那条路用）。</summary>
    private static void SetBrush(string key, Color color)
    {
        if (Application.Current is null) return;

        if (Application.Current.Resources[key] is SolidColorBrush existing && !existing.IsFrozen)
        {
            existing.Color = color;
            return;
        }

        Application.Current.Resources[key] = new SolidColorBrush(color);
    }

    private static void SetGradient(string key, string from, string to)
    {
        if (ColorConverter.ConvertFromString(from) is Color start &&
            ColorConverter.ConvertFromString(to) is Color end)
        {
            SetGradient(key, start, end);
        }
    }

    /// <summary>同上，直接给 Color（主题色背景染色那条路用）。</summary>
    private static void SetGradient(string key, Color start, Color end)
    {
        if (Application.Current is null) return;

        if (Application.Current.Resources[key] is LinearGradientBrush existing &&
            !existing.IsFrozen && existing.GradientStops.Count >= 2)
        {
            existing.GradientStops[0].Color = start;
            existing.GradientStops[1].Color = end;
            return;
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.787, 0.09),
            EndPoint   = new Point(0.213, 0.91),
        };
        brush.GradientStops.Add(new GradientStop(start, 0));
        brush.GradientStops.Add(new GradientStop(end, 1));

        Application.Current.Resources[key] = brush;
    }
}
