using System.Diagnostics;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Presentation.Views.Settings;

public partial class SettingsWindow : Window
{
	private SettingsViewModel? _viewModel;

	public SettingsWindow()
	{
		InitializeComponent();
		Closed += OnClosed;
	}

	protected override void OnDataContextChanged(EventArgs e)
	{
		if (_viewModel is not null)
		{
			_viewModel.CloseRequested -= OnCloseRequested;
		}

		base.OnDataContextChanged(e);

		_viewModel = DataContext as SettingsViewModel;
		if (_viewModel is not null)
		{
			_viewModel.CloseRequested += OnCloseRequested;
		}
	}

	private void OnClosed(object? sender, EventArgs e)
	{
		if (_viewModel is not null)
		{
			_viewModel.CloseRequested -= OnCloseRequested;
			_viewModel = null;
		}

		Closed -= OnClosed;
	}

	private void OnCloseRequested(bool? result) => Close(result);

	// The save and open dialogs belong to the window; the view model gets the stream
	private async void OnBackupClick(object? sender, RoutedEventArgs e)
	{
		try
		{
			if (_viewModel is not { } vm || !StorageProvider.CanSave)
				return;

			var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
			{
				Title = "Back up ED Assistant settings",
				SuggestedFileName = BackupSettingsViewModel.SuggestedFileName(DateTime.Now),
				DefaultExtension = "zip",
				FileTypeChoices = [new FilePickerFileType("ED Assistant backup") { Patterns = ["*.zip"] }]
			});
			if (file is null)
				return;

			await using var stream = await file.OpenWriteAsync();
			await vm.Backup.BackupAsync(stream);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Backing up the settings failed: {ex}");
		}
	}

	private async void OnRestoreClick(object? sender, RoutedEventArgs e)
	{
		try
		{
			if (_viewModel is not { } vm || !StorageProvider.CanOpen)
				return;

			var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
			{
				Title = "Restore ED Assistant settings",
				AllowMultiple = false,
				FileTypeFilter = [new FilePickerFileType("ED Assistant backup") { Patterns = ["*.zip"] }]
			});
			if (files.Count == 0)
				return;

			await using var stream = await files[0].OpenReadAsync();
			await vm.Backup.RestoreAsync(stream);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Restoring the settings failed: {ex}");
		}
	}
}