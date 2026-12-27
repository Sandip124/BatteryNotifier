using Avalonia.Controls;
using Avalonia.Controls.Templates;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Avalonia.Views;

namespace BatteryNotifier.Avalonia;

// .NET: trimming removes a view that is only found by name, so construct every view here.
public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? data)
    {
        if (data is null)
            return null;

        Control? control = data switch
        {
            SettingsViewModel => new SettingsView(),
            _ => null,
        };

        if (control is null)
            return new TextBlock { Text = "Not Found: " + data.GetType().FullName };

        control.DataContext = data;
        return control;
    }

    public bool Match(object? data)
    {
        return data is ViewModelBase;
    }
}
