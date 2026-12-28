// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Tray;
using FluentFlyoutWPF.Classes;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace FluentFlyoutWPF.Classes.Converters;

/// <summary>
/// Converts (volume: float, endpointType: AudioEndpointType, isMuted: bool, foreground: Brush?)
/// into a crisp resolution-independent DrawingImage shared with the tray audio icon renderer.
/// </summary>
public sealed class AudioVolumeIconConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        float volume = values.Length > 0 && values[0] is float v ? v : 1f;
        AudioEndpointType endpointType = values.Length > 1 && values[1] is AudioEndpointType t
            ? t
            : AudioEndpointType.Speakers;
        bool isMuted = values.Length > 2 && values[2] is bool m && m;
        Color activeColor = values.Length > 3 && values[3] is SolidColorBrush scb
            ? scb.Color
            : Colors.White;

        int percent = (int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100f);
        bool effectiveMuted = isMuted || percent == 0;
        return AudioVolumeIconRenderer.CreateDrawingImage(endpointType, percent, effectiveMuted, activeColor);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
