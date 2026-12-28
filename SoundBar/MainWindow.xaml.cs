// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes;
using FluentFlyout.Classes.Media;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Utils;
using FluentFlyout.Controls;
using FluentFlyout.Windows;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Classes.Services;
using FluentFlyoutWPF.Classes.Utils;
using FluentFlyoutWPF.ViewModels;
using FluentFlyoutWPF.Windows;
using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Windows.ApplicationModel;
using Windows.Media.Control;
using static FluentFlyout.Classes.NativeMethods;
using static FluentFlyoutWPF.Classes.Utils.MonitorUtil;
using static WindowsMediaController.MediaManager;


namespace FluentFlyoutWPF;

public partial class MainWindow : Window
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    private int WM_TASKBARCREATED, WM_SHELLHOOK;

    private CancellationTokenSource cts; // to close the flyout after a certain time
    private long _lastFlyoutTime = 0;
    private long _mediaFlyoutHideDeadlineTick = 0;

    public readonly WindowsMediaController.MediaManager mediaManager = new();

    // for detecting changes in settings (lazy way)
    private int _position = SettingsManager.Current.Position;
    private bool _layout = SettingsManager.Current.CompactLayout;
    private bool _repeatEnabled = SettingsManager.Current.RepeatEnabled;
    private bool _shuffleEnabled = SettingsManager.Current.ShuffleEnabled;
    private bool _playerInfoEnabled = SettingsManager.Current.PlayerInfoEnabled;
    private bool _centerTitleArtist = SettingsManager.Current.CenterTitleArtist;
    private bool _seekBarEnabled = SettingsManager.Current.SeekbarEnabled;
    private bool _alwaysDisplay = SettingsManager.Current.MediaFlyoutAlwaysDisplay;
    private bool _mediaSessionSupportsSeekbar = false; // default off to handle initialization
    private bool _acrylicEnabled = false; // default off to handle initialization

    static Mutex singleton = new Mutex(true, "SoundBar"); // to prevent multiple instances of the app

    private readonly int _seekbarUpdateInterval = 300;
    private readonly Timer _positionTimer;
    private bool _isActive;
    private bool _isDragging;
    private bool _isHiding = true;

    private DateTime _lastSelfUpdateTimestamp = DateTime.MinValue;

    internal TaskbarWindow? taskbarWindow;

    private VolumeMixerWindow? volumeMixerWindow;
    private readonly MediaCommandRouter _mediaCommandRouter = new(new WindowsSystemMediaKeySender());

    private readonly DispatcherTimer _displayRefreshTimer;
    private string _pendingDisplayRefreshReason = "Unknown";
    private bool _displayRefreshInProgress;
    private bool _isCleaningUp;

    internal static volatile bool ExplorerRestarting = false;
    internal static volatile bool DisplayChanging = false;
    private int _taskbarRecreateVersion;

    private readonly FantCover _songCover;
    private readonly bool _isPreviewMode;
    private string? _lastFlyoutTrackKey;

    internal MainWindow(bool previewMode)
    {
        _isPreviewMode = previewMode;
        DataContext = SettingsManager.Current;
        WindowHelper.SetNoActivate(this);
        WindowBlurHelper.ConfigureBorderlessFlyoutChrome(this);
        InitializeComponent();
        Opacity = 1;
        _songCover = new FantCover(
            SongImageBorder,
            SongImage,
            previousOverlay: SongImagePreviousOverlay,
            previousBrush: SongImagePrevious,
            scaleTarget: SongImageBorder);
        WindowHelper.SetTopmost(this);
        _displayRefreshTimer = new DispatcherTimer(DispatcherPriority.Background);
        cts = new CancellationTokenSource();
        _positionTimer = new Timer(_ => { }, null, Timeout.Infinite, Timeout.Infinite);
    }

    public MainWindow()
    {
        DataContext = SettingsManager.Current;
        WindowHelper.SetNoActivate(this); // prevents some fullscreen apps from minimizing
        WindowBlurHelper.ConfigureBorderlessFlyoutChrome(this);
        InitializeComponent();
        _songCover = new FantCover(
            SongImageBorder,
            SongImage,
            previousOverlay: SongImagePreviousOverlay,
            previousBrush: SongImagePrevious,
            scaleTarget: SongImageBorder);
        WindowHelper.SetTopmost(this); // more prevention of fullscreen apps minimizing

        _displayRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1000)
        };
        _displayRefreshTimer.Tick += DisplayRefreshTimer_Tick;

        if (!singleton.WaitOne(TimeSpan.Zero, true)) // if another instance is already running, close this one
        {
            // During Windows autostart, never pop open Settings if an instance is already running.
            if (!StartupRegistration.IsAutostartLaunch(Environment.GetCommandLineArgs()))
            {
                // Signal the existing instance to open settings
                try
                {
                    using (EventWaitHandle settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "SoundBar_OpenSettings"))
                    {
                        settingsEvent.Set();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "Failed to signal existing instance");
                }
            }

            Environment.Exit(0);
        }

        Logger.Info("Starting SoundBar MainWindow");

        // in the existing instance, listen for the signal to open settings
        Task.Run(() =>
        {
            try
            {
                using (EventWaitHandle settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "SoundBar_OpenSettings"))
                {
                    while (true)
                    {
                        settingsEvent.WaitOne();
                        Application.Current.Dispatcher.Invoke(() => { SettingsWindow.ShowInstance(); });
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Settings event listener error");
            }
        });

        try
        {
            SettingsManager.RestoreSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to restore settings: {ex.Message}");
            Logger.Error(ex, "Failed to restore settings");
        }

        // RestoreSettings may replace SettingsManager.Current instance, so rebind DataContext.
        DataContext = SettingsManager.Current;

        if (SettingsManager.Current.Startup == true)
        {
            try
            {
                StartupRegistration.Apply(true);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Failed to refresh startup registration");
            }
        }

        // display tray icon if enabled
        if (!SettingsManager.Current.NIconHide)
        {
            nIcon.Visibility = Visibility.Visible;
        }

        cts = new CancellationTokenSource();

        mediaManager.Start();

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -9999; // keep hidden off-screen across multi-monitor setups before the first animation
        Top = -9999;

        mediaManager.OnAnyMediaPropertyChanged += MediaManager_OnAnyMediaPropertyChanged;
        mediaManager.OnAnyPlaybackStateChanged += CurrentSession_OnPlaybackStateChanged;
        mediaManager.OnAnyTimelinePropertyChanged += MediaManager_OnAnyTimelinePropertyChanged;
        mediaManager.OnAnySessionOpened += MediaManager_OnAnySessionOpened;
        mediaManager.OnAnySessionClosed += MediaManager_OnAnySessionClosed;
        mediaManager.OnFocusedSessionChanged += MediaManager_OnFocusedSessionChanged;

        InitializeHeadsetControls();

        WM_TASKBARCREATED = RegisterWindowMessage("TaskbarCreated");
        WM_SHELLHOOK = RegisterWindowMessage("SHELLHOOK");
        RegisterShellHookWindow(new WindowInteropHelper(this).Handle);

        _positionTimer = new Timer(SeekbarUpdateUi, null, Timeout.Infinite, Timeout.Infinite);
        if (_seekBarEnabled && GetActiveMediaSession() is { } session)
        {
            UpdateSeekbarCurrentDuration(session.ControlSession.GetTimelineProperties().Position);
        }

        string previousVersion = SettingsManager.Current.LastKnownVersion;

        Dispatcher.Invoke(() =>
        {
            LocalizationManager.ApplyLocalization();

            string currentVersion = ChangelogService.CurrentVersion;

            if (string.IsNullOrWhiteSpace(SettingsManager.Current.LastViewedChangelogVersion))
            {
                SettingsManager.Current.LastViewedChangelogVersion =
                    string.IsNullOrWhiteSpace(previousVersion) ? currentVersion : previousVersion;
            }

            SettingsManager.Current.LastKnownVersion = currentVersion;
            Logger.Info($"SoundBar version: {SettingsManager.Current.LastKnownVersion}");

            FlowDirection = SettingsManager.Current.FlowDirection;
        });
    }

    public bool IsSessionAllowed(MediaSession? session)
    {
        if (session == null) return false;
        if (!SettingsManager.Current.AppFilteringEnabled) return true;

        string appId = session.Id ?? string.Empty;
        string appName = MediaPlayerData.GetAndCacheMediaPlayerData(appId).Item1 ?? appId;

        if (SettingsManager.Current.AppFilteringMode == 0) // Blacklist mode
        {
            if (SettingsManager.Current.BlockedApps != null &&
                SettingsManager.Current.BlockedApps.Any(b => MatchesFilterEntry(b, appName, appId)))
                return false;

            return true;
        }
        else // Whitelist mode
        {
            if (SettingsManager.Current.AllowedApps != null &&
                SettingsManager.Current.AllowedApps.Any(a => MatchesFilterEntry(a, appName, appId)))
                return true;

            return false;
        }
    }

    // display names are matched in full: entries always hold a whole app name, and a substring match let one entry
    // swallow others (blocking "Amazon Music" also blocked "Amazon Music SMTC Bridge"). the session id keeps substring
    // matching so an entry can still target a whole package or publisher
    private static bool MatchesFilterEntry(string entry, string appName, string appId)
    {
        if (string.IsNullOrWhiteSpace(entry)) return false; // an empty entry would match every session

        return appName.Equals(entry, StringComparison.OrdinalIgnoreCase) || appId.Contains(entry, StringComparison.OrdinalIgnoreCase);
    }

    public MediaSession? GetActiveMediaSession()
    {
        var validSessions = GetSwitchableSessions();
        if (validSessions.Count == 0)
            return null;

        string? activeId = FlyoutStateMachine.Current.ActiveSessionId;
        if (!string.IsNullOrEmpty(activeId))
        {
            var matched = validSessions.FirstOrDefault(s =>
                string.Equals(s.Id, activeId, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
                return matched;
        }

        var state = SyncStateMachineFromMediaManager();
        if (!string.IsNullOrEmpty(state.ActiveSessionId))
        {
            var matched = validSessions.FirstOrDefault(s =>
                string.Equals(s.Id, state.ActiveSessionId, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
                return matched;
        }

        return validSessions.FirstOrDefault();
    }

    public float? GetActiveMediaAppVolume()
    {
        if (volumeMixerWindow?.ViewModel is not { } volumeMixerViewModel ||
            GetActiveMediaSession() is not { } activeSession)
            return null;

        int? processId = MediaPlayerData.GetAndCacheProcessId(activeSession.Id);
        return processId.HasValue
            ? volumeMixerViewModel.GetSessionVolume(processId.Value)
            : null;
    }

    public void AdjustTaskbarVolume(float delta)
    {
        if (volumeMixerWindow?.ViewModel is not { } volumeMixerViewModel) return;

        switch (SettingsManager.Current.TaskbarWidgetScrollVolumeMode)
        {
            // 0 = disabled, 1 = master volume, 2 = active media session
            case 1:
                bool success = volumeMixerViewModel.TryAdjustMasterVolume(delta);

                if (success && SettingsManager.Current.VolumeControlEnabled)
                    volumeMixerWindow?.ShowFlyout();
                break;

            case 2:
                if (GetActiveMediaSession() is not { } activeSession) return;

                int? processId = MediaPlayerData.GetAndCacheProcessId(activeSession.Id);
                if (processId.HasValue)
                {
                    volumeMixerViewModel.TryAdjustSessionVolume(processId.Value, delta);
                }
                break;
        }
    }

    public void RefreshFilteredMedia()
    {
        SyncAndRefreshAllMediaUi(forceTaskbar: true);
    }

    public async Task<bool> TrySkipPreviousAsync()
    {
        return await ExecuteTargetedMediaCommandAsync(async session => await session.ControlSession.TrySkipPreviousAsync())
            == MediaCommandResult.LiveSession;
    }

    public async Task<bool> TryTogglePlayPauseAsync()
    {
        return await ExecuteTargetedMediaCommandAsync(async session => await session.ControlSession.TryTogglePlayPauseAsync())
            == MediaCommandResult.LiveSession;
    }

    public async Task<bool> TrySkipNextAsync()
    {
        return await ExecuteTargetedMediaCommandAsync(async session => await session.ControlSession.TrySkipNextAsync())
            == MediaCommandResult.LiveSession;
    }

    private Task<MediaCommandResult> ExecuteTargetedMediaCommandAsync(Func<MediaSession, Task<bool>> command)
    {
        var sessions = GetSwitchableSessions();
        string? pinnedId = string.IsNullOrWhiteSpace(FlyoutStateMachine.Current.PinnedSessionId)
            ? null
            : FlyoutStateMachine.Current.PinnedSessionId;
        string? focusedId = GetActiveMediaSession()?.Id;
        string? playingId = sessions.FirstOrDefault(s =>
            s.ControlSession?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)?.Id;

        var targets = sessions
            .Where(s => !string.IsNullOrWhiteSpace(s.Id) && s.ControlSession != null)
            .Select(s => new MediaCommandTarget(s.Id, () => command(s)))
            .ToList();

        return _mediaCommandRouter.ExecuteTargetedAsync(targets, pinnedId, focusedId, playingId);
    }

    public async Task<bool> TryOpenMediaPlayerAsync()
    {
        try
        {
            if (GetActiveMediaSession() is { } activeSession)
            {
                var mediaProperties = TryGetMediaProperties(activeSession.ControlSession);
                return await Task.Run(() => MediaPlayerData.TryActivateMediaPlayer(activeSession.Id, mediaProperties?.Title));
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to open media player");
        }
        return false;
    }

    private static GlobalSystemMediaTransportControlsSessionMediaProperties? TryGetMediaProperties(GlobalSystemMediaTransportControlsSession controlSession)
    {
        try
        {
            return controlSession.TryGetMediaPropertiesAsync().GetAwaiter().GetResult();
        }
        catch (COMException ex)
        {
            Logger.Error(ex, "Failed to retrieve data from the player");
            return null;
        }
    }

    private void openSettings(object? sender, EventArgs e)
    {
        SettingsWindow.ShowInstance();
    }

    public static int getDuration() // get the duration of the animation based on the speed setting
    {
        int msDuration = SettingsManager.Current.FlyoutAnimationSpeed switch
        {
            0 => 0, // off
            1 => 150, // 0.5x
            2 => 300, // 1x
            3 => 450, // 1.5x
            4 => 600, // 2x
            _ => 900 // 3x
        };
        return msDuration;
    }

    public EasingFunctionBase getEasingStyle(bool easeOut)
    {
        EasingMode easingMode = easeOut ? EasingMode.EaseOut : EasingMode.EaseIn;
        EasingFunctionBase easingStyle = SettingsManager.Current.FlyoutAnimationEasingStyle switch
        {
            // 0 is linear, null
            1 => new SineEase { EasingMode = easingMode }, // sine
            2 => new QuadraticEase { EasingMode = easingMode }, // quadratic
            _ => new CubicEase { EasingMode = easingMode }, // cubic
        };
        return easingStyle;
    }

    private MonitorUtil.MonitorInfo getSelectedMonitor()
    {
        return MonitorUtil.GetSelectedMonitor(SettingsManager.Current.FlyoutSelectedMonitor);
    }

    /// <summary>
    /// Computes the final resting position (left, top) for a window based on the current
    /// position setting and the selected monitor's work area.
    /// </summary>
    private static double GetBottomCenterFlyoutBottomMargin(bool reserveNativeVolumeOsdSpace)
    {
        if (!reserveNativeVolumeOsdSpace)
            return 16;

        return SettingsManager.Current.VolumeControlEnabled && SettingsManager.Current.VolumeControlAboveMediaFlyout ? 16 : 80;
    }

    private (double left, double top) GetFinalPosition(Rect windowRect, Rect workArea, bool reserveNativeVolumeOsdSpace = false)
    {
        int position = SettingsManager.Current.Position;
        double left = position switch
        {
            0 or 3 => workArea.Left + 16,
            2 or 5 => workArea.Left + workArea.Width - windowRect.Width - 16,
            _ => workArea.Left + workArea.Width / 2 - windowRect.Width / 2
        };
        double top = position switch
        {
            0 or 2 => workArea.Top + workArea.Height - windowRect.Height - 16,
            1 => workArea.Top + workArea.Height - windowRect.Height - GetBottomCenterFlyoutBottomMargin(reserveNativeVolumeOsdSpace),
            _ => workArea.Top + 16
        };
        return (left, top);
    }

    public void OpenAnimation(Window window, bool alwaysBottom = false, MonitorInfo? selectedMonitor = null, Window? aboveReference = null, bool reserveNativeVolumeOsdSpace = false, int? position = null)
    {
        var monitor = selectedMonitor != null ? selectedMonitor.Value : getSelectedMonitor();
        var workArea = monitor.workArea;

        bool isReversingClose = WindowSlideAnimator.IsClosing(window);
        if (!isReversingClose)
        {
            // prevent flickering when opening from hidden state
            WindowHelper.SetVisibility(window, false);

            // Update the DPI by moving the window to the target workArea, ignoring WPF scaling
            WindowHelper.SetPosition(window, workArea.Left, workArea.Top);
        }
        var windowRect = WindowHelper.GetPlacement(window);

        double window_left;
        double restTopPx;
        int anchorPosition;

        bool hasVisibleRef = aboveReference != null && (aboveReference.IsVisible
            || (ReferenceEquals(aboveReference, this) && !_isHiding && Visibility == Visibility.Visible));

        if (hasVisibleRef && aboveReference != null)
        {
            anchorPosition = SettingsManager.Current.Position;
            double refWidth = aboveReference.Width * monitor.dpiX / 96.0;
            double refHeight = aboveReference.Height * monitor.dpiY / 96.0;
            var refRect = new Rect(0, 0, refWidth, refHeight);
            var (refLeft, refTop) = GetFinalPosition(refRect, workArea, reserveNativeVolumeOsdSpace);

            if (WindowSlideAnimator.GetTargetRectDips(aboveReference) is { } targetDips)
            {
                refLeft = targetDips.Left * monitor.dpiX / 96.0;
                refTop = targetDips.Top * monitor.dpiY / 96.0;
                refWidth = targetDips.Width * monitor.dpiX / 96.0;
                refHeight = targetDips.Height * monitor.dpiY / 96.0;
            }

            window_left = refLeft + refWidth / 2 - windowRect.Width / 2;
            bool isTop = anchorPosition is 3 or 4 or 5;
            restTopPx = isTop ? refTop + refHeight + 8 : refTop - windowRect.Height - 8;
        }
        else if (!alwaysBottom)
        {
            _position = position ?? SettingsManager.Current.Position;
            anchorPosition = _position;
            (window_left, restTopPx) = GetFinalPosition(windowRect, workArea, reserveNativeVolumeOsdSpace);
        }
        else
        {
            anchorPosition = 1;
            window_left = workArea.Left + workArea.Width / 2 - windowRect.Width / 2;
            restTopPx = workArea.Top + workArea.Height - windowRect.Height - 16;
        }

        int rawDuration = getDuration();
        int msDuration = rawDuration == 0 ? 0 : Math.Clamp(rawDuration, 160, 280);
        var mode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);

        WindowSlideAnimator.AnimateOpen(
            window,
            mode,
            monitor,
            window_left,
            restTopPx,
            windowRect.Width,
            windowRect.Height,
            anchorPosition,
            msDuration);
    }

    public int CloseAnimation(Window window, MonitorInfo? selectedMonitor = null, Action? onCompleted = null, int? anchorPositionOverride = null)
    {
        var monitor = selectedMonitor != null ? selectedMonitor.Value : getSelectedMonitor();
        int rawDuration = getDuration();
        int msDuration = rawDuration == 0 ? 0 : Math.Clamp(rawDuration, 160, 240);
        var mode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);
        int anchorPosition = anchorPositionOverride ?? SettingsManager.Current.Position;

        WindowSlideAnimator.AnimateClose(
            window,
            mode,
            monitor,
            anchorPosition,
            msDuration,
            onCompleted);

        return msDuration;
    }

    public void UpdateTaskbar()
    {
        var (state, activeSession) = SyncMediaState();
        RenderTaskbarFromState(state, activeSession, force: true);
    }

    private void UpdateTaskbarPlaybackProgress(MediaSession? mediaSession = null)
    {
        var session = mediaSession ?? GetActiveMediaSession();
        if (session?.ControlSession == null)
        {
            taskbarWindow?.UpdatePlaybackProgress(TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.Now, false);
            return;
        }

        var timeline = session.ControlSession.GetTimelineProperties();
        if (timeline == null)
        {
            taskbarWindow?.UpdatePlaybackProgress(TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.Now, false);
            return;
        }

        TimeSpan duration = timeline.MaxSeekTime > timeline.StartTime
            ? timeline.MaxSeekTime - timeline.StartTime
            : timeline.EndTime - timeline.StartTime;
        TimeSpan position = timeline.Position - timeline.StartTime;
        var playbackInfo = session.ControlSession.GetPlaybackInfo();

        taskbarWindow?.UpdatePlaybackProgress(
            position,
            duration,
            timeline.LastUpdatedTime,
            playbackInfo.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
    }

    public void openLogsFolder(object? sender, EventArgs e)
    {
        try
        {
            Process.Start("explorer.exe", FileSystemHelper.GetLogsPath());
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to open logs folder");
        }
    }

    private void pauseOtherMediaSessionsIfNeeded(MediaSession mediaSession)
    {
        if (
            SettingsManager.Current.PauseOtherSessionsEnabled
            && mediaSession.ControlSession?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
            )
        {
            PauseOtherSessions(mediaSession);
        }
    }

    private void CurrentSession_OnPlaybackStateChanged(MediaSession mediaSession, GlobalSystemMediaTransportControlsSessionPlaybackInfo? playbackInfo = null)
    {
#if DEBUG
        Logger.Debug("Playback state changed: " + mediaSession.Id + " " + mediaSession.ControlSession?.GetPlaybackInfo()?.PlaybackStatus);
#endif
        pauseOtherMediaSessionsIfNeeded(mediaSession);

        if (IsSessionAllowed(mediaSession)
            && !string.IsNullOrWhiteSpace(mediaSession.Id)
            && (playbackInfo?.PlaybackStatus ?? mediaSession.ControlSession?.GetPlaybackInfo()?.PlaybackStatus)
                == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            _mediaCommandRouter.ObservePlayingSession(mediaSession.Id);
        }

        SyncAndRefreshAllMediaUi();
    }

    private void MediaManager_OnAnyMediaPropertyChanged(MediaSession mediaSession, GlobalSystemMediaTransportControlsSessionMediaProperties mediaProperties)
    {
        // sometimes mediaSession.ControlSession can be null
        if (mediaSession.ControlSession == null)
            return;

#if DEBUG
        Logger.Debug("Media property changed: " + mediaProperties.Title + " " + mediaSession.ControlSession.GetPlaybackInfo()?.PlaybackStatus);
#endif
        pauseOtherMediaSessionsIfNeeded(mediaSession);

        if (IsSessionAllowed(mediaSession)
            && !string.IsNullOrWhiteSpace(mediaSession.Id)
            && mediaSession.ControlSession.GetPlaybackInfo()?.PlaybackStatus
                == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            _mediaCommandRouter.ObservePlayingSession(mediaSession.Id);
        }

        SyncAndRefreshAllMediaUi();
    }

    private void MediaManager_OnAnyTimelinePropertyChanged(MediaSession mediaSession, GlobalSystemMediaTransportControlsSessionTimelineProperties timelineProperties)
    {
        var activeSession = GetActiveMediaSession();
        if (activeSession == null || !string.Equals(activeSession.Id, mediaSession.Id, StringComparison.OrdinalIgnoreCase))
        {
            if (IsSessionAllowed(mediaSession)
                && mediaSession.ControlSession?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                && FlyoutStateMachine.Current.ActiveSession?.PlaybackState != MediaPlaybackState.Playing
                && string.IsNullOrEmpty(FlyoutStateMachine.Current.PinnedSessionId))
            {
                SyncAndRefreshAllMediaUi();
            }
            return;
        }

        UpdateTaskbarPlaybackProgress(activeSession);

        if (_seekBarEnabled && FlyoutStateMachine.Current.Phase == MediaFlyoutPhase.Visible)
        {
            Dispatcher.Invoke(() =>
            {
                if (Visibility != Visibility.Visible || _isHiding || _isDragging) return;

                _lastSelfUpdateTimestamp = DateTime.Now;
                UpdateSeekbarCurrentDuration(activeSession.ControlSession.GetTimelineProperties().Position);
                HandlePlayBackState(activeSession.ControlSession.GetPlaybackInfo().PlaybackStatus);
            });
        }
    }

    private void MediaManager_OnFocusedSessionChanged(MediaSession mediaSession)
    {
#if DEBUG
        Logger.Debug("Focused session changed: " + mediaSession?.Id);
#endif
        SyncAndRefreshAllMediaUi();
    }

    private void MediaManager_OnAnySessionOpened(MediaSession mediaSession)
    {
        SyncAndRefreshAllMediaUi();
    }

    private void MediaManager_OnAnySessionClosed(MediaSession mediaSession)
    {
#if DEBUG
        Logger.Debug("Session closed: " + mediaSession.Id);
#endif
        SyncAndRefreshAllMediaUi();
    }

    internal void ExtendMediaFlyoutStayAlive()
    {
        long durationMs = Math.Max(SettingsManager.Current.Duration, 250);
        Volatile.Write(ref _mediaFlyoutHideDeadlineTick, Environment.TickCount64 + durationMs);
    }

    // show the media flyout with debounce
    private bool TryShowMediaFlyoutDebounced()
    {
        // When already visible, simply extend its stay-alive deadline without re-running full show logic.
        if (FlyoutStateMachine.Current.Phase == MediaFlyoutPhase.Visible && !_isHiding)
        {
            ExtendMediaFlyoutStayAlive();
            return true;
        }

        long currentTime = Environment.TickCount64;
        // debounce to prevent hangs with rapid key presses
        if ((currentTime - _lastFlyoutTime) < 250)
        {
            return false;
        }
        _lastFlyoutTime = currentTime;
        ShowMediaFlyout();
        return true;
    }

    private void ShowVolumeFlyout()
    {
        if (!SettingsManager.Current.VolumeControlEnabled)
            return;

        volumeMixerWindow?.ViewModel.SyncMasterFromDevice();
        volumeMixerWindow?.ShowFlyout();
    }

    /// <summary>
    /// Shows the media flyout.
    /// </summary>
    /// <param name="withVolume">
    /// Also shows the volume flyout, and hides it again when this call hides the media flyout.
    /// Passed by the manual triggers (tray icon, taskbar widget) so the two stay in sync;
    /// the media and volume key handlers already show both on their own.
    /// </param>
    public async void ShowMediaFlyout(bool toggleMode = false, bool forceShow = false, bool withVolume = false)
    {
        var (state, activeSession) = SyncMediaState();
        RenderTaskbarFromState(state, activeSession);
        SyncPanoTrackContext(activeSession);

        if (activeSession == null ||
            (!forceShow && !SettingsManager.Current.MediaFlyoutEnabled) ||
            FullscreenDetector.IsFullscreenApplicationRunning())
            return;

        bool showVolumeTogether = withVolume && SettingsManager.Current.VolumeControlEnabled;
        state = FlyoutStateMachine.OnShowRequested(toggleMode);

        // If in toggle mode and flyout is visible, close it
        if (state.ShouldStartCloseAnimation)
        {
            if (showVolumeTogether)
                volumeMixerWindow?.HideFlyout(); // start both close animations back to back

            _isHiding = true;
            cts.Cancel();
            CloseAnimation(this, onCompleted: () =>
            {
                if (_isHiding)
                {
                    Hide();
                    FlyoutStateMachine.OnHideAnimationCompleted();
                    if (_seekBarEnabled)
                        HandlePlayBackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused);
                }
            });
            return;
        }

        ApplyFlyoutStateToUi(state, activeSession);

        bool startingOpen = state.ShouldStartOpenAnimation || _isHiding;
        if (startingOpen)
        {
            _isHiding = false;
            var openMode = WindowSlideAnimator.NormalizeMode(SettingsManager.Current.FlyoutAnimationMode);
            if (IsLoaded)
                WindowSlideAnimator.PrepareHiddenForOpen(this, openMode);

            Visibility = Visibility.Visible;
            ToggleBlur();
            OpenAnimation(this, reserveNativeVolumeOsdSpace: true);
        }
        else
        {
            Visibility = Visibility.Visible;
            WindowHelper.SetTopmost(this);
        }
        cts.Cancel();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        SyncDeviceSwitchFlyoutPosition();

        if (showVolumeTogether)
            ShowVolumeFlyout(); // the media flyout is already on screen: both appear together

        ExtendMediaFlyoutStayAlive();
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(100, token); // check if mouse is over every 100ms

                bool mouseOverMedia = WindowHelper.IsMouseOverWindow(this);
                bool mouseOverVolume = SettingsManager.Current.VolumeControlAboveMediaFlyout
                    && SettingsManager.Current.VolumeControlEnabled
                    && volumeMixerWindow != null
                    && volumeMixerWindow.IsVisible
                    && WindowHelper.IsMouseOverWindow(volumeMixerWindow); // sync with VolumeMixerWindow

                if (mouseOverMedia || mouseOverVolume || SettingsManager.Current.MediaFlyoutAlwaysDisplay)
                {
                    ExtendMediaFlyoutStayAlive();
                    continue;
                }

                long deadline = Volatile.Read(ref _mediaFlyoutHideDeadlineTick);
                if (Environment.TickCount64 >= deadline)
                {
                    if (SettingsManager.Current.VolumeControlAboveMediaFlyout && volumeMixerWindow?.IsVisible == true)
                        volumeMixerWindow.HideFlyout();

                    FlyoutStateMachine.OnHideRequested();
                    _isHiding = true;
                    CloseAnimation(this, onCompleted: () =>
                    {
                        if (_isHiding)
                        {
                            Hide();
                            FlyoutStateMachine.OnHideAnimationCompleted();
                            if (_seekBarEnabled)
                                HandlePlayBackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused);
                        }
                    });
                    break;
                }
            }
        }
        catch (TaskCanceledException)
        {
            // task was canceled, do nothing
        }
    }

    private void UpdateMediaFlyoutCloseButtonVisibility()
    {
        MediaFlyoutCloseButton.Visibility = SettingsManager.Current.MediaFlyoutAlwaysDisplay && !SettingsManager.Current.CompactLayout ? Visibility.Visible : Visibility.Collapsed;
        ControlClose.Visibility = SettingsManager.Current.MediaFlyoutAlwaysDisplay && SettingsManager.Current.CompactLayout ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateUI(MediaSession mediaSession)
    {
        if (_layout != SettingsManager.Current.CompactLayout ||
            _shuffleEnabled != SettingsManager.Current.ShuffleEnabled ||
            _repeatEnabled != SettingsManager.Current.RepeatEnabled ||
            _playerInfoEnabled != SettingsManager.Current.PlayerInfoEnabled ||
            _centerTitleArtist != SettingsManager.Current.CenterTitleArtist ||
            _seekBarEnabled != SettingsManager.Current.SeekbarEnabled ||
            _alwaysDisplay != SettingsManager.Current.MediaFlyoutAlwaysDisplay)
            UpdateUILayout();

        // sometimes mediaSession.ControlSession can be null
        if (mediaSession.ControlSession == null)
            return;

        var controlSession = mediaSession.ControlSession;

        Dispatcher.Invoke(() =>
        {
            UpdateMediaFlyoutCloseButtonVisibility();
            ToggleBlur();

            if (mediaSession == null)
            {
                SongTitle.Text = "No media playing";
                SongArtist.Text = string.Empty;
                _songCover.Source = null;
                SymbolPlayPause.Symbol = Wpf.Ui.Controls.SymbolRegular.Stop16;
                ControlPlayPause.IsEnabled = false;
                ControlPlayPause.Opacity = 0.35;
                ControlBack.IsEnabled = ControlForward.IsEnabled = false;
                ControlBack.Opacity = ControlForward.Opacity = 0.35;
                SongInfoStackPanel.ToolTip = string.Empty;
                return;
            }

            var mediaProperties = controlSession.GetPlaybackInfo();
            if (mediaProperties != null)
            {
                if (mediaProperties.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    SymbolPlayPause.Symbol = Wpf.Ui.Controls.SymbolRegular.Pause16;
                }
                else
                {
                    SymbolPlayPause.Symbol = Wpf.Ui.Controls.SymbolRegular.Play16;
                }

                ControlPlayPause.IsEnabled = mediaProperties.Controls.IsPlayEnabled || mediaProperties.Controls.IsPauseEnabled;

                ControlPlayPause.Opacity = ControlPlayPause.IsEnabled ? 1 : 0.35;

                ControlBack.IsEnabled = ControlForward.IsEnabled = mediaProperties.Controls.IsNextEnabled;
                ControlBack.Opacity = ControlForward.Opacity = mediaProperties.Controls.IsNextEnabled ? 1 : 0.35;

                if (SettingsManager.Current.RepeatEnabled && !SettingsManager.Current.CompactLayout)
                {
                    ControlRepeat.Visibility = Visibility.Visible;
                    ControlRepeat.IsEnabled = mediaProperties.Controls.IsRepeatEnabled;
                    ControlRepeat.Opacity = mediaProperties.Controls.IsRepeatEnabled ? 1 : 0.35;
                    if (mediaProperties.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.List)
                    {
                        SymbolRepeat.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowRepeatAll24;
                        SymbolRepeat.Opacity = 1;
                    }
                    else if (mediaProperties.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track)
                    {
                        SymbolRepeat.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowRepeat124;
                        SymbolRepeat.Opacity = 1;
                    }
                    else if (mediaProperties.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.None)
                    {
                        SymbolRepeat.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowRepeatAllOff24;
                        SymbolRepeat.Opacity = 0.5;
                    }
                }
                else ControlRepeat.Visibility = Visibility.Collapsed;


                if (SettingsManager.Current.ShuffleEnabled && !SettingsManager.Current.CompactLayout)
                {
                    ControlShuffle.Visibility = Visibility.Visible;
                    ControlShuffle.IsEnabled = mediaProperties.Controls.IsShuffleEnabled;
                    ControlShuffle.Opacity = mediaProperties.Controls.IsShuffleEnabled ? 1 : 0.35;
                    if (mediaProperties.IsShuffleActive == true)
                    {
                        SymbolShuffle.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowShuffle24;
                        SymbolShuffle.Opacity = 1;
                    }
                    else
                    {
                        SymbolShuffle.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowShuffleOff24;
                        SymbolShuffle.Opacity = 0.5;
                    }
                }
                else ControlShuffle.Visibility = Visibility.Collapsed;


                // App indicator is shown exclusively in the bottom session bar
                MediaIdButton.Visibility = Visibility.Collapsed;

                // background blurred image visibility setting
                BackgroundImageStyle1.Visibility = SettingsManager.Current.MediaFlyoutBackgroundBlur == 1 ? Visibility.Visible : Visibility.Collapsed;
                BackgroundImageStyle2.Visibility = SettingsManager.Current.MediaFlyoutBackgroundBlur == 2 ? Visibility.Visible : Visibility.Collapsed;
                BackgroundImageStyle3.Visibility = SettingsManager.Current.MediaFlyoutBackgroundBlur == 3 ? Visibility.Visible : Visibility.Collapsed;

                // color play/pause button
                if (BitmapHelper.SavedDominantColors.Count > 0)
                {
                    SolidColorBrush brush = BitmapHelper.SavedDominantColors.First();
                    ControlPlayPause.Background = brush;
                }

                // acrylic effect setting
                if (SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled != _acrylicEnabled)
                {
                    _acrylicEnabled = SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled;
                    ToggleBlur(); // called enabled but it actually toggles based on the setting
                }
            }

            var songInfo = TryGetMediaProperties(controlSession);
            if (songInfo == null)
                return;

            if (songInfo != null)
            {
                string titleText = songInfo.Title ?? string.Empty;
                string artistText = songInfo.Artist ?? string.Empty;
                string trackKey = $"{mediaSession.Id}\0{titleText}\0{artistText}";
                bool flyoutAlreadyVisible = Visibility == Visibility.Visible && !_isHiding;
                bool trackChanged = !string.IsNullOrEmpty(_lastFlyoutTrackKey)
                    && !string.Equals(_lastFlyoutTrackKey, trackKey, StringComparison.Ordinal);
                _lastFlyoutTrackKey = trackKey;

                int rawDuration = getDuration();
                bool animateTransition = flyoutAlreadyVisible && rawDuration > 0;
                int transitionMs = animateTransition ? Math.Clamp((int)Math.Round(rawDuration * 0.8), 160, 320) : 0;

                SongTitle.Text = titleText;
                SongArtist.Text = artistText;
                var playbackStatus = mediaProperties?.PlaybackStatus
                    ?? GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
                var (liveImage, liveHash) = BitmapHelper.GetThumbnailWithHash(songInfo.Thumbnail);
                var resolvedCover = _trackCoverCache.Resolve(
                    mediaSession.Id,
                    titleText,
                    artistText,
                    (MediaPlaybackState)playbackStatus,
                    liveImage,
                    liveHash);
                UpdateCoverGraceTimer(resolvedCover.IsGraceFallback);
                var image = resolvedCover.Cover;
                if (resolvedCover.ThumbnailHash != 0)
                    BitmapHelper.SetCurrentThumbnailHash(resolvedCover.ThumbnailHash);
                _songCover.SetSource(image, animate: animateTransition, durationMs: transitionMs);

                if (animateTransition && trackChanged)
                    AnimateFlyoutTrackText(transitionMs);

                // set tooltip
                SongInfoStackPanel.ToolTip = string.Empty;
                SongInfoStackPanel.ToolTip += !String.IsNullOrEmpty(songInfo.Title) ? songInfo.Title : string.Empty;
                SongInfoStackPanel.ToolTip += !String.IsNullOrEmpty(songInfo.Artist) ? "\n\n" + songInfo.Artist : string.Empty;

                // background blurred image (pre-blurred & cached per cover instead of live software BlurEffect)
                if (SettingsManager.Current.MediaFlyoutBackgroundBlur != 0)
                {
                    switch (SettingsManager.Current.MediaFlyoutBackgroundBlur)
                    {
                        case 1:
                            BackgroundImageStyle1.Source = BitmapHelper.GetBlurredBackground(image, targetSize: 64, blurRadius: 6);
                            break;
                        case 2:
                            BackgroundImageStyle2.Source = BitmapHelper.GetBlurredBackground(image, targetSize: 48, blurRadius: 12);
                            break;
                        case 3:
                            BackgroundImageStyle3.Source = BitmapHelper.GetBlurredBackground(image, targetSize: 64, blurRadius: 6);
                            break;
                    }
                }

                SongImagePlaceholder.Visibility = SongImage.ImageSource == null ? Visibility.Visible : Visibility.Collapsed;

                if (_seekBarEnabled)
                {
                    var timeline = controlSession.GetTimelineProperties();
                    bool mediaSessionSupportsSeekbar = timeline.MaxSeekTime.TotalSeconds >= 1.0 && timeline.EndTime > TimeSpan.Zero;
                    _mediaSessionSupportsSeekbar = mediaSessionSupportsSeekbar;

                    if (mediaSessionSupportsSeekbar)
                    {
                        Seekbar.Maximum = timeline.MaxSeekTime.TotalSeconds;
                        SeekbarMaxDuration.Text = timeline.MaxSeekTime.ToString(timeline.MaxSeekTime.Hours > 0 ? @"hh\:mm\:ss" : @"mm\:ss");
                    }
                }
            }
        });
    }

    private void AnimateFlyoutTrackText(int msDuration)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        AnimateFlyoutTextLine(SongTitle, msDuration, delayMs: 0, slideY: 6, targetOpacity: 1.0, ease);
        AnimateFlyoutTextLine(SongArtist, msDuration, delayMs: 28, slideY: 6, targetOpacity: 0.5, ease);
    }

    private static void AnimateFlyoutTextLine(
        UIElement target,
        int msDuration,
        int delayMs,
        double slideY,
        double targetOpacity,
        IEasingFunction ease)
    {
        if (target.RenderTransform is not TranslateTransform translate || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            target.RenderTransform = translate;
        }

        var beginTime = TimeSpan.FromMilliseconds(delayMs);
        var duration = new Duration(TimeSpan.FromMilliseconds(msDuration));

        var opacityAnim = new DoubleAnimation
        {
            From = 0.0,
            To = targetOpacity,
            BeginTime = beginTime,
            Duration = duration,
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };

        var translateAnim = new DoubleAnimation
        {
            From = slideY,
            To = 0.0,
            BeginTime = beginTime,
            Duration = duration,
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };

        target.BeginAnimation(OpacityProperty, opacityAnim);
        translate.BeginAnimation(TranslateTransform.YProperty, translateAnim);
    }

    private void UpdateUILayout() // update the layout based on the settings
    {
        var state = FlyoutStateMachine.UpdateLayoutConfig(BuildCurrentLayoutConfig());
        Dispatcher.Invoke(() => ApplyLayoutMetrics(state.Layout));

        _layout = SettingsManager.Current.CompactLayout;
        _repeatEnabled = SettingsManager.Current.RepeatEnabled;
        _shuffleEnabled = SettingsManager.Current.ShuffleEnabled;
        _playerInfoEnabled = SettingsManager.Current.PlayerInfoEnabled;
        _centerTitleArtist = SettingsManager.Current.CenterTitleArtist;
        _seekBarEnabled = SettingsManager.Current.SeekbarEnabled;
        _alwaysDisplay = SettingsManager.Current.MediaFlyoutAlwaysDisplay;
    }

    private void MediaIdButton_Click(object sender, RoutedEventArgs e)
    {
        if (!SettingsManager.Current.PlayerInfoEnabled || SettingsManager.Current.CompactLayout) return;
        e.Handled = true;
        _ = TryOpenMediaPlayerAsync();
    }

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        _ = TrySkipPreviousAsync();
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        _ = TryTogglePlayPauseAsync();
    }

    private async void Forward_Click(object sender, RoutedEventArgs e)
    {
        _ = TrySkipNextAsync();
    }

    private async void Repeat_Click(object sender, RoutedEventArgs e)
    {
        var activeSession = GetActiveMediaSession();
        if (activeSession == null) return;

        if (activeSession.ControlSession.GetPlaybackInfo().AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.None)
        {
            SymbolRepeat.Dispatcher.Invoke(() => SymbolRepeat.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowRepeatAll24);
            await activeSession.ControlSession.TryChangeAutoRepeatModeAsync(global::Windows.Media.MediaPlaybackAutoRepeatMode.List);
        }
        else if (activeSession.ControlSession.GetPlaybackInfo().AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.List)
        {
            SymbolRepeat.Dispatcher.Invoke(() => SymbolRepeat.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowRepeat124);
            await activeSession.ControlSession.TryChangeAutoRepeatModeAsync(global::Windows.Media.MediaPlaybackAutoRepeatMode.Track);
        }
        else if (activeSession.ControlSession.GetPlaybackInfo().AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track)
        {
            SymbolRepeat.Dispatcher.Invoke(() => SymbolRepeat.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowRepeatAllOff24);
            await activeSession.ControlSession.TryChangeAutoRepeatModeAsync(global::Windows.Media.MediaPlaybackAutoRepeatMode.None);
        }
    }

    private async void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        var activeSession = GetActiveMediaSession();
        if (activeSession == null) return;

        if (activeSession.ControlSession.GetPlaybackInfo().IsShuffleActive == true)
        {
            SymbolShuffle.Dispatcher.Invoke(() => SymbolShuffle.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowShuffleOff24);
            await activeSession.ControlSession.TryChangeShuffleActiveAsync(false);
        }
        else
        {
            SymbolShuffle.Dispatcher.Invoke(() => SymbolShuffle.Symbol = Wpf.Ui.Controls.SymbolRegular.ArrowShuffle24);
            await activeSession.ControlSession.TryChangeShuffleActiveAsync(true);
        }
    }

    private void Seekbar_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging) return;
        _isDragging = true;

        Slider slider = (Slider)sender;
        System.Windows.Point clickPosition = e.GetPosition(slider);
        double thumbWidth = slider.Template.FindName("Thumb", slider) is Thumb thumb ? thumb.ActualWidth : 0;
        double ratio = (clickPosition.X - thumbWidth / 2) / (slider.ActualWidth - thumbWidth);
        ratio = Math.Max(0, Math.Min(1, ratio));
        double targetSeconds = ratio * slider.Maximum;
        // Bug: if the position is 0, then it will cause the position to not change when changing playback position
        if (targetSeconds == 0) targetSeconds = 1;
        Dispatcher.Invoke(() =>
        {
            Seekbar.Value = TimeSpan.FromSeconds(targetSeconds).TotalSeconds;
        });
    }

    private async void Seekbar_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (GetActiveMediaSession() is { } session)
        {
            var seekPosition = TimeSpan.FromSeconds(Seekbar.Value);
            if (seekPosition == TimeSpan.Zero) seekPosition = TimeSpan.FromSeconds(1);
            await session.ControlSession.TryChangePlaybackPositionAsync(seekPosition.Ticks);
        }
        _isDragging = false;
    }

    private void Seekbar_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isDragging) return;
        var timespan = TimeSpan.FromSeconds(e.NewValue);
        Dispatcher.Invoke(() =>
        {
            SeekbarCurrentDuration.Text = timespan.ToString(timespan.Hours > 0 ? @"hh\:mm\:ss" : @"mm\:ss");
        });
    }

    private void SeekbarUpdateUi(object? sender)
    {
        if (DateTime.Now.Subtract(_lastSelfUpdateTimestamp).TotalSeconds < 1) return;

        if (!_seekBarEnabled || Visibility != Visibility.Visible || _isDragging) return;
        if (GetActiveMediaSession() is not { } session) return;

        var timeline = session.ControlSession.GetTimelineProperties();
        var pos = timeline.Position + (DateTime.Now - timeline.LastUpdatedTime.DateTime);
        if (pos > timeline.EndTime)
        {
            HandlePlayBackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed);
            return;
        }

        UpdateSeekbarCurrentDuration(pos);
    }

    private void UpdateSeekbarCurrentDuration(TimeSpan pos)
    {
        Dispatcher.Invoke(() =>
        {
            Seekbar.Value = pos.TotalSeconds;
            SeekbarCurrentDuration.Text = pos.ToString(pos.Hours > 0 ? @"hh\:mm\:ss" : @"mm\:ss");
        });
    }

    private void HandlePlayBackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus? status)
    {
        if (status == null) return;
        if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            if (_isActive) return;
            _isActive = true;
            _positionTimer.Change(0, _seekbarUpdateInterval);
        }
        else
        {
            if (!_isActive) return;
            _isActive = false;
            _positionTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void CleanupResources()
    {
        // try saving settings before exiting if window is still open
        // disabled because it caused too many issues (race conditions, shutdown exceptions), could look into another time
        //try
        //{
        //    SettingsManager.SaveSettings();
        //    Logger.Info("Settings saved successfully on cleanup");
        //}
        //catch (Exception ex)
        //{
        //    Logger.Error(ex, "Error while saving settings on cleanup");
        //}

        // should be handled automatically on app exit but just in case
        try
        {
            _isCleaningUp = true;
            CleanupTrayAudio();
            _displayRefreshTimer.Stop();
            _displayRefreshTimer.Tick -= DisplayRefreshTimer_Tick;

            // unsubscribe from events
            mediaManager.OnAnyMediaPropertyChanged -= MediaManager_OnAnyMediaPropertyChanged;
            mediaManager.OnAnyPlaybackStateChanged -= CurrentSession_OnPlaybackStateChanged;
            mediaManager.OnAnyTimelinePropertyChanged -= MediaManager_OnAnyTimelinePropertyChanged;
            mediaManager.OnAnySessionOpened -= MediaManager_OnAnySessionOpened;
            mediaManager.OnAnySessionClosed -= MediaManager_OnAnySessionClosed;
            mediaManager.OnFocusedSessionChanged -= MediaManager_OnFocusedSessionChanged;

            DisposeHeadsetControls();
            DisposeAudioSwitcher();
            DisposePanoIntegration();

            // dispose managed resources
            DisposeCoverGraceTimer();
            _positionTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            _positionTimer?.Dispose();
            cts?.Cancel();
            cts?.Dispose();

            DeregisterShellHookWindow(new WindowInteropHelper(this).Handle);

            if (taskbarWindow?.IsLoaded == true)
                taskbarWindow.Close();

            if (volumeMixerWindow?.IsLoaded == true)
                volumeMixerWindow.Close();

            WindowSlideAnimator.ShutdownComposition();

            // restore native volume OSD
            VolumeMixerWindow.ShowVolumeOsd();

            // dispose mutex
            singleton?.Dispose();

            // flush and close NLog
            NLog.LogManager.Shutdown();
        }
        catch (ObjectDisposedException)
        {
            // harmless shutdown exceptions
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        try
        {
            CleanupResources();
        }
        finally
        {
            base.OnClosed(e);
        }
    }

    private void MicaWindow_MouseEnter(object sender, MouseEventArgs e) // keep the flyout open when mouse is over
    {
        ShowMediaFlyout();
    }

    private void NotifyIconShowFlyout_Click(object sender, RoutedEventArgs e)
    {
        var activeSession = GetActiveMediaSession();
        if (activeSession == null)
            ShowVolumeFlyout();
        else
            ShowMediaFlyout(withVolume: true);
    }

    private void NotifyIconQuit_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CleanupResources();
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    private async Task<bool> WaitForExplorerReadyAsync(int timeoutMs = 60000)
    {
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero &&
                GetWindowRect(taskbar, out NativeMethods.RECT rect) &&
                rect.Right > rect.Left &&
                rect.Bottom > rect.Top)
            {
                return true; // taskbar exists and has geometry
            }

            await Task.Delay(200);
        }

        return false;
    }

    private void ScheduleDisplayEnvironmentRefresh(string reason)
    {
        if (_isCleaningUp)
            return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ScheduleDisplayEnvironmentRefresh(reason));
            return;
        }

        // Get the widget out of Explorer's taskbar right away: while Explorer rebuilds its taskbars,
        // a child window (and UI Automation queries against it) can deadlock the taskbar.
        if (!DisplayChanging)
        {
            DisplayChanging = true;
            taskbarWindow?.DetachFromTaskbar();
        }

        _pendingDisplayRefreshReason = reason;
        _displayRefreshTimer.Stop();
        _displayRefreshTimer.Start();
        Logger.Debug($"Scheduled display environment refresh: {reason}");
    }

    private void DisplayRefreshTimer_Tick(object? sender, EventArgs e)
    {
        _displayRefreshTimer.Stop();

        if (_displayRefreshInProgress || _isCleaningUp)
            return;

        _displayRefreshInProgress = true;
        try
        {
            RefreshDisplayEnvironment(_pendingDisplayRefreshReason);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to refresh windows after a display environment change");
        }
        finally
        {
            _displayRefreshInProgress = false;
        }
    }

    private void RefreshDisplayEnvironment(string reason)
    {
        var monitors = MonitorUtil.GetMonitors();
        if (monitors.Count == 0)
        {
            Logger.Warn($"Display environment refresh skipped because no monitors were found ({reason})");
            _ = RecreateTaskbarWindowAfterDelayAsync();
            return;
        }

        Logger.Info($"Refreshing window DPI and placement after display change ({reason}); monitors={monitors.Count}");

        // Stop placement animations that were calculated for the previous work area.
        cts.Cancel();
        _isHiding = true;
        WindowSlideAnimator.Cancel(this, clearClip: true, hideHost: true);
        Hide();
        FlyoutStateMachine.OnHideRequested();
        FlyoutStateMachine.OnHideAnimationCompleted();

        // Move the reusable main flyout to its current target monitor while hidden. This
        // makes WPF process the per-monitor DPI transition before the next animation.
        var targetMonitor = getSelectedMonitor();
        WindowHelper.SetPosition(this, targetMonitor.workArea.Left, targetMonitor.workArea.Top);
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
        UpdateLayout();
        SyncMainFlyoutSizeToCurrentDpi(new WindowInteropHelper(this).Handle);

        // These windows retain an HWND for their lifetime. Recreate them so they cannot
        // keep DPI, work-area, taskbar-parent, or UI Automation state from the old topology.
        if (volumeMixerWindow != null)
        {
            DetachTrayAudioFromVolumeMixer();
            volumeMixerWindow.Close();
            volumeMixerWindow = new VolumeMixerWindow();
            AttachTrayAudioToVolumeMixer();
            RefreshTrayAudioIndicator(forceIconRedraw: true);
        }

        // Give Explorer time to finish rebuilding its taskbars before re-attaching the widget.
        RefreshTrayWheelCaches(iconRecreated: false);
        _ = RecreateTaskbarWindowAfterDelayAsync();
    }

    private int _explorerRecoveryVersion;

    private async Task RecreateTaskbarWindowAfterDelayAsync(int delayMs = 2500)
    {
        int version = ++_taskbarRecreateVersion;
        try
        {
            if (delayMs > 0)
                await Task.Delay(delayMs);

            var waitSw = Stopwatch.StartNew();
            while (ExplorerRestarting && waitSw.ElapsedMilliseconds < 65000)
                await Task.Delay(250);

            // a newer display change or Explorer recovery owns the recreation
            if (_isCleaningUp || version != _taskbarRecreateVersion)
                return;

            DisplayChanging = false;
            RecreateTaskbarWindow();
        }
        catch (Exception ex)
        {
            DisplayChanging = false;
            Logger.Error(ex, "Failed to recreate Taskbar Widget after display change");
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == FluentFlyout.Classes.AudioSwitcher.GlobalHotkeyManager.WmHotKey)
        {
            if (HandleAudioSwitchHotKey(wParam.ToInt32()))
            {
                handled = true;
                return IntPtr.Zero;
            }
        }

        // detect key presses from both keyboard hook and shell hook to show flyouts
        if (msg == WM_SHELLHOOK && wParam == HSHELL_APPCOMMAND)
        {
            int highWord = (int)(lParam >> 16);
            int cmd = highWord & 0x0FFF;
            int device = highWord & 0xF000;

            bool isMediaCommand = cmd switch
            {
                APPCOMMAND_MEDIA_PLAY_PAUSE => true,
                APPCOMMAND_MEDIA_NEXTTRACK => true,
                APPCOMMAND_MEDIA_PREVIOUSTRACK => true,
                APPCOMMAND_MEDIA_STOP => true,
                _ => false
            };

            bool isVolumeCommand = cmd switch
            {
                APPCOMMAND_VOLUME_MUTE => true,
                APPCOMMAND_VOLUME_DOWN => true,
                APPCOMMAND_VOLUME_UP => true,
                _ => false
            };

            if (!isMediaCommand && !isVolumeCommand)
                return 0;

            bool isKeyCommand = device == FAPPCOMMAND_KEY;
            bool isHeadsetCommand = device == FAPPCOMMAND_OEM;
            bool isMouseCommand = device == FAPPCOMMAND_MOUSE;

            if (!isKeyCommand && !isHeadsetCommand && !isMouseCommand)
                return 0;

            bool result = false;

            if (isMediaCommand || isVolumeCommand)
            {
                if (isVolumeCommand)
                    _externalVolumeMonitor?.NotifyAppCommandVolumeActivity();

                if (isMediaCommand || (!SettingsManager.Current.MediaFlyoutVolumeKeysExcluded && isVolumeCommand))
                    result = TryShowMediaFlyoutDebounced();

                ShowVolumeFlyout();
            }

            if (!result && !isVolumeCommand)
            {
                return 0;
            }

            handled = true;
        }
        else if (msg == WM_TASKBARCREATED)
        {
            Logger.Warn("Explorer restart detected (TaskbarCreated)");

            ExplorerRestarting = true;
            int recoveryVersion = ++_explorerRecoveryVersion;

            // Defer recovery, do NOT touch tray/taskbar immediately
            Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    // Wait for Explorer to actually stabilize
                    if (await WaitForExplorerReadyAsync())
                    {
                        if (_isCleaningUp || recoveryVersion != _explorerRecoveryVersion)
                            return;

                        ExplorerRestarting = false;
                        Logger.Info("Explorer stabilized, resuming taskbar integration");

                        // Now it is safe to recreate tray icon and taskbar widget
                        RecreateTrayIconSafely();
                        _ = RecreateTaskbarWindowAfterDelayAsync(delayMs: 500);
                    }
                    else if (recoveryVersion == _explorerRecoveryVersion)
                    {
                        ExplorerRestarting = false;
                        Logger.Warn("Explorer did not stabilize within timeout; resuming integration on next event");
                    }
                }
                catch (Exception ex)
                {
                    if (recoveryVersion == _explorerRecoveryVersion)
                        ExplorerRestarting = false;
                    Logger.Error(ex, "Explorer recovery failed");
                }
            }, DispatcherPriority.Background);

            handled = true;
            return 0;
        }
        else if (msg == WM_DISPLAYCHANGE)
        {
            ScheduleDisplayEnvironmentRefresh("WM_DISPLAYCHANGE");
            return 0;
        }
        else if (msg == WM_DPICHANGED)
        {
            // Leave the message unhandled so WPF can update its internal DPI state,
            // then size the native HWND from the logical WPF dimensions exactly once.
            Dispatcher.BeginInvoke(() =>
            {
                InvalidateMeasure();
                InvalidateArrange();
                InvalidateVisual();
                UpdateLayout();
                SyncMainFlyoutSizeToCurrentDpi(hwnd);
            }, DispatcherPriority.Loaded);
            return 0;
        }
        else if (msg == WM_SETTINGCHANGE) // system settings changed
        {
            if (wParam.ToInt64() == SPI_SETWORKAREA)
            {
                ScheduleDisplayEnvironmentRefresh("WM_SETTINGCHANGE/SPI_SETWORKAREA");
                return 0;
            }

            string? changedSetting = lParam == IntPtr.Zero ? null : Marshal.PtrToStringUni(lParam);
            if (changedSetting == "SystemDockMode")
            {
                ScheduleDisplayEnvironmentRefresh($"WM_SETTINGCHANGE/{changedSetting}");
                return 0;
            }

            // check if the changed setting is related to theme or accent color
            if (changedSetting != "ImmersiveColorSet" && changedSetting != "WindowsThemeElement")
                return 0;

            Logger.Info($"System setting changed: {changedSetting}, from {msg}");

            try
            {
                // update theme for taskbar widget since it's independent from the main app theme
                ThemeManager.UpdateTaskbarWidget();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to apply theme changes to the taskbar widget");
            }
            return 0;
        }

        return 0;
    }

    private void SyncMainFlyoutSizeToCurrentDpi(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0)
            return;

        double dpiScale = dpi / 96.0;
        int pixelWidth = (int)Math.Ceiling(Width * dpiScale);
        int pixelHeight = (int)Math.Ceiling(Height * dpiScale);

        if (!SetWindowPos(
            hwnd,
            0,
            0,
            0,
            pixelWidth,
            pixelHeight,
            SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE))
        {
            Logger.Warn($"Failed to resize MainWindow for DPI; HWND=0x{hwnd.ToInt64():X}, DPI={dpi}, Size={pixelWidth}x{pixelHeight}, Win32Error={Marshal.GetLastWin32Error()}");
        }
    }

    private void RecreateTrayIconSafely()
    {
        try
        {
            nIcon.Visibility = Visibility.Collapsed;

            if (!SettingsManager.Current.NIconHide)
            {
                nIcon.Visibility = Visibility.Visible;
                nIcon.Register();
                RefreshTrayAudioIndicator(forceIconRedraw: true);
                RefreshTrayWheelCaches(iconRecreated: true);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to recreate tray icon safely");
        }
    }

    private async void MicaWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isPreviewMode)
            return;

        Hide();
        UpdateUILayout();
        ThemeManager.ApplySavedTheme();

        // add tray icon hook when taskbar resets
        try
        {
            HwndSource? source = PresentationSource.FromVisual(this) as HwndSource;
            if (source != null)
            {
                source.AddHook(WndProc);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to initialize tray icon");
        }

        BitmapHelper.GetDominantColors(1);
        volumeMixerWindow = new VolumeMixerWindow();
        taskbarWindow = new TaskbarWindow();
        InitializeAudioSwitcher();
        InitializeTrayAudio();
        InitializePanoIntegration();
        UpdateTaskbar();
    }

    public void RecreateTaskbarWindow()
    {
        try
        {
            Logger.Info("Recreating Taskbar Widget window");

            if (taskbarWindow != null)
            {
                try
                {
                    taskbarWindow.DetachFromTaskbar();
                    taskbarWindow.Close();
                }
                catch { }

                taskbarWindow = null;
            }

            taskbarWindow = new();
            ResetTaskbarRenderCache();
            UpdateTaskbar();

            Logger.Info("Taskbar Widget window recreated successfully");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to recreate Taskbar Widget window");
        }
    }

    private void nIcon_LeftClick(Wpf.Ui.Tray.Controls.NotifyIcon sender, RoutedEventArgs e) // change the behavior of the tray icon
    {
        if (SettingsManager.Current.NIconLeftClick == 0)
        {
            openSettings(sender, e);
            //Wpf.Ui.Appearance.ApplicationThemeManager.Apply(ApplicationTheme.Light, WindowBackdropType.Mica); // to change the theme
            //ThemeService themeService = new ThemeService();
            //themeService.ChangeTheme(MicaWPF.Core.Enums.WindowsTheme.Light);
        }
        else if (SettingsManager.Current.NIconLeftClick == 1) ShowMediaFlyout(withVolume: true);
        else if (SettingsManager.Current.NIconLeftClick == 2) volumeMixerWindow?.ShowFlyout(startExpanded: true);
    }

    private Task PauseOtherSessions(MediaSession currentMediaSession)
    {
        return Task.WhenAll(
            mediaManager.CurrentMediaSessions.Values.Select(session =>
            {
                if (
                    session.Id != currentMediaSession.Id &&
                    session.ControlSession.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                )
                {
                    return session.ControlSession.TryPauseAsync().AsTask();
                }
                return Task.CompletedTask;
            })
        );
    }
    internal void ToggleBlur()
    {
        WindowBlurHelper.ApplyUnifiedFlyoutStyle(this, SettingsManager.Current.MediaFlyoutAcrylicWindowEnabled);
    }

    internal Rect? GetVisibleMediaFlyoutRect()
    {
        if (!IsVisible || _isHiding || WindowSlideAnimator.IsClosing(this))
            return null;

        if (WindowSlideAnimator.GetTargetRectDips(this) is { } targetRect)
            return targetRect;

        if (Opacity <= 0.05 || ActualWidth <= 0 || ActualHeight <= 0)
            return null;

        return new Rect(Left, Top, Width, Height);
    }

    internal Rect? GetVisibleVolumeFlyoutRect()
    {
        if (volumeMixerWindow == null || !volumeMixerWindow.IsVisible || WindowSlideAnimator.IsClosing(volumeMixerWindow))
            return null;

        if (WindowSlideAnimator.GetTargetRectDips(volumeMixerWindow) is { } targetRect)
            return targetRect;

        if (volumeMixerWindow.Opacity <= 0.05)
            return null;

        double h = volumeMixerWindow.ActualHeight > 0 ? volumeMixerWindow.ActualHeight : volumeMixerWindow.Height;
        double w = volumeMixerWindow.ActualWidth > 0 ? volumeMixerWindow.ActualWidth : volumeMixerWindow.Width;
        return new Rect(volumeMixerWindow.Left, volumeMixerWindow.Top, w, h);
    }

    internal Rect? GetVisibleDeviceSwitchFlyoutRect()
    {
        if (_deviceSwitchWindow == null || !_deviceSwitchWindow.IsVisible || WindowSlideAnimator.IsClosing(_deviceSwitchWindow))
            return null;

        if (WindowSlideAnimator.GetTargetRectDips(_deviceSwitchWindow) is { } targetRect)
            return targetRect;

        if (_deviceSwitchWindow.Opacity <= 0.05)
            return null;

        double h = _deviceSwitchWindow.ActualHeight > 0 ? _deviceSwitchWindow.ActualHeight : _deviceSwitchWindow.Height;
        double w = _deviceSwitchWindow.ActualWidth > 0 ? _deviceSwitchWindow.ActualWidth : _deviceSwitchWindow.Width;
        return new Rect(_deviceSwitchWindow.Left, _deviceSwitchWindow.Top, w, h);
    }

    internal void SyncDeviceSwitchFlyoutPosition()
    {
        _deviceSwitchWindow?.SyncPositionWithStack();
        _secondaryVolumeWindow?.SyncPositionWithStack();
    }

    private void MediaFlyoutCloseButton_Click(object sender, RoutedEventArgs e)
    {
        // Use the updated ShowMediaFlyout method with toggle mode to close the flyout
        ShowMediaFlyout(toggleMode: true, withVolume: true);
    }
}