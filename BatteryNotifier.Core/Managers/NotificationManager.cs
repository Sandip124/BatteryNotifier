using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Core.Managers
{
    public sealed class NotificationManager : IDisposable
    {
        private readonly SoundManager _soundManager = new();

        public async Task PlayAlertSoundAsync(NotificationMessageEventArgs notification, Action onSoundStarted, CancellationToken cancellation)
        {
            var settings = AppSettings.Instance;
            var sound = settings.Alerts.Find(a => a.Id == notification.Tag)?.Sound;
            if (string.IsNullOrEmpty(sound))
            {
                onSoundStarted();
                return;
            }

            await _soundManager.PlaySoundAsync(sound, loop: true,
                durationMs: Constants.NotificationDurationMs,
                volumePercent: settings.AlertVolume,
                onStarted: onSoundStarted, cancellation: cancellation).ConfigureAwait(false);
        }

        public void Dispose() => _soundManager.Dispose();
    }
}
