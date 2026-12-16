// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Tray;

internal readonly record struct TrayVolumeStepResult(float NewVolume, int NewPercent, bool ShouldUnmute);

internal readonly record struct TrayPopupPlacement(double Left, double Top);

internal static class TrayAudioLogic
{
    public const int MinStepPercent = 1;
    public const int MaxStepPercent = 20;
    public const int DefaultStepPercent = 2;

    public static int NormalizeStepPercent(int stepPercent) =>
        Math.Clamp(stepPercent <= 0 ? DefaultStepPercent : stepPercent, MinStepPercent, MaxStepPercent);

    public static TrayVolumeStepResult ComputeNextVolume(
        float currentVolume,
        bool isMuted,
        int wheelDelta,
        int stepPercent)
    {
        int clampedStep = NormalizeStepPercent(stepPercent);
        int currentPercent = (int)Math.Round(Math.Clamp(currentVolume, 0f, 1f) * 100f);
        if (wheelDelta == 0)
            return new TrayVolumeStepResult(currentPercent / 100f, currentPercent, false);

        int direction = wheelDelta > 0 ? 1 : -1;
        int nextPercent = Math.Clamp(currentPercent + direction * clampedStep, 0, 100);
        bool shouldUnmute = direction > 0 && isMuted && nextPercent > 0;
        return new TrayVolumeStepResult(nextPercent / 100f, nextPercent, shouldUnmute);
    }

    public static string FormatTooltip(
        string? deviceName,
        int volumePercent,
        bool isMuted,
        string mutedLabel = "Muted")
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        string status = isMuted || clamped == 0 ? mutedLabel : $"{clamped}%";
        string cleanName = string.IsNullOrWhiteSpace(deviceName) ? "SoundBar" : deviceName.Trim();
        string full = $"{cleanName} · {status}";

        // NOTIFYICONDATA.szTip max length is 128 chars including null terminator (127 visible).
        if (full.Length <= 120)
            return full;

        int maxNameLen = Math.Max(10, 120 - status.Length - 4);
        return $"{cleanName[..maxNameLen]}… · {status}";
    }

    public static bool IsPointInRect(
        int x,
        int y,
        int left,
        int top,
        int right,
        int bottom,
        int padding = 2)
    {
        if (right <= left || bottom <= top)
            return false;

        return x >= left - padding
            && x <= right + padding
            && y >= top - padding
            && y <= bottom + padding;
    }

    public static TrayPopupPlacement ComputePopupAnchor(
        double iconLeft,
        double iconTop,
        double iconWidth,
        double iconHeight,
        double popupWidth,
        double popupHeight,
        double workAreaLeft,
        double workAreaTop,
        double workAreaRight,
        double workAreaBottom,
        double gap = 10)
    {
        double iconCenterX = iconLeft + iconWidth / 2.0;
        double left = iconCenterX - popupWidth / 2.0;

        // Clamp horizontally inside work area with 8px screen margin
        double minLeft = workAreaLeft + 8;
        double maxLeft = Math.Max(minLeft, workAreaRight - popupWidth - 8);
        left = Math.Clamp(left, minLeft, maxLeft);

        // Place above taskbar by default; if taskbar is at top, place below icon
        double top;
        if (iconTop >= workAreaBottom - 4)
        {
            top = workAreaBottom - popupHeight - gap;
        }
        else if (iconTop + iconHeight <= workAreaTop + 4)
        {
            top = workAreaTop + gap;
        }
        else
        {
            top = iconTop - popupHeight - gap;
            if (top < workAreaTop + 8)
                top = iconTop + iconHeight + gap;
        }

        top = Math.Clamp(top, workAreaTop + 8, Math.Max(workAreaTop + 8, workAreaBottom - popupHeight - 8));
        return new TrayPopupPlacement(left, top);
    }
}
