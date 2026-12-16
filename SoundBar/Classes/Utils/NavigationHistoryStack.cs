// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyoutWPF.Classes.Utils;

/// <summary>
/// Deterministic back/forward navigation history stack for SettingsWindow mouse XButton1/XButton2 navigation.
/// </summary>
internal sealed class NavigationHistoryStack<T> where T : class
{
    private readonly Stack<T> _back = new();
    private readonly Stack<T> _forward = new();

    public T? Current { get; private set; }
    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    public void Visit(T page)
    {
        if (EqualityComparer<T>.Default.Equals(Current, page))
            return;

        if (Current != null)
            _back.Push(Current);

        Current = page;
        _forward.Clear();
    }

    public T? GoBack()
    {
        if (_back.Count == 0)
            return null;

        if (Current != null)
            _forward.Push(Current);

        Current = _back.Pop();
        return Current;
    }

    public T? GoForward()
    {
        if (_forward.Count == 0)
            return null;

        if (Current != null)
            _back.Push(Current);

        Current = _forward.Pop();
        return Current;
    }
}
