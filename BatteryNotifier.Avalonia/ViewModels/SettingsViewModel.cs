using System;
using System.Collections.ObjectModel;
using System.Reactive;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Utils;
using ReactiveUI;
using Serilog;

namespace BatteryNotifier.Avalonia.ViewModels;

public sealed class SettingsViewModel : ReactiveObject, IDisposable
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("SettingsViewModel");
    private readonly AppSettings _settings = AppSettings.Instance;
    private readonly Debouncer _volumeSave = new();
    private int _loggedVolume = AppSettings.Instance.AlertVolume;
    private bool _disposed;

    private const int MaxAlerts = 5;

    public ReactiveCommand<Unit, Unit> BackCommand { get; }
    public ReactiveCommand<Unit, Unit> SetSystemThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> SetLightThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> SetDarkThemeCommand { get; }
    public ReactiveCommand<Unit, Unit> AddAlertCommand { get; }
    public ReactiveCommand<NotificationPosition, Unit> SetPositionCommand { get; }

    public ObservableCollection<AlertRowViewModel> Alerts { get; } = new();

    public SettingsViewModel(Action navigateBack)
    {
        BackCommand = ReactiveCommand.Create(navigateBack);

        LoadAlerts();

        SetSystemThemeCommand = ReactiveCommand.Create(() => ApplyTheme(ThemeMode.System, ThemeVariant.Default));
        SetLightThemeCommand = ReactiveCommand.Create(() => ApplyTheme(ThemeMode.Light, ThemeVariant.Light));
        SetDarkThemeCommand = ReactiveCommand.Create(() => ApplyTheme(ThemeMode.Dark, ThemeVariant.Dark));

        AddAlertCommand = ReactiveCommand.Create(AddAlert);
        SetPositionCommand = ReactiveCommand.Create<NotificationPosition>(pos => NotificationPosition = pos);
    }

    private void LoadAlerts()
    {
        foreach (var alert in _settings.Alerts)
        {
            Alerts.Add(CreateAlertRow(alert));
        }
    }

    private AlertRowViewModel CreateAlertRow(BatteryAlert alert)
    {
        return new AlertRowViewModel(alert, SaveAlerts, DeleteAlert);
    }

    private void AddAlert()
    {
        if (Alerts.Count >= MaxAlerts) return;

        var alert = new BatteryAlert
        {
            Label = $"Alert {Alerts.Count + 1}",
            LowerBound = 20,
            UpperBound = 80,
            IsEnabled = true,
            Sound = "builtin:Harp",
            FlashColor = AlertAccent.BlueHex
        };

        _settings.Alerts.Add(alert);
        Logger.Information("Alert '{Label}' ({Id}) added", alert.Label, alert.Id);
        Alerts.Add(CreateAlertRow(alert));
        SaveAlerts(rangeChanged: true);
        this.RaisePropertyChanged(nameof(CanAddAlert));
    }

    private void DeleteAlert(AlertRowViewModel row)
    {
        _settings.Alerts.RemoveAll(a => a.Id == row.Id);
        Alerts.Remove(row);
        Logger.Information("Alert '{Label}' ({Id}) removed", row.Label, row.Id);
        row.Dispose();
        SaveAlerts(rangeChanged: true);
        this.RaisePropertyChanged(nameof(CanAddAlert));
    }

    private void SaveAlerts(bool rangeChanged = false)
    {
        _settings.Save();

        if (rangeChanged)
        {
            Logger.Information("Alert range changed — resetting notification trackers and forcing re-check");
            NotificationService.Instance.ClearPendingNotifications();
            AlertEvaluationService.Instance.ResetAll();

            try { BatteryMonitorService.Instance.ForceCheck(); }
            catch (InvalidOperationException ex) { Logger.Debug(ex, "Battery monitoring unavailable — skipping re-check"); }
        }
    }

    public bool CanAddAlert => Alerts.Count < MaxAlerts;

    private void ApplyTheme(ThemeMode mode, ThemeVariant variant)
    {
        if (_settings.ThemeMode != mode) LogChange(mode, nameof(ThemeMode));
        _settings.ThemeMode = mode;
        _settings.Save();
        this.RaisePropertyChanged(nameof(IsSystemTheme));
        this.RaisePropertyChanged(nameof(IsLightTheme));
        this.RaisePropertyChanged(nameof(IsDarkTheme));
        this.RaisePropertyChanged(nameof(ThemeIndex));
        if (Application.Current != null)
            Application.Current.RequestedThemeVariant = variant;
    }

    public bool IsSystemTheme => _settings.ThemeMode == ThemeMode.System;
    public bool IsLightTheme => _settings.ThemeMode == ThemeMode.Light;
    public bool IsDarkTheme => _settings.ThemeMode == ThemeMode.Dark;

    public int ThemeIndex => _settings.ThemeMode switch
    {
        ThemeMode.Light => 0,
        ThemeMode.Dark => 2,
        _ => 1,
    };

    private static void LogChange(object value, [CallerMemberName] string? setting = null) =>
        Logger.Information("Setting {Setting} changed to {Value}", setting, value switch
        {
            true => "on",
            false => "off",
            _ => value,
        });

    private void SaveAndNotify(object value, [CallerMemberName] string? property = null)
    {
        _settings.Save();
        LogChange(value, property);
        this.RaisePropertyChanged(property);
    }

    public bool LaunchAtStartup
    {
        get => _settings.LaunchAtStartup;
        set
        {
            if (_settings.LaunchAtStartup == value) return;
            _settings.LaunchAtStartup = value;
            SaveAndNotify(value);
            StartupManager.SetStartup(value);
        }
    }

    public bool AutoCheckForUpdates
    {
        get => _settings.AutoCheckForUpdates;
        set
        {
            if (_settings.AutoCheckForUpdates == value) return;
            _settings.AutoCheckForUpdates = value;
            SaveAndNotify(value);
        }
    }

    public bool ScreenFlashEnabled
    {
        get => _settings.ScreenFlashEnabled;
        set
        {
            if (_settings.ScreenFlashEnabled == value) return;
            _settings.ScreenFlashEnabled = value;
            SaveAndNotify(value);
        }
    }

    public bool AcAlerts
    {
        get => _settings.AcAlerts;
        set
        {
            if (_settings.AcAlerts == value) return;
            _settings.AcAlerts = value;
            SaveAndNotify(value);
        }
    }

    public int AlertVolume
    {
        get => _settings.AlertVolume;
        set
        {
            if (_settings.AlertVolume == value) return;
            _settings.AlertVolume = value;
            _volumeSave.Debounce(() => Dispatcher.UIThread.Post(SaveVolume), 400);
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(AlertVolumeDisplay));
        }
    }

    private void SaveVolume()
    {
        _settings.Save();
        if (_loggedVolume == AlertVolume) return;
        _loggedVolume = AlertVolume;
        LogChange(AlertVolumeDisplay, nameof(AlertVolume));
    }

    public string AlertVolumeDisplay => AlertVolume <= 0 ? "Muted" : $"{AlertVolume}%";

    public NotificationPosition NotificationPosition
    {
        get => _settings.NotificationPosition;
        set
        {
            if (_settings.NotificationPosition == value) return;
            _settings.NotificationPosition = value;
            SaveAndNotify(value);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var alert in Alerts)
        {
            alert.Dispose();
        }
        _volumeSave.Dispose();
        SaveVolume();
    }
}
