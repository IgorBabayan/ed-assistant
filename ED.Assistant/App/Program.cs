using System.Diagnostics;
using Avalonia.Dialogs;
using ED.Assistant.Application.Diagnostics;
using ED.Assistant.Application.Instance;
using ED.Assistant.Application.Path;

namespace ED.Assistant.App;

internal static class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // First: whatever closes the app from here on leaves its reason in crash.log
        Crashes = CreateCrashLog();
        Crashes?.Attach();

        // Before Avalonia: a second start only brings the running window to the front and quits
        using var instance = ClaimInstance(out var alreadyRunning);
        if (alreadyRunning)
            return;

        instance?.Listen(App.ActivateMainWindow);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            // Shutting down: from here a new start (e.g. the update relaunching us) must wait for the lock
            // instead of being told to quit by this leaving copy
            instance?.StopListening();
            (Avalonia.Application.Current as App)?.DisposeServices();
        }
    }

    /// <summary>crash.log next to the settings; null when that folder can't be found.</summary>
    internal static CrashLog? Crashes { get; private set; }

    private static CrashLog? CreateCrashLog()
    {
        try
        {
            var configPath = new PathFinder(PlatformPathResolverFactory.Create()).GetConfigPath();
            return new CrashLog(IOPath.GetDirectoryName(configPath) ?? AppContext.BaseDirectory);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Can't set up the crash log: {ex}");
            return null;
        }
    }

    private static SingleInstance? ClaimInstance(out bool alreadyRunning)
    {
        try
        {
            var instance = SingleInstance.Claim(SingleInstance.DefaultLockDirectory, SingleInstance.DefaultPipeName);
            alreadyRunning = instance is null;
            return instance;
        }
        catch (Exception ex)
        {
            // The guard is a convenience: if its lock file can't be made at all, the app still starts
            Trace.WriteLine($"Single-instance check failed: {ex}");
            alreadyRunning = false;
            return null;
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer,
    // which finds it by reflection, so it has to stay public.
    // ReSharper disable once MemberCanBePrivate.Global
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

        if (!OperatingSystem.IsLinux())
            return builder;

        builder = builder.With(CreateX11Options());
        if (DesktopEnvironmentHelper.IsHyprland())
            builder = builder.UseManagedSystemDialogs();

        return builder;
    }

    /// <summary>
    /// X11 (and XWayland): the WM class matches StartupWMClass in the .desktop files, and windows that extend
    /// their client area get Avalonia-drawn decorations, so Linux shows our own title bar with the caption
    /// buttons drawn into it, like Windows, instead of the window manager's title bar above it.
    /// Dialogs without ExtendClientAreaToDecorationsHint keep the window manager's title bar.
    /// </summary>
    internal static X11PlatformOptions CreateX11Options()
    {
        var options = new X11PlatformOptions { WmClass = "ed-assistant" };
        // Marked experimental in Avalonia 12.1: the same drawn decorations Windows already uses
#pragma warning disable AVALONIA_X11_CSD
        options.EnableDrawnDecorations = true;
#pragma warning restore AVALONIA_X11_CSD
        return options;
    }
}
