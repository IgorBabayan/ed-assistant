using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Hotkeys;
using ED.Assistant.Plugins;

namespace ED.Assistant.Application.Hotkeys;

/// <summary>The hotkeys' actions, run on the UI thread.</summary>
internal sealed class AppHotkeyActions(IOverlayService overlay, ISpeechService speech, SpeechService? voice = null) : IHotkeyActions
{
	public void Run(HotkeyAction action)
	{
		switch (action)
		{
			case HotkeyAction.StopSpeech:
				// Thread-safe, and the sooner the better
				speech.StopAll();
				break;
			case HotkeyAction.RepeatSpeech:
				// Thread-safe: queued for the voice's own thread
				voice?.RepeatLast();
				break;
			case HotkeyAction.ToggleOverlay:
				Dispatcher.UIThread.Post(overlay.Toggle);
				break;
			case HotkeyAction.ShowMainWindow:
				Dispatcher.UIThread.Post(ShowMainWindow);
				break;
		}
	}

	private static void ShowMainWindow()
	{
		if (global::Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
			return;
		if (window.WindowState == WindowState.Minimized)
			window.WindowState = WindowState.Normal;
		window.Show();
		window.Activate();
	}
}
