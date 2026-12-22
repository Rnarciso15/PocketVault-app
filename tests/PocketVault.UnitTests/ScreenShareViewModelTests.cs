// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using Xunit;

namespace PocketVault.UnitTests;

/// <summary>Proteção contra partilhas de ecrã: sempre ativa, sem opção para a desligar.</summary>
public sealed class ScreenShareViewModelTests
{
    [Fact]
    public void ProtectionIsAlwaysOnAndAppliedAtStartup()
    {
        var viewModel = new ScreenShareViewModel();
        var previous = Environment.GetEnvironmentVariable(ScreenShareViewModel.TestProfileVariable);
        try
        {
            Environment.SetEnvironmentVariable(ScreenShareViewModel.TestProfileVariable, null);
            Assert.True(viewModel.IsHidden);
            ScreenCaptureProtection.SetEnabled(false);
            viewModel.ApplyStored();
            Assert.True(ScreenCaptureProtection.Enabled);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScreenShareViewModel.TestProfileVariable, previous);
            ScreenCaptureProtection.SetEnabled(false);
        }
    }

    [Fact]
    public void ADisposableTestProfileSkipsTheProtectionForDocumentationCaptures()
    {
        var viewModel = new ScreenShareViewModel();
        var previous = Environment.GetEnvironmentVariable(ScreenShareViewModel.TestProfileVariable);
        try
        {
            Environment.SetEnvironmentVariable(ScreenShareViewModel.TestProfileVariable, "x");
            ScreenCaptureProtection.SetEnabled(false);
            viewModel.ApplyStored();
            Assert.False(ScreenCaptureProtection.Enabled);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScreenShareViewModel.TestProfileVariable, previous);
            ScreenCaptureProtection.SetEnabled(false);
        }
    }
}
