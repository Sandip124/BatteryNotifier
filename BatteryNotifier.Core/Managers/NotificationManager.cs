using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Core.Managers
{
    public class NotificationManager : IDisposable
    {
        private readonly SoundManager _soundManager;
        private bool _disposed;

        public NotificationManager(SoundManager soundManager)
        {
            _soundManager = soundManager;
        }

        /// <summary>Plays the sound of the alert named by the notification's tag.</summary>
        /// <param name="onSoundStarted">Fired when audio actually starts, or immediately if none plays.</param>
        public async Task PlayAlertSoundAsync(NotificationMessageEventArgs notification, Action onSoundStarted)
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
                onStarted: onSoundStarted).ConfigureAwait(false);
        }

        public void StopSound() => _soundManager.StopSound();

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _soundManager?.StopSound();
                _disposed = true;
            }
        }
    }
}
