// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.AudioSwitcher;
using FluentFlyout.Classes.Settings;
using FluentFlyoutWPF.Classes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace FluentFlyoutWPF.Pages;

public partial class AudioDevicesPage : Page
{
    private AudioDeviceKind _activeKind = AudioDeviceKind.Playback;
    private bool _isCapturingHotkey;
    private bool _suppressEvents;

    public AudioDevicesPage()
    {
        InitializeComponent();
        DataContext = SettingsManager.Current;
        Loaded += (_, _) => RefreshUi();
    }

    private GlobalHotkeyConfig CurrentHotkey => _activeKind == AudioDeviceKind.Playback
        ? SettingsManager.Current.AudioSwitchPlaybackHotkey
        : SettingsManager.Current.AudioSwitchRecordingHotkey;

    private void PlaybackTab_Click(object sender, RoutedEventArgs e)
    {
        if (_activeKind == AudioDeviceKind.Playback)
            return;

        _activeKind = AudioDeviceKind.Playback;
        _isCapturingHotkey = false;
        UpdateTabAppearance();
        RefreshUi();
    }

    private void RecordingTab_Click(object sender, RoutedEventArgs e)
    {
        if (_activeKind == AudioDeviceKind.Recording)
            return;

        _activeKind = AudioDeviceKind.Recording;
        _isCapturingHotkey = false;
        UpdateTabAppearance();
        RefreshUi();
    }

    private void UpdateTabAppearance()
    {
        bool isPlayback = _activeKind == AudioDeviceKind.Playback;
        PlaybackTabButton.Appearance = isPlayback ? ControlAppearance.Primary : ControlAppearance.Transparent;
        PlaybackTabButton.BorderThickness = new Thickness(isPlayback ? 1 : 0);
        RecordingTabButton.Appearance = !isPlayback ? ControlAppearance.Primary : ControlAppearance.Transparent;
        RecordingTabButton.BorderThickness = new Thickness(!isPlayback ? 1 : 0);
    }

