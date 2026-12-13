using System.Diagnostics;
using Avalonia.Dialogs;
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

        builder = builder.With(new X11PlatformOptions { WmClass = "ed-assistant" });
        if (DesktopEnvironmentHelper.IsHyprland())
            builder = builder.UseManagedSystemDialogs();

        return builder;
    }
}
