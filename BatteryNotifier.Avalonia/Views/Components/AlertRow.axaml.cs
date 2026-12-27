using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using BatteryNotifier.Avalonia.Services;
using BatteryNotifier.Avalonia.ViewModels;

namespace BatteryNotifier.Avalonia.Views.Components;

public partial class AlertRow : UserControl
{
    private static readonly TimeSpan BackdropFadeDuration = TimeSpan.FromMilliseconds(140);

    private IDisposable? _interactionHandler;

    public AlertRow()
    {
        InitializeComponent();
    }

    private async void OnDeleteAlertClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AlertRowViewModel vm) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;

        var confirmed = await ConfirmDialog.ShowAsync(owner,
            "Remove alert?",
            string.IsNullOrWhiteSpace(vm.Label)
                ? "This alert will be removed."
                : $"“{vm.Label}” will be removed.",
            "Remove").ConfigureAwait(true);

        (owner as MainWindow)?.ScheduleAutoHideCheck();

        if (confirmed)
            vm.DeleteCommand.Execute().Subscribe();
    }

    private void OnEditLabelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AlertRowViewModel vm) return;

        vm.IsEditingLabel = true;
        var box = this.FindControl<TextBox>("LabelEditBox");
        Dispatcher.UIThread.Post(() =>
        {
            box?.Focus();
            box?.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void OnLabelEditLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AlertRowViewModel vm)
            vm.IsEditingLabel = false;
    }

    private void OnConfirmLabelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is AlertRowViewModel vm)
            vm.IsEditingLabel = false;
    }

    private void OnLabelEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape && DataContext is AlertRowViewModel vm)
        {
            vm.IsEditingLabel = false;
            e.Handled = true;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        _interactionHandler?.Dispose();
        _interactionHandler = null;

        if (DataContext is AlertRowViewModel vm)
            _interactionHandler = vm.OpenSoundPickerInteraction.RegisterHandler(async ctx =>
                ctx.SetOutput(TopLevel.GetTopLevel(this) is Window owner
                    ? await PickSoundAsync(owner, ctx.Input.SettingsValue, ctx.Input.Title).ConfigureAwait(true)
                    : null));
    }

    private static async Task<SoundPickerItem?> PickSoundAsync(Window owner, string? settingsValue, string title)
    {
        var dismissBackdrop = ShowBackdrop(owner);
        try
        {
            var picker = new SoundPickerWindow { DataContext = new SoundPickerViewModel(settingsValue, title) };
            (owner as MainWindow)?.NotifyShown();
            picker.Closing += (_, _) => dismissBackdrop();
            return await picker.ShowLightDismiss(owner).ConfigureAwait(true);
        }
        finally
        {
            dismissBackdrop();
            if (owner is MainWindow main) ReturnFocusTo(main);
        }
    }

    private static Action ShowBackdrop(Window owner)
    {
        if (FindRootPanel(owner) is not { } host) return () => { };

        var backdrop = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)),
            IsHitTestVisible = false,
            Margin = new Thickness(-4),
            ZIndex = 100
        };
        host.Children.Add(backdrop);

        var dismissed = false;
        return () =>
        {
            if (dismissed) return;
            dismissed = true;

            backdrop.Transitions =
            [
                new DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = BackdropFadeDuration,
                    Easing = new CubicEaseOut()
                }
            ];
            backdrop.Opacity = 0;
            DispatcherTimer.RunOnce(() => host.Children.Remove(backdrop), BackdropFadeDuration);
        };
    }

    private static void ReturnFocusTo(MainWindow main)
    {
        main.NotifyShown();

        DispatcherTimer.RunOnce(() =>
        {
            if (!main.IsActive && AppFocusTracker.IsApplicationFocused() == true)
                main.Activate();

            main.ScheduleAutoHideCheck();
        }, TimeSpan.FromMilliseconds(50));
    }

    private static Panel? FindRootPanel(Window window)
    {
        if (window.Content is Panel panel)
            return panel;

        if (window.Content is Decorator decorator)
        {
            var child = decorator.Child;
            while (child is Decorator d)
                child = d.Child;
            if (child is Panel p)
                return p;
        }

        return null;
    }
}
