// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

namespace FluentFlyout.Classes.Pano;

using System.IO;

internal sealed class PanoInstallationLocator : IPanoInstallationLocator
{
    private const string ExecutableName = "pano-scrobbler.exe";
    private static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromSeconds(30);

    private readonly IPanoProcessGateway _processGateway;
    private readonly IPanoRegistryInstallReader _registryInstallReader;
    private readonly TimeProvider _timeProvider;
    private readonly IReadOnlyList<string> _knownExecutableCandidates;
    private string? _cachedPath;
    private string? _cachedConfiguredPath;
    private DateTimeOffset _negativeCacheExpiresAt;

    public PanoInstallationLocator(
        IPanoProcessGateway processGateway,
        IPanoRegistryInstallReader? registryInstallReader = null,
        TimeProvider? timeProvider = null,
        IReadOnlyList<string>? knownExecutableCandidates = null)
    {
        _processGateway = processGateway;
        _registryInstallReader = registryInstallReader ?? new PanoRegistryInstallReader();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _knownExecutableCandidates = knownExecutableCandidates ?? GetDefaultExecutableCandidates();
    }

    public string? Locate(string? configuredPath)
    {
        string normalizedConfiguredPath = configuredPath?.Trim() ?? string.Empty;
        if (!string.Equals(_cachedConfiguredPath, normalizedConfiguredPath, StringComparison.OrdinalIgnoreCase))
            Invalidate();

        _cachedConfiguredPath = normalizedConfiguredPath;

        if (IsValidExecutable(_cachedPath))
            return _cachedPath;

        if (_negativeCacheExpiresAt > _timeProvider.GetUtcNow())
            return null;

        IEnumerable<string?> candidates = EnumerateCandidates(normalizedConfiguredPath);
        _cachedPath = candidates.FirstOrDefault(IsValidExecutable);
        if (_cachedPath == null)
            _negativeCacheExpiresAt = _timeProvider.GetUtcNow().Add(NegativeCacheDuration);

        return _cachedPath;
    }

    public void Invalidate()
    {
        _cachedPath = null;
        _cachedConfiguredPath = null;
        _negativeCacheExpiresAt = DateTimeOffset.MinValue;
    }

    internal static bool IsValidExecutable(string? path)
    {
        return !string.IsNullOrWhiteSpace(path)
            && string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase)
            && File.Exists(path);
    }

    private IEnumerable<string?> EnumerateCandidates(string configuredPath)
    {
        yield return configuredPath;
        yield return _processGateway.TryGetRunningExecutablePath();

        foreach (string registryPath in _registryInstallReader.GetExecutableCandidates())
            yield return registryPath;

        foreach (string knownPath in _knownExecutableCandidates)
            yield return knownPath;
    }

    private static IReadOnlyList<string> GetDefaultExecutableCandidates()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        return
        [
            Path.Combine(localAppData, "Programs", "Pano Scrobbler", ExecutableName),
            Path.Combine(localAppData, "pano-scrobbler", ExecutableName),
            Path.Combine(programFiles, "Pano Scrobbler", ExecutableName),
            Path.Combine(programFilesX86, "Pano Scrobbler", ExecutableName)
        ];
    }

}
