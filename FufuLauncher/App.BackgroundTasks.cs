/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using Windows.Media.Core;
using Windows.Media.Playback;
using FufuLauncher.Activation;

namespace FufuLauncher;

public partial class App
{
    #region Background Tasks

    private async Task PlayStartupSoundDelayedAsync()
    {
        try
        {
            await Task.Delay(800);
            await PlayStartupSoundAsync();
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.BackgroundTasks", $"Failed to play startup sound: {ex.Message}");
        }
    }

    private async Task CheckStoragePathsAsync()
    {
        try
        {
            if (AppPaths.StorageChangeFailed)
            {
                await Task.Delay(1200);
                await _mainDispatcherQueue.EnqueueAsync(() =>
                    WeakReferenceMessenger.Default.Send(new Messages.NotificationMessage(
                        "StoragePath_ChangeSkipped".GetLocalized(), "StoragePath_Error_CannotChange".GetLocalized(),
                        Messages.NotificationType.Warning, 0)));
                return;
            }
            if (!AppPaths.HasMissingPaths)
            {
                return;
            }

            var lines = new List<string>();

            if (AppPaths.MissingDataDir != null)
            {
                lines.Add(string.Format(
                    "StoragePath_MissingDir".GetLocalized(),
                    "AgreementPage_UserDataDir".GetLocalized()));
            }

            if (AppPaths.MissingCacheDir != null)
            {
                lines.Add(string.Format(
                    "StoragePath_MissingDir".GetLocalized(),
                    "AgreementPage_CacheDir".GetLocalized()));
            }

            lines.Add("StoragePath_MissingHint".GetLocalized());

            var notification = new Messages.NotificationMessage(
                "StoragePath_MissingTitle".GetLocalized(),
                string.Join(Environment.NewLine, lines),
                Messages.NotificationType.Warning,
                0);

            DebugLog.Info("App.BackgroundTasks", $"[AppPaths] Missing storage path: {string.Join(" | ", lines)}");

            await Task.Delay(1200);

            await _mainDispatcherQueue.EnqueueAsync(() =>
            {
                WeakReferenceMessenger.Default.Send(notification);
            });
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.BackgroundTasks", $"[AppPaths] Startup storage path check failed: {ex.Message}");
        }
    }

    internal async Task PlayStartupSoundAsync()
    {
        try
        {
            var localSettingsService = GetService<ILocalSettingsService>();

            var soundEnabled = await localSettingsService.ReadSettingAsync("IsStartupSoundEnabled");
            bool isSoundEnabled = soundEnabled != null && Convert.ToBoolean(soundEnabled);

            if (!isSoundEnabled) return;

            var soundPath = await localSettingsService.ReadSettingAsync("StartupSoundPath");
            if (soundPath == null || string.IsNullOrEmpty(soundPath.ToString())) return;

            string path = soundPath.ToString();
            if (!File.Exists(path))
            {
                DebugLog.Info("App.BackgroundTasks", $"Startup sound file not found: {path}");
                return;
            }

            await _mainDispatcherQueue.EnqueueAsync(() =>
            {
                try
                {
                    var mediaPlayer = new MediaPlayer();
                    MediaPlayerHelper.DisableSystemMediaControls(mediaPlayer);
                    mediaPlayer.Source = MediaSource.CreateFromUri(new Uri(path));
                    mediaPlayer.Volume = 0.7;

                    int disposed = 0;

                    void DisposeOnce()
                    {
                        if (Interlocked.Exchange(ref disposed, 1) == 0)
                        {
                            try
                            {
                                mediaPlayer.Dispose();
                            }
                            catch
                            {
                            }
                        }
                    }

                    mediaPlayer.MediaEnded += (s, e) => DisposeOnce();
                    mediaPlayer.MediaFailed += (s, e) => DisposeOnce();
                    mediaPlayer.Play();

                    var timer = _mainDispatcherQueue.CreateTimer();
                    timer.Interval = TimeSpan.FromSeconds(30);
                    timer.Tick += (s, e) =>
                    {
                        timer.Stop();
                        DisposeOnce();
                    };
                    timer.Start();
                }
                catch (Exception ex)
                {
                    DebugLog.Info("App.BackgroundTasks", $"Startup sound playback exception: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.BackgroundTasks", $"Startup sound processing failed: {ex.Message}");
        }
    }

    #endregion
}
