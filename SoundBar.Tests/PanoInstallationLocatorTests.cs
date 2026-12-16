// Copyright (c) 2024-2026 The FluentFlyout Authors
// SPDX-License-Identifier: GPL-3.0-or-later

using FluentFlyout.Classes.Pano;

namespace FluentFlyout.Tests;

public sealed class PanoInstallationLocatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"FluentFlyout-PanoLocator-{Guid.NewGuid():N}");

    public PanoInstallationLocatorTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void Locate_PrefersConfiguredPortableExecutable()
    {
        string configured = CreateExecutable("portable");
        string registry = CreateExecutable("registry");
        PanoInstallationLocator locator = new(
            new FakeProcessGateway(null),
            new FakeRegistryReader([registry]));

        Assert.Equal(configured, locator.Locate(configured));
    }

    [Fact]
    public void Locate_FallsBackFromInvalidConfiguredPathToRunningProcessAndRegistry()
    {
        string running = CreateExecutable("running");
        PanoInstallationLocator runningLocator = new(
            new FakeProcessGateway(running),
            new FakeRegistryReader([]));
        Assert.Equal(running, runningLocator.Locate("C:\\missing\\pano-scrobbler.exe"));

        string registry = CreateExecutable("registry");
        PanoInstallationLocator registryLocator = new(
            new FakeProcessGateway(null),
            new FakeRegistryReader([registry]));
        Assert.Equal(registry, registryLocator.Locate(null));
    }

    [Fact]
    public void Locate_InvalidatesNegativeCacheWhenConfiguredPathChanges()
    {
        PanoInstallationLocator locator = new(
            new FakeProcessGateway(null),
            new FakeRegistryReader([]),
            knownExecutableCandidates: []);
        Assert.Null(locator.Locate(null));

        string portable = CreateExecutable("portable");
        Assert.Equal(portable, locator.Locate(portable));
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private string CreateExecutable(string subdirectory)
    {
        string directory = Path.Combine(_directory, subdirectory);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "pano-scrobbler.exe");
        File.WriteAllBytes(path, [0x4D, 0x5A]);
        return path;
    }

    private sealed class FakeProcessGateway(string? path) : IPanoProcessGateway
    {
        public bool IsRunning() => path != null;
        public string? TryGetRunningExecutablePath() => path;
        public void Start(string executablePath) { }
    }

    private sealed class FakeRegistryReader(IReadOnlyList<string> candidates) : IPanoRegistryInstallReader
    {
        public IReadOnlyList<string> GetExecutableCandidates() => candidates;
    }
}
