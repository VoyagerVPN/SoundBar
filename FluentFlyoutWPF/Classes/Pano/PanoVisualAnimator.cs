// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FluentFlyout.Classes.Pano;

internal static class PanoVisualAnimator
{
    private static readonly Duration OpacityDuration = new(TimeSpan.FromMilliseconds(180));
    private static readonly Duration BadgeDuration = new(TimeSpan.FromMilliseconds(200));

    public static void Apply(
        PanoIconVisualState state,
        UIElement iconElement,
        UIElement successBadge,
        UIElement errorBadge)
    {
        AnimateOpacity(iconElement, state.IconOpacity);
        AnimateBadge(successBadge, state.ShowSuccessCheck);
        AnimateBadge(errorBadge, state.ShowErrorCross);
    }

    private static void AnimateOpacity(UIElement element, double targetOpacity)
    {
        var anim = new DoubleAnimation
        {
            To = targetOpacity,
            Duration = OpacityDuration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private static void AnimateBadge(UIElement badge, bool show)
    {
        if (badge.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform(1, 1);
            badge.RenderTransformOrigin = new Point(0.5, 0.5);
            badge.RenderTransform = scale;
        }

        if (show)
        {
            bool wasHidden = badge.Visibility != Visibility.Visible;
            badge.Visibility = Visibility.Visible;

            var opacityAnim = new DoubleAnimation
            {
                From = wasHidden ? 0 : badge.Opacity,
                To = 1.0,
                Duration = BadgeDuration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            badge.BeginAnimation(UIElement.OpacityProperty, opacityAnim);

            if (wasHidden)
            {
                var scaleAnim = new DoubleAnimation
                {
                    From = 0.55,
                    To = 1.0,
                    Duration = BadgeDuration,
                    EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
            }
        }
        else if (badge.Visibility == Visibility.Visible)
        {
            var fadeOut = new DoubleAnimation
            {
                To = 0.0,
                Duration = new Duration(TimeSpan.FromMilliseconds(130)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (_, _) =>
            {
                if (badge.Opacity < 0.05)
                    badge.Visibility = Visibility.Collapsed;
            };
            badge.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }
        else
        {
            badge.Visibility = Visibility.Collapsed;
        }
    }
}
