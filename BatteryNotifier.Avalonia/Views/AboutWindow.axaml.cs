using BatteryNotifier.Core.Utils;
using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BatteryNotifier.Core;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Avalonia.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        if (OperatingSystem.IsLinux())
        {
            WindowDecorations = WindowDecorations.None;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        }

        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        VersionText.Text = $"v{Constants.ApplicationVersion}";

        CloseButton.Click += (_, _) => Close();
        ViewSourceButton.Click += OnViewSource;
        DiagnosticsButton.Click += (_, _) => Services.DiagnosticsCommand.Generate(this);
    }

    public void ShowStandalone()
    {
        Show();
        Activate();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        UpdateRow.IsVisible = true;
        UpdateSpinner.IsVisible = true;
        UpdateStatusText.Text = "Checking for updates...";

        try
        {
            var result = await UpdateService.Instance.CheckForUpdateManualAsync().ConfigureAwait(false);

            Dispatcher.UIThread.Post(() =>
            {
                UpdateSpinner.IsVisible = false; 
                switch (result.Status)
                {
                    case CheckStatus.UpdateAvailable when result.Release != null:
                        UpdateStatusText.Text = $"Update available: v{result.Release.TagName?.TrimStart('v')}";
                        UpdateStatusText.Foreground = global::Avalonia.Media.Brushes.DodgerBlue;
                        UpdateStatusText.Cursor = new Cursor(StandardCursorType.Hand);
                        UpdateStatusText.PointerPressed += (_, _) => ProcessRunner.Open(result.Release.HtmlUrl);
                        break;
                    case CheckStatus.UpToDate:
                        UpdateStatusText.Text = "You're on the latest version";
                        DispatcherTimer.RunOnce(() => UpdateRow.IsVisible = false, TimeSpan.FromSeconds(3));
                        break;
                    default:
                        UpdateRow.IsVisible = false;
                        break;
                }
            });
        }
        catch (Exception ex)
        {
            BatteryNotifierAppLogger.ForContext<AboutWindow>().Debug(ex, "Update check failed");
            Dispatcher.UIThread.Post(() => UpdateRow.IsVisible = false);
        }
    }

    private void DragHandle_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }
        base.OnKeyDown(e);
    }

    private static void OnViewSource(object? sender, RoutedEventArgs e)
    {
        ProcessRunner.Open(Constants.SourceRepositoryUrl);
    }
}
