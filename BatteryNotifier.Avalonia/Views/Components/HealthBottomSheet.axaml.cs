using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Avalonia.Views.Components;

public partial class HealthBottomSheet : UserControl
{
    private static readonly TransformOperations OffScreen = TransformOperations.Parse("translateY(383px)");
    private static readonly TransformOperations OnScreen = TransformOperations.Parse("translateY(0px)");
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(300);

    private IDisposable? _animation;

    public HealthBottomSheet()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is INotifyPropertyChanged npc)
            npc.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.IsHealthSheetOpen)) return;
        if (sender is not MainWindowViewModel vm) return;

        if (vm.IsHealthSheetOpen)
            AnimateOpen();
        else
            AnimateClose();
    }

    private void AnimateOpen()
    {
        _animation?.Dispose();

        BatteryHealthService.Instance.SetActivePolling(true);

        RootGrid.Opacity = 0;
        SheetPanel.RenderTransform = OffScreen;
        IsVisible = true;

        // Avalonia: transitions run only for changes made after the first frame.
        _animation = DispatcherTimer.RunOnce(() =>
        {
            RootGrid.Opacity = 1;
            SheetPanel.RenderTransform = OnScreen;
        }, TimeSpan.FromMilliseconds(16));
    }

    private void AnimateClose()
    {
        _animation?.Dispose();

        BatteryHealthService.Instance.SetActivePolling(false);

        RootGrid.Opacity = 0;
        SheetPanel.RenderTransform = OffScreen;

        _animation = DispatcherTimer.RunOnce(() => IsVisible = false, AnimationDuration);
    }

    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.IsHealthSheetOpen = false;
    }
}
