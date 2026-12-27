using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using Avalonia.Media;
using Avalonia.Threading;
using BatteryNotifier.Avalonia.Services;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Managers;
using BatteryNotifier.Core.Models;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Utils;
using ReactiveUI;
using Serilog;

namespace BatteryNotifier.Avalonia.ViewModels;

public sealed class AlertRowViewModel : ReactiveObject, IDisposable
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("AlertRowViewModel");
    private readonly Debouncer _editSave = new();
    private readonly BatteryAlert _alert;
    private readonly Action<bool> _onChanged;
    private bool _disposed;

    private string _label;
    private int _lowerBound;
    private int _upperBound;
    private bool _isEnabled;
    private string? _flashColor;

    public string Id => _alert.Id;
    public bool IsDefault => _alert.Id is BatteryAlert.FullBatteryId or BatteryAlert.LowBatteryId;
    public bool CanDelete => !IsDefault;

    private bool _isEditingLabel;

    public bool IsEditingLabel
    {
        get => _isEditingLabel;
        set
        {
            this.RaiseAndSetIfChanged(ref _isEditingLabel, value);
            this.RaisePropertyChanged(nameof(ShowLabelDisplay));
            this.RaisePropertyChanged(nameof(ShowLabelEditor));
        }
    }

    public bool ShowLabelDisplay => CanDelete && !_isEditingLabel;
    public bool ShowLabelEditor => CanDelete && _isEditingLabel;

    public static IReadOnlyList<FlashColorOption> FlashColorOptions { get; } =
    [
        new("Green", AlertAccent.GreenHex),
        new("Amber", AlertAccent.AmberHex),
        new("Blue", AlertAccent.BlueHex),
        new("Purple", AlertAccent.PurpleHex),
        new("Red", AlertAccent.RedHex),
    ];

    public Interaction<(string? SettingsValue, string Title), SoundPickerItem?> OpenSoundPickerInteraction { get; } = new();
    public ReactiveCommand<Unit, Unit> OpenSoundPickerCommand { get; }
    public ReactiveCommand<Unit, Unit> PreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> DeleteCommand { get; }

    public AlertRowViewModel(BatteryAlert alert, Action<bool> onChanged, Action<AlertRowViewModel> onDelete)
    {
        _alert = alert;
        _onChanged = onChanged;
        _label = alert.Label;
        _lowerBound = alert.LowerBound;
        _upperBound = alert.UpperBound;
        _isEnabled = alert.IsEnabled;
        _flashColor = alert.FlashColor;

        UpdateSoundDisplayName();

        OpenSoundPickerCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            var result = await OpenSoundPickerInteraction.Handle((_alert.Sound, _label));
            if (result != null)
            {
                _alert.Sound = result.SettingsValue;
                if (AppSettings.Instance.ScreenFlashEnabled)
                    FlashSequenceLibrary.Instance.EnsureGenerated(result.SettingsValue);
                UpdateSoundDisplayName();
                Logger.Information("Alert '{Label}' ({Id}) sound changed to {Sound}", _label, _alert.Id, SoundDisplayName);
                _onChanged(false);
            }
        });

        PreviewCommand = ReactiveCommand.Create(TogglePreview);
        DeleteCommand = ReactiveCommand.Create(() => onDelete(this));
    }

    private void SaveSoon() => _editSave.Debounce(() => Dispatcher.UIThread.Post(SyncAndSave), 500);

    private void SyncAndSave()
    {
        var rangeChanged = _alert.LowerBound != _lowerBound || _alert.UpperBound != _upperBound;

        if (_alert.Label != _label)
            Logger.Information("Alert '{OldLabel}' ({Id}) renamed to '{Label}'", _alert.Label, _alert.Id, _label);

        _alert.Label = _label;
        _alert.LowerBound = _lowerBound;
        _alert.UpperBound = _upperBound;
        _alert.IsEnabled = _isEnabled;
        _alert.FlashColor = _flashColor;

        if (rangeChanged)
        {
            Logger.Information("Alert '{Label}' ({Id}) range changed to {Lower}%–{Upper}%",
                _label, _alert.Id, _lowerBound, _upperBound);
            RaiseAccentChanged();
        }

        _onChanged(rangeChanged);
    }

    public string Label
    {
        get => _label;
        set
        {
            if (_label == value) return;
            this.RaiseAndSetIfChanged(ref _label, value);
            SaveSoon();
        }
    }

    public int LowerBound
    {
        get => _lowerBound;
        set
        {
            if (_lowerBound == value) return;
            this.RaiseAndSetIfChanged(ref _lowerBound, value);
            SaveSoon();
        }
    }

    public int UpperBound
    {
        get => _upperBound;
        set
        {
            if (_upperBound == value) return;
            this.RaiseAndSetIfChanged(ref _upperBound, value);
            SaveSoon();
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value) return;
            this.RaiseAndSetIfChanged(ref _isEnabled, value);
            Logger.Information("Alert '{Label}' ({Id}) turned {State}", _label, _alert.Id, value ? "on" : "off");
            SyncAndSave();
        }
    }

    public string? FlashColor
    {
        get => _flashColor;
        set
        {
            if (_flashColor == value) return;
            this.RaiseAndSetIfChanged(ref _flashColor, value);
            Logger.Information("Alert '{Label}' ({Id}) color changed to {Color}", _label, _alert.Id, SelectedFlashColorOption.Name);
            this.RaisePropertyChanged(nameof(SelectedFlashColorOption));
            RaiseAccentChanged();
            SyncAndSave();
        }
    }

    private Color AccentColor
    {
        get
        {
            if (Color.TryParse(_flashColor, out var chosen)) return chosen;
            return _alert.Tone == AlertTone.Low ? AlertAccent.Amber : AlertAccent.Green;
        }
    }

    public IBrush AccentBrush => new SolidColorBrush(AccentColor);

    private void RaiseAccentChanged()
    {
        this.RaisePropertyChanged(nameof(AccentBrush));
    }

    public FlashColorOption SelectedFlashColorOption
    {
        get => FlashColorOptions.FirstOrDefault(o => o.Color == AccentColor) ?? FlashColorOptions[0];
        set => FlashColor = value.Hex;
    }

    public string SoundDisplayName
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    } = SoundPickerItem.NoSound;

    private void UpdateSoundDisplayName()
    {
        var sound = _alert.Sound;
        if (string.IsNullOrEmpty(sound))
            SoundDisplayName = SoundPickerItem.NoSound;
        else if (BuiltInSounds.IsBuiltIn(sound))
            SoundDisplayName = BuiltInSounds.GetName(sound) ?? "Unknown";
        else if (CustomSoundsLibrary.IsCustom(sound))
        {
            var fileName = CustomSoundsLibrary.GetFileName(sound);
            SoundDisplayName = fileName != null ? Path.GetFileNameWithoutExtension(fileName) : "Custom sound";
        }
        else if (BundledSounds.IsBundled(sound))
        {
            var fileName = BundledSounds.GetFileName(sound);
            SoundDisplayName = fileName != null ? Path.GetFileNameWithoutExtension(fileName) : "Bundled sound";
        }
        else
            SoundDisplayName = Path.GetFileName(sound) ?? "Custom file";
    }

    public bool IsPreviewing
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(PreviewButtonText));
        }
    }

    public string PreviewButtonText => IsPreviewing ? "Stop" : "Preview";

    private void TogglePreview()
    {
        var displayService = NotificationDisplayService.Current;
        if (displayService == null) return;

        if (IsPreviewing)
        {
            displayService.DismissAll();
            return;
        }

        var notification = new NotificationMessageEventArgs
        {
            Message = $"Preview — {_label} ({_lowerBound}%–{_upperBound}%)",
            Tag = _alert.Id
        };

        IsPreviewing = true;
        displayService.ShowNotification(notification, _alert, playSound: true,
            onClosed: () => IsPreviewing = false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _editSave.Dispose();
        if (_alert.Label != _label || _alert.LowerBound != _lowerBound || _alert.UpperBound != _upperBound)
            SyncAndSave();
    }
}

public sealed class FlashColorOption
{
    public string Name { get; }
    public string Hex { get; }
    public Color Color { get; }
    public IBrush PreviewBrush { get; }

    public FlashColorOption(string name, string hex)
    {
        Name = name;
        Hex = hex;
        Color = Color.Parse(hex);
        PreviewBrush = new SolidColorBrush(Color);
    }

    public override bool Equals(object? obj) => obj is FlashColorOption o &&
        string.Equals(Hex, o.Hex, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Hex);
}
