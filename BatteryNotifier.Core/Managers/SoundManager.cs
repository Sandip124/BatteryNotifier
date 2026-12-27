using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Utils;
using Serilog;
#if WINDOWS
using NAudio.Wave;
using NLayer.NAudioSupport;
#endif

namespace BatteryNotifier.Core.Managers
{
    public class SoundManager : IDisposable
    {
        private const int DefaultPlayDurationMs = 30000;

#if WINDOWS
        public const bool WindowsAudioCompiled = true;
#else
        public const bool WindowsAudioCompiled = false;
#endif

        private readonly ILogger _logger;
        private readonly Lock _playLock = new();
        [SuppressMessage("Usage", "CA2213", Justification = "A sound that is still stopping releases it after Dispose.")]
        private readonly SemaphoreSlim _onePlayer = new(1, 1);
        [SuppressMessage("Usage", "CA2213", Justification = "PlayAfterCurrentStopsAsync creates and disposes it.")]
        private CancellationTokenSource? _current;
        [SuppressMessage("Usage", "CA2213", Justification = "RunSubprocessOnce creates and disposes it.")]
        private Process? _currentProcess;
        private volatile bool _disposed;

        public SoundManager()
        {
            _logger = BatteryNotifierAppLogger.ForContext<SoundManager>();
        }

        public async Task PlaySoundAsync(string? source, bool loop = false,
            int durationMs = DefaultPlayDurationMs, int volumePercent = 100, Action? onStarted = null,
            CancellationToken cancellation = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var startedFired = 0;
            void FireStarted()
            {
                if (Interlocked.Exchange(ref startedFired, 1) == 0)
                    onStarted?.Invoke();
            }

            try
            {
                if (volumePercent <= 0) return;
                volumePercent = Math.Min(volumePercent, 100);

                var resolvedPath = ResolveSoundPath(source);
                if (resolvedPath == null) return;

                if (!ValidateSoundFile(resolvedPath)) return;

                await PlayAfterCurrentStopsAsync(
                    token => PlaySound(resolvedPath, loop, durationMs, volumePercent, token, FireStarted), cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex)
            {
                _logger.Verbose(ex, "Sound stopped before it ended.");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "An error occurred while playing sound.");
            }
            finally
            {
                FireStarted();
            }
        }

        private async Task PlayAfterCurrentStopsAsync(Action<CancellationToken> play, CancellationToken cancellation)
        {
            using var playback = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            lock (_playLock)
            {
                StopSound();
                _current = playback;
            }

            try
            {
                await _onePlayer.WaitAsync(playback.Token).ConfigureAwait(false);
                try { await Task.Run(() => play(playback.Token), playback.Token).ConfigureAwait(false); }
                finally { _onePlayer.Release(); }
            }
            finally
            {
                lock (_playLock)
                {
                    if (_current == playback) _current = null;
                }
            }
        }

        private string? ResolveSoundPath(string? source)
        {
            var resolvedPath = BuiltInSounds.Resolve(source);
            if (string.IsNullOrEmpty(resolvedPath) || !File.Exists(resolvedPath))
            {
                _logger.Warning("Sound source did not resolve to an existing file: source={Source} resolved={Resolved}",
                    source, resolvedPath);
                return null;
            }

            // macOS: /var is a link to /private/var, so compare canonical paths.
            if (!FileSafety.TryCanonicalize(resolvedPath, out var canonical) || !File.Exists(canonical))
            {
                _logger.Warning("Rejected invalid sound file path: {Path}", resolvedPath);
                return null;
            }

            return canonical;
        }

        private bool ValidateSoundFile(string path)
        {
            var fileInfo = new FileInfo(path);

            if (FileSafety.IsSymlink(fileInfo))
            {
                _logger.Warning("Rejected symlink sound file path: {Path}", path);
                return false;
            }

            if (FileSafety.ExceedsMaxSize(fileInfo))
            {
                _logger.Warning("Rejected oversized sound file ({Size} bytes): {Path}", fileInfo.Length, path);
                return false;
            }

            return true;
        }

