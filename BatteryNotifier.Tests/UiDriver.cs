using System.Reactive;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BatteryNotifier.Avalonia;
using BatteryNotifier.Avalonia.ViewModels;
using BatteryNotifier.Avalonia.Views;
using BatteryNotifier.Core.Services;
using ReactiveUI.Avalonia;

namespace BatteryNotifier.Tests;

internal sealed class UiDriver
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
        HeadlessUnitTestSession.StartNew(typeof(UiDriver), AvaloniaTestIsolationLevel.PerAssembly));

    private static Exception? _unhandled;

    private UiDriver(MainWindow window) => Window = window;

    internal MainWindow Window { get; }
    internal MainWindowViewModel ViewModel => (MainWindowViewModel)Window.DataContext!;
    internal ContentControl SettingsPanel => Window.FindControl<ContentControl>("SettingsContent")!;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .UseReactiveUI(rx => rx.WithExceptionHandler(Observer.Create<Exception>(ex => _unhandled = ex)));

    internal static Task Run(Func<UiDriver, Task> test) => Session.Value.Dispatch(async () =>
    {
        _unhandled = null;
        AppSettings.Instance.Alerts = AppSettings.CreateDefaultAlerts();
        AppSettings.Instance.Save();
        BatteryHealthService.Instance.Start();
        var window = new MainWindow { DataContext = new MainWindowViewModel() };
        window.Show();
        try
        {
            var ui = new UiDriver(window);
            await ui.FirstFrame().ConfigureAwait(true);
            await test(ui).ConfigureAwait(true);
            ThrowIfAnythingFailed();
        }
        finally
        {
            NotificationService.Instance.ResumeNotifications();
            ((IDisposable)window.DataContext).Dispose();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    private async Task FirstFrame()
    {
        var gear = ButtonFor(ViewModel.NavigateToSettingsCommand);
        for (var tries = 0; tries < 100 && ClickPoint(Window, gear) is null; tries++)
            await Wait(20).ConfigureAwait(true);
    }

    internal static void ThrowIfAnythingFailed()
    {
        if (_unhandled is { } error) throw new InvalidOperationException("The app raised an unhandled exception.", error);
    }

    internal IEnumerable<T> All<T>() where T : Control =>
        Window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    internal Button ButtonWithTip(string tip) => All<Button>().First(button => Equals(ToolTip.GetTip(button), tip));

    internal Button ButtonFor(object? command) => All<Button>().First(button => ReferenceEquals(button.Command, command));

    internal bool Click(Control control) => Click(Window, control);

    internal static bool Click(Window window, Control control)
    {
        if (ClickPoint(window, control) is not { } point) return false;
        ClickAt(window, point);
        return true;
    }

    private static Point? ClickPoint(Window window, Control control)
    {
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        return center is { } point && window.InputHitTest(point) is Visual hit
            && (hit == control || control.IsVisualAncestorOf(hit)) ? point : null;
    }

    internal void ClickAt(Point point) => ClickAt(Window, point);

    private static void ClickAt(Window window, Point point)
    {
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    internal void Type(string text)
    {
        Window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    internal static Task Wait(int milliseconds) => Task.Delay(milliseconds);

    internal static Task Settle() => Task.Delay(560);

    internal void SaveScreenshot(string name, Window? window = null)
    {
        var app = Application.Current!;
        var chosen = app.RequestedThemeVariant;
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            app.RequestedThemeVariant = theme;
            Dispatcher.UIThread.RunJobs();
            var frame = (window ?? Window).CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
            var folder = Directory.CreateDirectory(Path.Combine(RepositoryRoot.Path, "TestResults", "screenshots"));
            using var file = File.Create(Path.Combine(folder.FullName, $"{name}-{theme}.png"));
            frame.Save(file, PngBitmapEncoderOptions.Default);
        }
        app.RequestedThemeVariant = chosen;
    }

    internal static AppSettings SettingsOnDisk() => AppSettings.Load();
}
