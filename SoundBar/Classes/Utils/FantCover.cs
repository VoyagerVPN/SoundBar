// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace FluentFlyout.Classes.Utils;

/// <summary>
/// Shows album art in an <see cref="ImageBrush"/> at the exact pixel size its element is drawn at,
/// shrunk once with WIC's Fant filter (as Windows' own media controls do) instead of being scaled by WPF when drawn.
/// Follows the element's size and the window's DPI, and optionally crossfades between covers via an overlay element.
/// </summary>
internal sealed class FantCover
{
    private readonly FrameworkElement _frame;
    private readonly ImageBrush _brush;
    private readonly double _renderScale;
    private readonly FrameworkElement? _previousOverlay;
    private readonly ImageBrush? _previousBrush;
    private readonly FrameworkElement? _scaleTarget;
    private Window? _window;
    private BitmapImage? _source;
    private int _crossfadeGeneration;

    /// <param name="frame">The element the brush fills</param>
    /// <param name="brush">The brush that shows the cover</param>
    /// <param name="renderScale">Any render transform scale applied above the element (e.g. 0.9 in the taskbar widget)</param>
    /// <param name="previousOverlay">Optional overlay element placed above <paramref name="frame"/>'s background for smooth cover crossfades</param>
    /// <param name="previousBrush">Optional brush on <paramref name="previousOverlay"/> holding the outgoing cover during crossfade</param>
    /// <param name="scaleTarget">Optional element that receives a subtle spring-scale pulse on cover transitions</param>
    public FantCover(
        FrameworkElement frame,
        ImageBrush brush,
        double renderScale = 1.0,
        FrameworkElement? previousOverlay = null,
        ImageBrush? previousBrush = null,
        FrameworkElement? scaleTarget = null)
    {
        _frame = frame;
        _brush = brush;
        _renderScale = renderScale;
        _previousOverlay = previousOverlay;
        _previousBrush = previousBrush;
        _scaleTarget = scaleTarget;

        _frame.SizeChanged += (_, _) => Apply();
        _frame.Loaded += (_, _) =>
        {
            var window = Window.GetWindow(_frame);
            if (window != _window)
            {
                if (_window != null)
                    _window.DpiChanged -= Window_DpiChanged;
                _window = window;
                if (_window != null)
                    _window.DpiChanged += Window_DpiChanged;
            }
            Apply();
        };
    }

    /// <summary>
    /// The full-size thumbnail from <see cref="BitmapHelper.GetThumbnail"/>, or null for no cover
    /// </summary>
    public BitmapImage? Source
    {
        get => _source;
        set => SetSource(value, animate: false, durationMs: 0);
    }

    public void SetSource(BitmapImage? value, bool animate, int durationMs = 220)
    {
        bool changed = !ReferenceEquals(_source, value);
        ImageSource? outgoing = changed ? _brush.ImageSource : null;

        _source = value;
        Apply();

        if (!changed || _previousOverlay == null || _previousBrush == null)
            return;

        if (!animate || durationMs <= 0 || outgoing == null)
        {
            CancelCrossfade();
            return;
        }

        int generation = ++_crossfadeGeneration;
        _previousBrush.ImageSource = outgoing;
        _previousBrush.Opacity = _brush.Opacity;
        _previousOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        _previousOverlay.Opacity = 1.0;

        var fadeOut = new DoubleAnimation
        {
            From = 1.0,
            To = 0.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(durationMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

        fadeOut.Completed += (_, _) =>
        {
            if (_crossfadeGeneration != generation)
                return;

            _previousOverlay.Opacity = 0.0;
            _previousBrush.ImageSource = null;
        };

        _previousOverlay.BeginAnimation(UIElement.OpacityProperty, fadeOut);

        if (_scaleTarget != null && value != null)
        {
            _scaleTarget.RenderTransformOrigin = new Point(0.5, 0.5);
            if (_scaleTarget.RenderTransform is not ScaleTransform scaleTransform || scaleTransform.IsFrozen)
            {
                scaleTransform = new ScaleTransform(1.0, 1.0);
                _scaleTarget.RenderTransform = scaleTransform;
            }

            var springEase = new BackEase
            {
                Amplitude = 0.22,
                EasingMode = EasingMode.EaseOut
            };
            var scaleDuration = new Duration(TimeSpan.FromMilliseconds(Math.Min(durationMs + 40, 340)));
            var scaleAnim = new DoubleAnimation
            {
                From = 0.91,
                To = 1.0,
                Duration = scaleDuration,
                EasingFunction = springEase,
                FillBehavior = FillBehavior.Stop
            };
            scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }
    }

    private void CancelCrossfade()
    {
        if (_previousOverlay == null || _previousBrush == null)
            return;

        _crossfadeGeneration++;
        _previousOverlay.BeginAnimation(UIElement.OpacityProperty, null);
        _previousOverlay.Opacity = 0.0;
        _previousBrush.ImageSource = null;
    }

    private void Window_DpiChanged(object sender, DpiChangedEventArgs e) => Apply();

    private void Apply()
    {
        if (_source == null)
        {
            _brush.ImageSource = null;
            return;
        }

        double width = _frame.ActualWidth > 0 ? _frame.ActualWidth : _frame.Width;
        double height = _frame.ActualHeight > 0 ? _frame.ActualHeight : _frame.Height;
        if (double.IsNaN(width) || double.IsNaN(height) || width <= 0 || height <= 0)
        {
            // not laid out yet; SizeChanged will apply the sized cover
            _brush.ImageSource = _source;
            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(_frame);
        int pixelWidth = (int)Math.Round(width * dpi.DpiScaleX * _renderScale);
        int pixelHeight = (int)Math.Round(height * dpi.DpiScaleY * _renderScale);

        _brush.ImageSource = BitmapHelper.GetCoverForSize(_source, pixelWidth, pixelHeight) ?? _source;
    }
}