        private void PlaySound(string source, bool loop, int durationMs, int volumePercent, CancellationToken token, Action onStarted)
        {
            _logger.Information(
                "PlaySound: source={Source} loop={Loop} durMs={Dur} vol={Vol} os=[mac={Mac} win={Win} linux={Linux}] windowsAudioCompiled={WinAudio}",
                source, loop, durationMs, volumePercent,
                OperatingSystem.IsMacOS(), OperatingSystem.IsWindows(), OperatingSystem.IsLinux(), WindowsAudioCompiled);

            if (OperatingSystem.IsMacOS())
                PlayWithSubprocess("afplay", null, source, loop, durationMs, volumePercent, token, onStarted);
#if WINDOWS
            else if (OperatingSystem.IsWindows())
                PlayWithNAudio(source, loop, durationMs, volumePercent, token, onStarted);
#else
            else if (OperatingSystem.IsLinux())
                PlayOnLinux(source, loop, durationMs, volumePercent, token, onStarted);
#endif
            else
            {
                _logger.Warning("Unsupported platform for sound playback");
                onStarted();
            }
        }

        private void PlayWithSubprocess(string command, string[]? extraArgs, string source,
            bool loop, int durationMs, int volumePercent, CancellationToken token, Action onStarted)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(durationMs);
            var firstAttempt = true;

            do
            {
                token.ThrowIfCancellationRequested();

                var startedSignal = firstAttempt ? onStarted : null;
                firstAttempt = false;

                if (!RunSubprocessOnce(command, extraArgs, source, volumePercent, deadline, token, startedSignal))
                    return;

            } while (loop && !token.IsCancellationRequested && DateTime.UtcNow < deadline);
        }

