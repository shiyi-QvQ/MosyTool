using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Mosytool.Services;
using Wpf.Ui.Appearance;

namespace Mosytool;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (DriverOps.TryHandle(e.Args, out var driverExitCode))
        {
            Shutdown(driverExitCode);
            return;
        }

        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            WriteCrashLog(args.Exception);
            Dialogs.Show(
                $"程序发生未处理的错误，详细信息已写入：\n{GetLogPath()}\n\n{args.Exception.Message}",
                "Mosytool 错误", System.Windows.MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            WriteCrashLog(args.ExceptionObject as Exception ?? new Exception(args.ExceptionObject.ToString()));
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog(args.Exception);
            args.SetObserved();
        };

        SettingsService.Load();
        AdbService.Initialize();
        MagiskbootService.Initialize();
        KernelSuPatchService.Initialize();
        LkmPatchService.Initialize();
        PenumbraService.Initialize();
        QualcommService.Initialize();

        ThemeService.Initialize();

        Controls.PageTransition.Install();
        Controls.PressMotion.Install();

        // 主窗口实例先交给主题服务接管「跟随系统」监听：
        // 句柄未创建时内部会等 SourceInitialized 再装窗口消息钩子（只需挂一次）。
        var mainWindow = new MainWindow();
        ThemeService.WatchSystemTheme(mainWindow);
        mainWindow.Show();
    }

    public static bool CleanupCompleted { get; private set; }

    public static bool ForceExiting { get; private set; }

    public static void ExitImmediately()
    {
        ForceExiting = true;
        Current?.Shutdown();
    }

    public static async Task RunShutdownCleanupAsync(Action<string, int>? onStep = null)
    {
        if (CleanupCompleted) return;
        CleanupCompleted = true;

        onStep?.Invoke("正在关闭 adb 进程…", -1);
        await Task.Run(AdbService.StopAdbServer).ConfigureAwait(true);
        await Task.Delay(160).ConfigureAwait(true);

        onStep?.Invoke("正在关闭 fastboot 进程…", 0);
        await Task.Run(() => AdbService.KillOwnProcesses("fastboot")).ConfigureAwait(true);
        await Task.Delay(160).ConfigureAwait(true);

        onStep?.Invoke("正在清理软件进程…", 1);
        ScrcpyService.StopRunning();
        await Task.Run(() => AdbService.KillOwnProcesses("scrcpy", "magiskboot", "kptools", "ksud", "adb"))
                  .ConfigureAwait(true);

        try { PenumbraService.CloseSession(); } catch {  }

        await Task.Delay(200).ConfigureAwait(true);

        onStep?.Invoke("清理完成，正在退出…", 2);
        await Task.Delay(260).ConfigureAwait(true);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 先摘掉系统主题监听钩子（放在服务/资源清理之前），避免窗口句柄销毁后仍持有回调。
        ThemeService.Unwatch();

        if (!CleanupCompleted)
        {
            CleanupCompleted = true;

            ScrcpyService.StopRunning();

            AdbService.Shutdown();

            PenumbraService.CloseSession();
        }

        base.OnExit(e);
    }

    private static string GetLogPath()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mosytool");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "crash.log");
        }
        catch
        {
            return Path.Combine(Path.GetTempPath(), "Mosytool-crash.log");
        }
    }

    private static void WriteCrashLog(Exception ex)
    {
        try
        {
            File.AppendAllText(GetLogPath(),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{typeof(App).Assembly.GetName().Version}\n" +
                $"{ex}\n\n");
        }
        catch
        {
        }
    }

    public static void ApplyAccent(Color color)
    {
        ApplicationAccentColorManager.Apply(color, ThemeService.CurrentTheme, false, false);

        if (Application.Current is null) return;

        // WPF-UI 把 Primary 按钮的文字固定给白色：强调色一偏亮（比如亮蓝 #60CDFF），
        // 白字在按钮底上只有 2:1 左右的对比度，看起来「发虚」、看不清。
        // 这里按按钮实际底色算一张「配白字还是配黑字」，亮底换近黑字，暗底保持白字。
        var surface = ResolveAccentSurface(color);
        var onAccent = RelativeLuminance(surface) > 0.42
            ? Color.FromRgb(0x10, 0x16, 0x1E)
            : Colors.White;
        Application.Current.Resources["Mt.Button.PrimaryForegroundBrush"] = new SolidColorBrush(onAccent);

        // 强调色当文字或图标用（节标题图标、标题栏图标）：
        // 深色底上把偏暗的强调色提亮一档，浅色底上把偏亮的强调色压暗一档，保证读得清。
        var lum = RelativeLuminance(color);
        var accentText = ThemeService.IsDark
            ? (lum < 0.35 ? Mix(color, Colors.White, 0.35) : color)
            : (lum > 0.45 ? Mix(color, Colors.Black, 0.35) : color);
        Application.Current.Resources["AccentTextFillColorPrimaryBrush"] = new SolidColorBrush(accentText);

        // 主题色换的是整个软件的背景：按低比例把强调色混进窗口底与实体背景，
        // 只改氛围不改深浅（浅色仍是浅底），文字对比度令牌不受影响。
        ThemeService.ApplyAccentTint(color);
    }

    /// <summary>
    /// Primary 按钮的实际底色：优先读强调色管理器写回资源的画刷；
    /// 半透明底先按窗口背景铺一层再取色，否则算出来的亮度偏乐观。
    /// </summary>
    private static Color ResolveAccentSurface(Color fallback)
    {
        var brush = Application.Current?.Resources["AccentFillColorDefaultBrush"] as SolidColorBrush;
        var color = brush?.Color ?? fallback;
        if (color.A == 0xFF) return color;

        var backdrop = ThemeService.IsDark ? Color.FromRgb(0x12, 0x17, 0x1F) : Color.FromRgb(0xF7, 0xF8, 0xFA);
        var a = color.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(color.R * a + backdrop.R * (1 - a)),
            (byte)Math.Round(color.G * a + backdrop.G * (1 - a)),
            (byte)Math.Round(color.B * a + backdrop.B * (1 - a)));
    }

    /// <summary>WCAG 相对亮度，用来判断一块底色上该配白字还是黑字。</summary>
    private static double RelativeLuminance(Color c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static Color Mix(Color from, Color to, double ratio) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * ratio),
        (byte)Math.Round(from.G + (to.G - from.G) * ratio),
        (byte)Math.Round(from.B + (to.B - from.B) * ratio));
}
