// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using CommunityToolkit.Mvvm.ComponentModel;
using FluentFlyout.Classes;
using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Utils;
using FluentFlyout.Controls;
using FluentFlyoutWPF.Classes;
using FluentFlyoutWPF.Models;
using FluentFlyoutWPF.Windows;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Xml.Serialization;

namespace FluentFlyoutWPF.ViewModels;

/**
 * User Settings data model.
 */
public partial class UserSettings : ObservableObject
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    // List of non-XmlIgnore property names
    private static readonly HashSet<string> PersistedPropertyNames =
    [
        .. typeof(UserSettings)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanWrite && property.GetCustomAttribute<XmlIgnoreAttribute>() is null)
            .Select(property => property.Name)
    ];

    /// <summary>
    /// Saved width of the settings window
    /// </summary>
    [ObservableProperty]
    public partial double SettingsWindowWidth { get; set; }

    /// <summary>
    /// Saved height of the settings window
    /// </summary>
    [ObservableProperty]
    public partial double SettingsWindowHeight { get; set; }

    /// <summary>
    /// Saved horizontal position of the settings window
    /// </summary>
    [ObservableProperty]
    public partial double SettingsWindowLeft { get; set; }

    /// <summary>
    /// Saved vertical position of the settings window
    /// </summary>
    [ObservableProperty]
    public partial double SettingsWindowTop { get; set; }

    /// <summary>
    /// Saved window state of the settings window
    /// </summary>
    [ObservableProperty]
    public partial WindowState SettingsWindowState { get; set; }

    /// <summary>
    /// Use a compact layout
    /// </summary>
    [ObservableProperty]
    public partial bool CompactLayout { get; set; }

    /// <summary>
    /// Flyout Target Display
    /// </summary>
    [ObservableProperty]
    public partial int FlyoutSelectedMonitor { get; set; }

    /// <summary>
    /// Flyout position on screen
    /// </summary>
    [ObservableProperty]
    public partial int Position { get; set; }

    /// <summary>
    /// Scale for flyout animation speed
    /// </summary>
    [ObservableProperty]
    public partial int FlyoutAnimationSpeed { get; set; }

    /// <summary>
    /// Show player information in the flyout
    /// </summary>
    [ObservableProperty]
    public partial bool PlayerInfoEnabled { get; set; }

    /// <summary>
    /// Enable repeat button
    /// </summary>
    [ObservableProperty]
    public partial bool RepeatEnabled { get; set; }

    /// <summary>
    /// Enable shuffle button
    /// </summary>
    [ObservableProperty]
    public partial bool ShuffleEnabled { get; set; }

    /// <summary>
    /// Start minimized to tray when Windows starts
    /// </summary>
    [ObservableProperty]
    public partial bool Startup { get; set; }

    /// <summary>
    /// MediaFlyout Always Display
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDurationEditable))]
    public partial bool MediaFlyoutAlwaysDisplay { get; set; }

    [XmlIgnore] public bool IsDurationEditable => !MediaFlyoutAlwaysDisplay;

    /// <summary>
    /// Flyout display duration (milliseconds)
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText))]
    public partial int Duration { get; set; }

    [XmlIgnore]
    public string DurationText
    {
        get => Duration.ToString();
        set
        {
            if (int.TryParse(value, out var result))
            {
                Duration = result switch
                {
                    > 10000 => 10000,
                    < 0 => 0,
                    _ => result
                };
            }
            else
            {
                Duration = 3000;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Tray icon left-click behavior
    /// </summary>
    [ObservableProperty]
    [XmlElement(ElementName = "nIconLeftClick")]
    public partial int NIconLeftClick { get; set; }

    /// <summary>
    /// Center the title and artist text
    /// </summary>
    [ObservableProperty]
    public partial bool CenterTitleArtist { get; set; }

    /// <summary>
    /// Animation easing style index
    /// </summary>
    [ObservableProperty]
    public partial int FlyoutAnimationEasingStyle { get; set; }

    /// <summary>
    /// Flyout appearance/dismissal animation mode:
    /// 0 = None (instant), 1 = Edge slide (live Acrylic with monitor bezel clip), 2 = Classic fade
    /// </summary>
    [ObservableProperty]
    public partial int FlyoutAnimationMode { get; set; }

    /// <summary>
    /// App theme. 0 for default, 1 for light, 2 for dark.
    /// </summary>
    [ObservableProperty]
    public partial int AppTheme { get; set; }

    /// <summary>
    /// Enable media flyout
    /// </summary>
    [ObservableProperty]
    public partial bool MediaFlyoutEnabled { get; set; }

    /// <summary>
    /// Exclude volume keys from triggering media flyout
    /// </summary>
    [ObservableProperty]
    public partial bool MediaFlyoutVolumeKeysExcluded { get; set; }

    /// <summary>
    /// Use symbol-style tray icon
    /// </summary>
    [ObservableProperty]
    [XmlElement(ElementName = "nIconSymbol")]
    public partial bool NIconSymbol { get; set; }

    /// <summary>
    /// Hide tray icon completely
    /// </summary>
    [ObservableProperty]
    public partial bool NIconHide { get; set; }

    /// <summary>
    /// Disable flyout when a DirectX exclusive fullscreen app is detected
    /// </summary>
    [ObservableProperty]
    public partial bool DisableIfFullscreen { get; set; }

    /// <summary>
    /// Determines if the user has updated to a new version
    /// </summary>
    [ObservableProperty]
    public partial string LastKnownVersion { get; set; }

    /// <summary>
    /// Last app version whose changelog was successfully opened.
    /// </summary>
    [ObservableProperty]
    public partial string LastViewedChangelogVersion { get; set; }

    /// <summary>
    /// Show seekbar if the player supports it
    /// </summary>
    [ObservableProperty]
    public partial bool SeekbarEnabled { get; set; }

    /// <summary>
    /// Pause other media sessions when focusing a new one
    /// </summary>
    [ObservableProperty]
    public partial bool PauseOtherSessionsEnabled { get; set; }

    [ObservableProperty]
    public partial string PinnedSessionId { get; set; }

    /// <summary>
    /// Preset for media flyout background blur styles
    /// </summary>
    [ObservableProperty]
    public partial int MediaFlyoutBackgroundBlur { get; set; }

    /// <summary>
    /// Enable acrylic blur effect on all flyout windows
    /// </summary>
    [ObservableProperty]
    public partial bool MediaFlyoutAcrylicWindowEnabled { get; set; }

    [ObservableProperty]
    public partial bool VolumeMixerAcrylicWindowEnabled { get; set; }

    [XmlIgnore]
    public bool IsFlyoutAnimationActive => FlyoutAnimationMode != 0;

    [XmlIgnore]
    public bool IsTrayIconVisible => !NIconHide;

    [XmlIgnore]
    public bool CanConfigureStaticTrayIconStyle => !NIconHide && !DynamicAudioTrayIcon;

    [XmlIgnore]
    public bool CanConfigurePanoWidgetPosition => PanoIntegrationEnabled && PanoShowInTaskbarWidget;

    [XmlIgnore]
    public bool CanConfigureVolumeMixerHighlight => VolumeControlEnabled && VolumeMixerEnabled;

    [XmlIgnore]
    public bool CanConfigureTaskbarWidgetControlsPosition => TaskbarWidgetEnabled && TaskbarWidgetControlsEnabled;

    /// <summary>
    /// User's preferred app language (e.g., "system" for system default)
    /// </summary>
    [ObservableProperty]
    public partial string AppLanguage { get; set; }

    /// <summary>
    /// Language Options
    /// </summary>
    [XmlIgnore]
    public ObservableCollection<LanguageOption> LanguageOptions { get; } = [];

    [XmlIgnore]
    [ObservableProperty]
    public partial LanguageOption SelectedLanguage { get; set; }

    [XmlIgnore]
    [ObservableProperty]
    public partial FlowDirection FlowDirection { get; set; }

    [XmlIgnore]
    [ObservableProperty]
    public partial string FontFamily { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the taskbar widget is enabled
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetEnabled { get; set; }

    /// <summary>
    /// Widget Target Display
    /// </summary>
    [ObservableProperty]
    public partial int TaskbarWidgetSelectedMonitor { get; set; }

    /// <summary>
    /// Autohide Widget after a few milliseconds after pause 
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetAutoHide { get; set; }

    /// <summary>
    /// Gets or sets the position of the taskbar widget, represented as an integer value.
    /// 0: Left, 1: Center, 2: Right
    /// </summary>
    [ObservableProperty]
    public partial int TaskbarWidgetPosition { get; set; }

    /// <summary>
    /// Determines whether padding should be applied to the taskbar widget for the native Windows Widgets button
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetPadding { get; set; }

    /// <summary>
    /// Manual padding value in pixels applied to the taskbar widget
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskbarWidgetManualPaddingText))]
    public partial int TaskbarWidgetManualPadding { get; set; }

    [XmlIgnore]
    public string TaskbarWidgetManualPaddingText
    {
        get => TaskbarWidgetManualPadding.ToString();
        set
        {
            if (int.TryParse(value, out var result))
            {
                TaskbarWidgetManualPadding = result switch
                {
                    > 9999 => 9999,
                    < -9999 => -9999,
                    _ => result
                };
            }
            else
            {
                TaskbarWidgetManualPadding = 0;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets or sets a value indication whether the taskbar widget background should have a blur effect
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetBackgroundBlur { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the taskbar widget should be completely hidden from view when no media is playing.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetHideCompletely { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the taskbar widget should always be sized at its
    /// maximum width, so right-aligned controls don't shift when the song changes.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetFixedWidth { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the pause icon overlay should be completely hidden from view.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetShowPauseOverlay { get; set; }

    /// <summary>
    /// Gets or sets whether the media player's icon is shown on the taskbar widget album art.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetShowMediaPlayerIcon { get; set; }

    /// <summary>
    /// Whether taskbar widget controls (pause, previous, next) are enabled.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetControlsEnabled { get; set; }

    /// <summary>
    /// Position of the taskbar widget controls. 0: Left, 1: Right
    /// </summary>
    [ObservableProperty]
    public partial int TaskbarWidgetControlsPosition { get; set; }

    /// <summary>
    /// Taskbar widget seekbar presentation. 0: Off, 1: Bottom line, 2: Cover progress.
    /// </summary>
    [ObservableProperty]
    public partial int TaskbarWidgetSeekbarMode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the taskbar widget should play animations.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetAnimated { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the taskbar widget scrolling text (marquee) is enabled for long titles.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetScrollingEnabled { get; set; }

    /// <summary>
    /// Controls whether scrolling over the taskbar widget adjusts master or player volume.
    /// 0: Off, 1: Master volume, 2: Player volume
    /// </summary>
    [ObservableProperty]
    public partial int TaskbarWidgetScrollVolumeMode { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the taskbar widget scrolling text should loop forever.
    /// </summary>
    [ObservableProperty]
    public partial bool TaskbarWidgetScrollingTextLoopForever { get; set; }

    /// <summary>
    /// Gets or sets the speed of the taskbar widget scrolling text.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskbarWidgetScrollingTextSpeedText))]
    public partial int TaskbarWidgetScrollingTextSpeed { get; set; }

    [XmlIgnore]
    public string TaskbarWidgetScrollingTextSpeedText
    {
        get => TaskbarWidgetScrollingTextSpeed.ToString();
        set
        {
            if (int.TryParse(value, out var result))
            {
                TaskbarWidgetScrollingTextSpeed = result switch
                {
                    > 100 => 100,
                    < 1 => 1,
                    _ => result
                };
            }
            else
            {
                TaskbarWidgetScrollingTextSpeed = 20;
            }

            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Returns whether app filtering is enabled or disabled.
    /// </summary>
    [ObservableProperty]
    public partial bool AppFilteringEnabled { get; set; }

    /// <summary>
    /// Returns the active filtering mode. 0 for Whitelist, 1 for Blacklist.
    /// </summary>
    [ObservableProperty]
    public partial int AppFilteringMode { get; set; }

    /// <summary>
    /// Returns a list of apps that are allowed to display media/update the taskbar.
    /// </summary>
    [ObservableProperty]
    public partial ObservableCollection<string> AllowedApps { get; set; }

    /// <summary>
    /// Returns a list of apps that are NOT allowed to display media/update the taskbar.
    /// </summary>
    [ObservableProperty]
    public partial ObservableCollection<string> BlockedApps { get; set; }

    [ObservableProperty]
    public partial bool VolumeControlEnabled { get; set; }

    [ObservableProperty]
    public partial bool VolumeFlyoutShortcutEnabled { get; set; }

    [ObservableProperty]
    public partial bool VolumeControlAboveMediaFlyout { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeControlDurationText))]
    public partial int VolumeControlDuration { get; set; }

    [XmlIgnore]
    public string VolumeControlDurationText
    {
        get => VolumeControlDuration.ToString();
        set
        {
            if (int.TryParse(value, out var result))
            {
                VolumeControlDuration = result switch
                {
                    > 10000 => 10000,
                    < 0 => 0,
                    _ => result
                };
            }
            else
            {
                VolumeControlDuration = 3000;
            }

            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial bool VolumeMixerEnabled { get; set; }

    [ObservableProperty]
    public partial bool VolumeMixerHighlightActiveApps { get; set; }

    /// <summary>
    /// Gets or sets the opacity level of the acrylic blur effect.
    /// </summary>
    [ObservableProperty]
    public partial uint AcrylicBlurOpacity { get; set; }

    [ObservableProperty]
    public partial bool UseAlbumArtAsAccentColor { get; set; }

    /// <summary>
    /// Determines whether to use the legacy method for calculating taskbar width for widget positioning for compatibility with other taskbar mods
    /// </summary>
    [ObservableProperty]
    public partial bool LegacyTaskbarWidthEnabled { get; set; }

    [XmlIgnore]
    private bool _initializing = true;

    public UserSettings()
    {
        foreach (var supportedLanguage in LocalizationManager.SupportedLanguages)
        {
            LanguageOptions.Add(new LanguageOption(supportedLanguage.Key, supportedLanguage.Value));
        }

        CompactLayout = false;
        FlyoutSelectedMonitor = 0;
        Position = 0;
        FlyoutAnimationSpeed = 2;
        PlayerInfoEnabled = true;
        RepeatEnabled = false;
        ShuffleEnabled = false;
        Startup = true;
        Duration = 3000;
        NIconLeftClick = 0;
        CenterTitleArtist = false;
        SettingsWindowWidth = 900;
        SettingsWindowHeight = 700;
        SettingsWindowLeft = double.NaN;
        SettingsWindowTop = double.NaN;
        SettingsWindowState = WindowState.Normal;
        FlyoutAnimationEasingStyle = 2;
        FlyoutAnimationMode = 1;
        AppTheme = 0;
        MediaFlyoutEnabled = true;
        MediaFlyoutAlwaysDisplay = false;
        MediaFlyoutVolumeKeysExcluded = false;
        NIconSymbol = false;
        NIconHide = false;
        DisableIfFullscreen = true;
        LastKnownVersion = string.Empty;
        LastViewedChangelogVersion = string.Empty;
        SeekbarEnabled = false;
        PauseOtherSessionsEnabled = false;
        PinnedSessionId = string.Empty;
        MediaFlyoutBackgroundBlur = 0;
        AppLanguage = "system";
        FlowDirection = FlowDirection.LeftToRight;
        FontFamily = "Segoe UI Variable, Microsoft YaHei UI, Yu Gothic UI";
        MediaFlyoutAcrylicWindowEnabled = true;
        VolumeMixerAcrylicWindowEnabled = true;
        TaskbarWidgetEnabled = false;
        TaskbarWidgetSelectedMonitor = 0;
        TaskbarWidgetPosition = 0;
        TaskbarWidgetPadding = true;
        TaskbarWidgetManualPadding = 0;
        TaskbarWidgetBackgroundBlur = false;
        TaskbarWidgetHideCompletely = false;
        TaskbarWidgetFixedWidth = false;
        TaskbarWidgetShowPauseOverlay = true;
        TaskbarWidgetShowMediaPlayerIcon = true;
        TaskbarWidgetControlsEnabled = false;
        TaskbarWidgetControlsPosition = 1;
        TaskbarWidgetSeekbarMode = 0;
        TaskbarWidgetAnimated = true;
        TaskbarWidgetScrollingEnabled = false;
        TaskbarWidgetScrollVolumeMode = 1;
        TaskbarWidgetScrollingTextSpeed = 20;
        TaskbarWidgetScrollingTextLoopForever = false;
        AppFilteringEnabled = false;
        AppFilteringMode = 0;
        VolumeControlEnabled = false;
        VolumeFlyoutShortcutEnabled = true;
        VolumeControlAboveMediaFlyout = false;
        VolumeControlDuration = 3000;
        VolumeMixerEnabled = false;
        VolumeMixerHighlightActiveApps = false;
        AcrylicBlurOpacity = 175;
        UseAlbumArtAsAccentColor = false;
        LegacyTaskbarWidthEnabled = false;
        AllowedApps = [];
        BlockedApps = [];

        PropertyChanged += OnPropertyChangedSaveSettings;
    }

    [XmlIgnore]
    private CancellationTokenSource? _saveSettingsCts;

    private async void OnPropertyChangedSaveSettings(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_initializing) return;

        // Only trigger save if a persisted property changed
        if (string.IsNullOrEmpty(e.PropertyName) || !PersistedPropertyNames.Contains(e.PropertyName))
            return;

#if DEBUG
        Logger.Debug("Property '{PropertyName}' changed, scheduling settings save.", e.PropertyName);
#endif

        var newCts = new CancellationTokenSource();
        var oldCts = Interlocked.Exchange(ref _saveSettingsCts, newCts);
        oldCts?.Cancel();
        oldCts?.Dispose();

        try
        {
            await Task.Delay(500, newCts.Token);

            if (ReferenceEquals(_saveSettingsCts, newCts))
            {
                SettingsManager.SaveSettings();
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when replaced by a new property change
#if DEBUG
            Logger.Debug("Settings save canceled due to another property change.");
#endif
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "An error occurred while saving settings from property change.");
        }
        finally
        {
            if (Interlocked.CompareExchange(ref _saveSettingsCts, null, newCts) == newCts)
            {
                newCts.Dispose();
            }
        }
    }

    /// <summary>
    /// Called after deserialization to finalize initialization
    /// </summary>
    internal void CompleteInitialization()
    {
        // Keep legacy VolumeMixerAcrylicWindowEnabled synced with the unified Acrylic toggle
        if (VolumeMixerAcrylicWindowEnabled != MediaFlyoutAcrylicWindowEnabled)
            VolumeMixerAcrylicWindowEnabled = MediaFlyoutAcrylicWindowEnabled;
        _initializing = false;
    }

    partial void OnAppLanguageChanged(string oldValue, string newValue)
    {
        if (oldValue == newValue) return;
        SelectedLanguage = LanguageOptions.First(l => l.Tag == newValue);
    }

    partial void OnSelectedLanguageChanged(LanguageOption oldValue, LanguageOption newValue)
    {
        if (oldValue == newValue || _initializing) return;
        AppLanguage = newValue.Tag;
        LocalizationManager.ApplyLocalization();
    }

    /// <summary>
    /// Changes the application theme when the selection is changed. 0 for default, 1 for light, 2 for dark.
    /// </summary>
    partial void OnAppThemeChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;
        ThemeManager.ApplyAndSaveTheme(newValue);
    }

    partial void OnNIconSymbolChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        ThemeManager.UpdateTrayIcon();
    }

    partial void OnNIconHideChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(IsTrayIconVisible));
        OnPropertyChanged(nameof(CanConfigureStaticTrayIconStyle));
    }

    partial void OnFlyoutAnimationModeChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(IsFlyoutAnimationActive));
    }

    partial void OnMediaFlyoutAcrylicWindowEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        VolumeMixerAcrylicWindowEnabled = newValue;
        WindowBlurHelper.RefreshStyleForAllWindows();
    }

    partial void OnAcrylicBlurOpacityChanged(uint oldValue, uint newValue)
    {
        if (oldValue == newValue || _initializing) return;
        WindowBlurHelper.AdjustBlurOpacityForAllWindows(newValue);
    }

    partial void OnTaskbarWidgetEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigureTaskbarWidgetControlsPosition));
        if (_initializing) return;
        UpdateTaskbar();
    }

    // Update taskbar when relevant settings change
    partial void OnTaskbarWidgetPositionChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetManualPaddingChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetBackgroundBlurChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetAutoHideChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetHideCompletelyChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetFixedWidthChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetShowPauseOverlayChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetShowMediaPlayerIconChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetControlsEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigureTaskbarWidgetControlsPosition));
        if (_initializing) return;
        UpdateTaskbar();
    }

    partial void OnTaskbarWidgetControlsPositionChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;

        MainWindow mainWindow = (MainWindow)Application.Current.MainWindow;
        mainWindow.taskbarWindow?.Widget?.ReorderControls();
    }

    partial void OnTaskbarWidgetSeekbarModeChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnLegacyTaskbarWidthEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbar();
    }

    partial void OnVolumeFlyoutShortcutEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;

        if (Application.Current?.MainWindow is MainWindow mainWindow)
            mainWindow.ReapplyVolumeFlyoutHotkey();
    }

    private void UpdateTaskbar()
    {
        MainWindow mainWindow = (MainWindow)Application.Current.MainWindow;
        mainWindow.UpdateTaskbar();
    }

    partial void OnTaskbarWidgetScrollingEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbarMarquees();
    }

    partial void OnTaskbarWidgetScrollingTextLoopForeverChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbarMarquees();
    }

    partial void OnTaskbarWidgetScrollingTextSpeedChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;
        UpdateTaskbarMarquees();
    }

    private void UpdateTaskbarMarquees()
    {
        MainWindow mainWindow = (MainWindow)Application.Current.MainWindow;
        var widget = mainWindow.taskbarWindow?.Widget;
        if (widget == null) return;
        widget.Dispatcher.Invoke(widget.UpdateMarquees);
    }

    partial void OnUseAlbumArtAsAccentColorChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;
        BitmapHelper.GetDominantColors(1);
        MainWindow mainWindow = (MainWindow)Application.Current.MainWindow;
        mainWindow.taskbarWindow?.Widget?.UpdateCoverProgressColor();
    }

    partial void OnAppFilteringEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue || _initializing) return;

        MainWindow mainWindow = (MainWindow)Application.Current.MainWindow;
        mainWindow?.RefreshFilteredMedia();
    }

    partial void OnAppFilteringModeChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;

        MainWindow mainWindow = (MainWindow)Application.Current.MainWindow;
        mainWindow?.RefreshFilteredMedia();
    }

    partial void OnVolumeControlEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigureVolumeMixerHighlight));
        if (newValue == true || _initializing) return;

        // re-enable native volume flyout
        VolumeMixerWindow.ShowVolumeOsd();
    }

    partial void OnVolumeMixerEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigureVolumeMixerHighlight));
    }

    // Dynamic Audio Tray Icon & Scroll Wheel Volume
    [ObservableProperty]
    private bool _dynamicAudioTrayIcon = true;

    /// <summary>
    /// 0 = Volume Flyout, 1 = Native Windows tray tooltip only
    /// </summary>
    [ObservableProperty]
    private int _trayScrollFeedbackMode = 1;

    /// <summary>
    /// Volume change step in percent (1..20) per mouse wheel tick over tray icon.
    /// </summary>
    [ObservableProperty]
    private int _trayScrollVolumeStep = 2;

    partial void OnDynamicAudioTrayIconChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigureStaticTrayIconStyle));
        if (_initializing) return;
        (Application.Current?.MainWindow as MainWindow)?.RefreshTrayAudioIndicator();
    }

    // Audio Device Switcher (SoundSwitch replacement)
    public List<string> AudioSwitchPlaybackIds { get; set; } = [];
    public List<string> AudioSwitchRecordingIds { get; set; } = [];
    public List<AudioDeviceAlias> AudioDeviceAliases { get; set; } = [];
    public GlobalHotkeyConfig AudioSwitchPlaybackHotkey { get; set; } = GlobalHotkeyConfig.DefaultPlayback();
    public GlobalHotkeyConfig AudioSwitchRecordingHotkey { get; set; } = GlobalHotkeyConfig.DefaultRecording();

    [ObservableProperty]
    private bool _audioSwitchSyncCommunications = true;

    [ObservableProperty]
    private int _audioSwitchFlyoutPosition = 1; // 0=BL, 1=BC, 2=BR, 3=TL, 4=TC, 5=TR

    // Pano Scrobbler integration (zero-config)
    [ObservableProperty]
    private bool _panoIntegrationEnabled = true;

    [ObservableProperty]
    private int _panoPositionInFlyout = 0;

    [ObservableProperty]
    private bool _panoShowInTaskbarWidget = true;

    [ObservableProperty]
    private int _panoPositionInTaskbarWidget = 0;

    [ObservableProperty]
    private string _panoExecutablePath = string.Empty;

    partial void OnPanoIntegrationEnabledChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigurePanoWidgetPosition));
        if (_initializing) return;
        (Application.Current?.MainWindow as MainWindow)?.OnPanoSettingsChanged();
    }

    partial void OnPanoShowInTaskbarWidgetChanged(bool oldValue, bool newValue)
    {
        if (oldValue == newValue) return;
        OnPropertyChanged(nameof(CanConfigurePanoWidgetPosition));
        if (_initializing) return;
        (Application.Current?.MainWindow as MainWindow)?.OnPanoSettingsChanged();
    }

    partial void OnPanoPositionInTaskbarWidgetChanged(int oldValue, int newValue)
    {
        if (oldValue == newValue || _initializing) return;
        (Application.Current?.MainWindow as MainWindow)?.OnPanoSettingsChanged();
    }

    partial void OnPanoExecutablePathChanged(string? oldValue, string newValue)
    {
        if (oldValue == newValue || _initializing) return;
        (Application.Current?.MainWindow as MainWindow)?.OnPanoExecutablePathChanged();
    }
}