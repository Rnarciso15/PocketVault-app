// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.Application.Privacy;
using PocketVault.Infrastructure.Privacy;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>«Esconder em partilhas de ecrã»: desligado por omissão, guardado por dispositivo e aplicado ao estado global das janelas.</summary>
public sealed class ScreenShareViewModelTests
{
    private sealed class MemoryStore(bool initial) : IScreenShareProtectionStore
    {
        public bool Value { get; private set; } = initial;
        public bool Load() => Value;
        public void Save(bool enabled) => Value = enabled;
    }

    [Fact]
    public void IsOffByDefaultAndSavingFollowsTheSwitch()
    {
        var store = new MemoryStore(false);
        var viewModel = new ScreenShareViewModel(store);
        try
        {
            Assert.False(viewModel.IsHidden);
            viewModel.IsHidden = true;
            Assert.True(store.Value);
            Assert.True(ScreenCaptureProtection.Enabled);
            viewModel.IsHidden = false;
            Assert.False(store.Value);
            Assert.False(ScreenCaptureProtection.Enabled);
        }
        finally { ScreenCaptureProtection.SetEnabled(false); }
    }

    [Fact]
    public void StoredChoiceIsAppliedAtStartup()
    {
        var viewModel = new ScreenShareViewModel(new MemoryStore(true));
        try
        {
            viewModel.ApplyStored();
            Assert.True(viewModel.IsHidden);
            Assert.True(ScreenCaptureProtection.Enabled);
        }
        finally { ScreenCaptureProtection.SetEnabled(false); }
    }

    [Fact]
    public void TheFileStoreRoundTripsAndIgnoresAMissingFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "pv-screen-share-" + Guid.NewGuid().ToString("N"), "screen-share.json");
        try
        {
            var store = new JsonScreenShareProtectionFile(path);
            Assert.False(store.Load());
            store.Save(true);
            Assert.True(store.Load());
            store.Save(false);
            Assert.False(store.Load());
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch (IOException) { } }
    }
}