    private void FlyoutPosition_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents)
            return;

        SettingsManager.SaveSettings();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => RefreshUi();

    private void RefreshUi()
    {
        _suppressEvents = true;
        try
        {
            UpdateTabAppearance();
            var hotkey = CurrentHotkey;
            HotkeyCaptureButton.Content = hotkey.ToDisplayString();
            HotkeyEnabledSwitch.IsChecked = hotkey.Enabled;
            HotkeyStatusText.Text = TryFindResource("AudioSwitch_HotkeyHint")?.ToString() ?? "Click and press key combination";
        }
        finally
        {
            _suppressEvents = false;
        }

        SelectedDevicesPanel.Children.Clear();
        ConnectedDevicesPanel.Children.Clear();
        DisconnectedDevicesPanel.Children.Clear();

        var mainWindow = Application.Current.MainWindow as MainWindow;
        var service = mainWindow?.AudioSwitchService ?? new AudioSwitchService();
        var devices = service.GetDevices(_activeKind);

        var selected = devices.Where(d => d.IsSelected).ToList();
        var connected = devices.Where(d => !d.IsSelected && d.IsConnected).ToList();
        var disconnected = devices.Where(d => !d.IsSelected && !d.IsConnected).ToList();

        PopulateGroup(SelectedDevicesPanel, selected, service);
        PopulateGroup(ConnectedDevicesPanel, connected, service);
        PopulateGroup(DisconnectedDevicesPanel, disconnected, service);
    }

    private void PopulateGroup(StackPanel panel, IReadOnlyList<AudioDeviceEntry> devices, AudioSwitchService service)
    {
        if (devices.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = TryFindResource("AudioSwitch_GroupEmpty")?.ToString() ?? "No devices",
                Opacity = 0.5,
                Margin = new Thickness(4, 2, 0, 6)
            });
            return;
        }

        bool isPlayback = _activeKind == AudioDeviceKind.Playback;
        var headerGrid = new Grid { Margin = new Thickness(13, 0, 13, 4) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (isPlayback)
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

        int colIdx = 1;
        if (isPlayback)
        {
            var iconColHeader = new TextBlock
            {
                Text = TryFindResource("AudioSwitch_ColumnIcon")?.ToString() ?? "Icon",
                FontSize = 11,
                Opacity = 0.55,
                Margin = new Thickness(2, 0, 8, 0),
            };
            Grid.SetColumn(iconColHeader, colIdx++);
            headerGrid.Children.Add(iconColHeader);
        }

        var nameColHeader = new TextBlock
        {
            Text = TryFindResource("AudioSwitch_ColumnName")?.ToString() ?? "Display name",
            FontSize = 11,
            Opacity = 0.55,
            Margin = new Thickness(2, 0, 8, 0),
        };
        Grid.SetColumn(nameColHeader, colIdx);
        headerGrid.Children.Add(nameColHeader);
        panel.Children.Add(headerGrid);

        foreach (var device in devices)
        {
            var card = new Card
            {
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(12, 10, 12, 10)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = isPlayback ? new GridLength(148) : new GridLength(0) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

            var checkBox = new CheckBox
            {
                IsChecked = device.IsSelected,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            checkBox.Checked += (_, _) =>
            {
                AudioSwitchService.SetDeviceSelected(device, true);
                RefreshUi();
            };
            checkBox.Unchecked += (_, _) =>
            {
                AudioSwitchService.SetDeviceSelected(device, false);
                RefreshUi();
            };
            Grid.SetColumn(checkBox, 0);
            grid.Children.Add(checkBox);

            var icon = new SymbolIcon
            {
                Symbol = device.Kind == AudioDeviceKind.Recording
                    ? SymbolRegular.Mic24
                    : device.EndpointType switch
                    {
                        AudioEndpointType.Headphones => SymbolRegular.Headphones24,
                        AudioEndpointType.DigitalDisplay => SymbolRegular.Desktop24,
                        _ => SymbolRegular.Speaker224
                    },
                FontSize = 20,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Opacity = device.IsConnected ? 1.0 : 0.45
            };
            Grid.SetColumn(icon, 1);
            grid.Children.Add(icon);

            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            nameStack.Children.Add(new TextBlock
            {
                Text = device.DisplayName,
                FontWeight = device.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Opacity = device.IsConnected ? 1.0 : 0.55
            });
            if (!string.IsNullOrWhiteSpace(device.CustomName) && !string.Equals(device.CustomName, device.SystemName, StringComparison.Ordinal))
            {
                nameStack.Children.Add(new TextBlock
                {
                    Text = device.SystemName,
                    FontSize = 11,
                    Opacity = 0.55,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            Grid.SetColumn(nameStack, 2);
            grid.Children.Add(nameStack);

            if (device.Kind == AudioDeviceKind.Playback)
            {
                var iconCombo = new ComboBox
                {
                    Width = 140,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 8, 0),
                    ToolTip = TryFindResource("AudioSwitch_IconTypeTooltip")?.ToString() ?? "Device icon",
                };
                if (TryFindResource("DefaultComboBoxStyle") is Style comboStyle)
                    iconCombo.Style = comboStyle;

                iconCombo.Items.Add(BuildIconComboItem(SymbolRegular.Sparkle16, TryFindResource("AudioSwitch_IconAuto")?.ToString() ?? "Auto"));
                iconCombo.Items.Add(BuildIconComboItem(SymbolRegular.Speaker216, TryFindResource("AudioSwitch_IconSpeakers")?.ToString() ?? "Speakers"));
                iconCombo.Items.Add(BuildIconComboItem(SymbolRegular.Headphones16, TryFindResource("AudioSwitch_IconHeadphones")?.ToString() ?? "Headphones"));
                iconCombo.Items.Add(BuildIconComboItem(SymbolRegular.Desktop16, TryFindResource("AudioSwitch_IconMonitor")?.ToString() ?? "Monitor"));

                var currentOverride = AudioSwitchService.GetDeviceIconOverride(device.Id);
                iconCombo.SelectedIndex = currentOverride switch
                {
                    AudioEndpointType.Speakers => 1,
                    AudioEndpointType.Headphones => 2,
                    AudioEndpointType.DigitalDisplay => 3,
                    _ => 0
                };

                iconCombo.SelectionChanged += (_, _) =>
                {
                    if (_suppressEvents) return;
                    AudioEndpointType? chosen = iconCombo.SelectedIndex switch
                    {
                        1 => AudioEndpointType.Speakers,
                        2 => AudioEndpointType.Headphones,
                        3 => AudioEndpointType.DigitalDisplay,
                        _ => null
                    };
                    AudioSwitchService.SetDeviceIconOverride(device.Id, device.SystemName, chosen);
                    (Application.Current?.MainWindow as MainWindow)?.RefreshTrayAudioIndicator();
                    RefreshUi();
                };

                Grid.SetColumn(iconCombo, 3);
                grid.Children.Add(iconCombo);
            }

            var aliasBox = new TextBox
            {
                Text = device.CustomName,
                PlaceholderText = TryFindResource("AudioSwitch_AliasPlaceholder")?.ToString() ?? "Custom name...",
                ClearButtonEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            void CommitAlias()
            {
                string nextAlias = aliasBox.Text?.Trim() ?? string.Empty;
                if (!string.Equals(nextAlias, device.CustomName, StringComparison.Ordinal))
                {
                    AudioSwitchService.SetDeviceAlias(device.Id, device.SystemName, nextAlias);
                    (Application.Current?.MainWindow as MainWindow)?.RefreshTrayAudioIndicator();
                    RefreshUi();
                }
            }

            aliasBox.LostFocus += (_, _) => CommitAlias();
            aliasBox.PreviewKeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = true;
                    CommitAlias();
                    Keyboard.ClearFocus();
                }
                else if (args.Key == Key.Escape)
                {
                    args.Handled = true;
                    aliasBox.Text = device.CustomName;
                    Keyboard.ClearFocus();
                }
            };
            Grid.SetColumn(aliasBox, 4);
            grid.Children.Add(aliasBox);

            if (device.IsConnected)
            {
                var activateBtn = new Wpf.Ui.Controls.Button
                {
                    Content = device.IsDefault
                        ? (TryFindResource("AudioSwitch_ActiveBadge")?.ToString() ?? "Active")
                        : (TryFindResource("AudioSwitch_SwitchNow")?.ToString() ?? "Use"),
                    Appearance = device.IsDefault ? ControlAppearance.Primary : ControlAppearance.Secondary,
                    IsEnabled = !device.IsDefault,
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(12, 6, 12, 6),
                    MinWidth = 84
                };
                activateBtn.Click += (_, _) =>
                {
                    service.SwitchToDevice(device.Id, device.Kind);
                    RefreshUi();
                };
                Grid.SetColumn(activateBtn, 5);
                grid.Children.Add(activateBtn);
            }

            card.Content = grid;
            panel.Children.Add(card);
        }
    }

    private void HotkeyCaptureButton_Click(object sender, RoutedEventArgs e)
    {
        _isCapturingHotkey = true;
        HotkeyCaptureButton.Content = TryFindResource("AudioSwitch_PressKeys")?.ToString() ?? "Press keys...";
        HotkeyCaptureButton.Focus();
    }

    private void HotkeyCaptureButton_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_isCapturingHotkey)
            return;

        _isCapturingHotkey = false;
        HotkeyCaptureButton.Content = CurrentHotkey.ToDisplayString();
    }

    private void HotkeyCaptureButton_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isCapturingHotkey)
            return;

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _isCapturingHotkey = false;
            HotkeyCaptureButton.Content = CurrentHotkey.ToDisplayString();
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0)
            return;

        var mods = Keyboard.Modifiers;
        var hotkey = CurrentHotkey;
        hotkey.Ctrl = mods.HasFlag(ModifierKeys.Control);
        hotkey.Alt = mods.HasFlag(ModifierKeys.Alt);
        hotkey.Shift = mods.HasFlag(ModifierKeys.Shift);
        hotkey.Win = mods.HasFlag(ModifierKeys.Windows);
        hotkey.VirtualKey = vk;

        _isCapturingHotkey = false;
        SettingsManager.SaveSettings();
        ApplyHotkeys();
        RefreshUi();
    }

    private void HotkeyEnabledSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents)
            return;

        CurrentHotkey.Enabled = HotkeyEnabledSwitch.IsChecked == true;
        SettingsManager.SaveSettings();
        ApplyHotkeys();
    }

    private void ApplyHotkeys()
    {
        if (Application.Current.MainWindow is MainWindow mainWindow)
        {
            var (playbackOk, recordingOk) = mainWindow.ReapplyAudioSwitchHotkeys();
            bool ok = _activeKind == AudioDeviceKind.Playback ? playbackOk : recordingOk;
            if (!ok && CurrentHotkey.Enabled)
            {
                HotkeyStatusText.Text = TryFindResource("AudioSwitch_HotkeyConflict")?.ToString()
                    ?? "Hotkey is already in use by another app";
            }
        }
    }

    private static ComboBoxItem BuildIconComboItem(SymbolRegular symbol, string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new SymbolIcon
        {
            Symbol = symbol,
            FontSize = 14,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return new ComboBoxItem { Content = row };
    }
}
