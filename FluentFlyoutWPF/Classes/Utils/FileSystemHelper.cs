// Copyright (c) 2024-2026 SoundBar
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace FluentFlyoutWPF.Classes.Utils;

internal static class FileSystemHelper
{
    public static string GetLogsPath()
    {
        string path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SoundBar");
        Directory.CreateDirectory(path);
        return path;
    }
}