        private bool RunSubprocessOnce(string command, string[]? extraArgs, string source,
            int volumePercent, DateTime deadline, CancellationToken token, Action? onStarted)
        {
            var psi = new ProcessStartInfo
            {
                FileName = Constants.ResolveCommand(command),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            if (extraArgs != null)
            {
                foreach (var arg in extraArgs)
                    psi.ArgumentList.Add(arg);
            }
            AddVolumeArgs(psi, command, volumePercent);
            psi.ArgumentList.Add(source);

            using var process = new Process { StartInfo = psi };
            _currentProcess = process;

            try
            {
                process.Start();
                onStarted?.Invoke();
                return WaitForProcessOrCancel(process, deadline, token);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Subprocess sound playback failed ({Command})", command);
                return false;
            }
            finally
            {
                _currentProcess = null;
            }
        }

        private bool WaitForProcessOrCancel(Process process, DateTime deadline, CancellationToken token)
        {
            while (!process.WaitForExit(200))
            {
                if (token.IsCancellationRequested || DateTime.UtcNow >= deadline)
                {
                    KillProcess(process);
                    return false;
                }
            }
            return process.ExitCode == 0;
        }

        private static void AddVolumeArgs(ProcessStartInfo psi, string command, int volumePercent)
        {
            if (volumePercent >= 100) return;

            var linear = volumePercent / 100.0;
            var inv = CultureInfo.InvariantCulture;

            switch (command)
            {
                case "afplay":
                    psi.ArgumentList.Add("-v");
                    psi.ArgumentList.Add(linear.ToString("0.###", inv));
                    break;
                // Linux: paplay takes 0 to 65536.
                case "paplay":
                    psi.ArgumentList.Add($"--volume={(int)Math.Round(linear * 65536)}");
                    break;
                // Linux: pw-play takes a factor where 1.0 is unchanged.
                case "pw-play":
                    psi.ArgumentList.Add($"--volume={linear.ToString("0.###", inv)}");
                    break;
                case "mpv":
                    psi.ArgumentList.Add($"--volume={volumePercent.ToString(inv)}");
                    break;
                case "ffplay":
                    psi.ArgumentList.Add("-volume");
                    psi.ArgumentList.Add(volumePercent.ToString(inv));
                    break;
            }
        }

#if WINDOWS

        [SuppressMessage("Usage", "CA2213", Justification = "PlayWithNAudio creates and disposes it.")]
        private WaveOutEvent? _naudioDevice;

        private void PlayWithNAudio(string source, bool loop, int durationMs, int volumePercent, CancellationToken token, Action onStarted)
        {
            using var reader = CreateReaderStream(source);
            using var device = new WaveOutEvent { Volume = volumePercent / 100f };
            using var playbackDone = new ManualResetEventSlim(false);

            using var looped = loop ? new LoopStream(reader) : null;

            device.Init(looped ?? reader);
            device.PlaybackStopped += (_, _) =>
            {
                try { playbackDone.Set(); }
                catch (ObjectDisposedException ex) { _logger.Verbose(ex, "Playback stopped after it was released."); }
            };

            _naudioDevice = device;
            device.Play();
            onStarted();

            try
            {
                playbackDone.Wait(durationMs, token);
            }
            catch (OperationCanceledException ex) { _logger.Verbose(ex, "Sound stopped before it ended."); }
            finally
            {
                device.Stop();
                _naudioDevice = null;
            }
        }

        // NAudio: the default MP3 reader needs Media Foundation, which throws TypeLoadException in a
        // self-contained publish.
        private static WaveStream CreateReaderStream(string source)
        {
            if (source.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            {
                var builder = new Mp3FileReaderBase.FrameDecompressorBuilder(wf => new Mp3FrameDecompressor(wf));
                return new Mp3FileReaderBase(source, builder);
            }

            return new AudioFileReader(source);
        }

        private sealed class LoopStream : WaveStream
        {
            private readonly WaveStream _source;

            public LoopStream(WaveStream source) => _source = source;
            public override WaveFormat WaveFormat => _source.WaveFormat;
            public override long Length => _source.Length;
            public override long Position
            {
                get => _source.Position;
                set => _source.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                int totalRead = 0;
                while (totalRead < count)
                {
                    int read = _source.Read(buffer, offset + totalRead, count - totalRead);
                    if (read == 0)
                    {
                        if (_source.Position == 0) break;
                        _source.Position = 0;
                    }
                    totalRead += read;
                }
                return totalRead;
            }
        }
#else

        private void PlayOnLinux(string source, bool loop, int durationMs, int volumePercent, CancellationToken token, Action onStarted)
        {
            var (command, extraArgs) = FindLinuxAudioCommand(source);
            if (command != null)
            {
                _logger.Information("Linux audio player: {Command} {Args} for {Source}", command, extraArgs, source);
                PlayWithSubprocess(command, extraArgs, source, loop, durationMs, volumePercent, token, onStarted);
            }
            else
            {
                _logger.Warning("No audio playback command found on Linux (tried paplay, pw-play, aplay, mpv, ffplay)");
                onStarted();
            }
        }

        private static (string? cmd, string[]? args)? _linuxWavPlayer;
        private static (string? cmd, string[]? args)? _linuxCompressedPlayer;
        private static bool _linuxAudioScanned;

        private static (string? command, string[]? extraArgs) FindLinuxAudioCommand(string source)
        {
            if (!_linuxAudioScanned)
                ScanLinuxAudioCommands();

            var ext = Path.GetExtension(source).ToLowerInvariant();
            var needsDecoder = ext is ".mp3" or ".m4a" or ".aac" or ".ogg" or ".flac" or ".wma";

            if (needsDecoder)
                return _linuxCompressedPlayer ?? _linuxWavPlayer ?? (null, null);

            return _linuxWavPlayer ?? _linuxCompressedPlayer ?? (null, null);
        }

        private static void ScanLinuxAudioCommands()
        {
            _linuxAudioScanned = true;

            _linuxWavPlayer = FindFirstAvailable(
                ("paplay", null), ("pw-play", null), ("aplay", new[] { "-q" }));

            _linuxCompressedPlayer = FindFirstAvailable(
                ("mpv", new[] { "--no-video", "--really-quiet" }),
                ("ffplay", new[] { "-nodisp", "-autoexit", "-loglevel", "quiet" }));
        }

        private static (string cmd, string[]? args)? FindFirstAvailable(
            params (string cmd, string[]? args)[] candidates)
        {
            foreach (var entry in candidates)
            {
                if (!Path.IsPathRooted(Constants.ResolveCommand(entry.cmd))) continue;
                return entry;
            }
            return null;
        }

#endif

        public void StopSound()
        {
            try
            {
                lock (_playLock) _current?.Cancel();
                KillProcess(_currentProcess);
#if WINDOWS
                _naudioDevice?.Stop();
#endif
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "An error occurred while stopping sound playback.");
            }
        }

        private void KillProcess(Process? process)
        {
            if (process == null) return;
            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch (Exception ex) { _logger.Debug(ex, "The sound player had already ended."); }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed || !disposing) return;
            _disposed = true;

            StopSound();
        }
    }
}
