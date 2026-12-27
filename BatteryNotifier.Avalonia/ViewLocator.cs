using Avalonia.Controls;
using Avalonia.Controls.Templates;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Avalonia.Views;

namespace BatteryNotifier.Avalonia;

// .NET: trimming removes a view that is only found by name, so construct every view here.
public sealed class ViewLocator : IDataTemplate
{
    public Control Build(object? data) => new SettingsView { DataContext = data };

    public bool Match(object? data) => data is SettingsViewModel;
}
