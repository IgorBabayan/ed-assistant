using Avalonia;
using Avalonia.Controls;

namespace ED.Assistant.Plugins.ExobiologyRoute.Views;

/// <summary>Frame-driven tweens for the planet rows: one callback per rendered frame, nothing between moves.</summary>
internal static class RowAnimation
{
    /// <summary>
    /// Runs <paramref name="step"/> once per rendered frame with the progress (0..1), ending with 1.
    /// Without a window (not shown yet) it jumps to the end.
    /// </summary>
    public static Task Run(Visual visual, TimeSpan duration, Action<double> step)
    {
        var top = TopLevel.GetTopLevel(visual);
        if (top is null)
        {
            step(1);
            return Task.CompletedTask;
        }

        var done = new TaskCompletionSource();
        TimeSpan? start = null;

        void Frame(TimeSpan now)
        {
            start ??= now;
            var t = Progress(now - start.Value, duration);
            step(t);
            if (t < 1)
                top.RequestAnimationFrame(Frame);
            else
                done.TrySetResult();
        }

        step(0);
        top.RequestAnimationFrame(Frame);
        return done.Task;
    }

    internal static double Progress(TimeSpan elapsed, TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 1 : Math.Clamp(elapsed / duration, 0d, 1d);

    /// <summary>Cubic ease-in-out: starts and ends gently.</summary>
    internal static double EaseInOut(double t) =>
        t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    /// <summary>Cubic ease-out: fast, then settles.</summary>
    internal static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);
}
