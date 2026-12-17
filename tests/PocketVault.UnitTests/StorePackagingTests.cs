// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.Application.Windows;
using PocketVault.Infrastructure.Windows;

namespace PocketVault.UnitTests;

/// <summary>Instalação como pacote MSIX da Microsoft Store: sem atualizador interno e sem atalhos escritos pela aplicação.</summary>
public sealed class StorePackagingTests
{
    [Theory]
    [InlineData(122, true)]   // ERROR_INSUFFICIENT_BUFFER: há identidade de pacote
    [InlineData(0, true)]
    [InlineData(15700, false)] // APPMODEL_ERROR_NO_PACKAGE
    [InlineData(5, false)]
    public void PackagedDetectionFollowsTheWindowsResult(int code, bool expected) =>
        Assert.Equal(expected, PackagedApp.Detect(() => code));

    [Fact]
    public void MissingKernelEntryPointMeansNotPackaged() =>
        Assert.False(PackagedApp.Detect(() => throw new EntryPointNotFoundException()));

    [Fact]
    public async Task PackagedIntegrationNeverOffersNorWrites()
    {
        var integration = new StorePackagedWindowsIntegration();
        Assert.Equal(IntegrationDecision.Declined, integration.Inspect().Decision);
        Assert.False(integration.Inspect().IsIntegrated);
        Assert.Null(integration.ReadState());
        foreach (var outcome in new[]
        {
            await integration.ApplyAsync(new IntegrationRequest(true, true)), await integration.RepairAsync(),
            await integration.RemoveAsync(), await integration.DeclineAsync()
        })
        {
            Assert.False(outcome.Succeeded);
            Assert.Equal(StorePackagedWindowsIntegration.ManagedMessage, outcome.Message);
        }
    }

    [Fact]
    public async Task StoreManagedUpdateViewModelNeverChecksTheNetwork()
    {
        using var updates = new UpdateViewModel(null, null, null, "0.5.2", () => false, () => Task.FromResult(false), storeManaged: true);
        await updates.CheckNowCommand.ExecuteAsync(null);
        Assert.Equal(UpdatePresentationState.Current, updates.State);
        Assert.False(updates.HasUpdate);
        Assert.Contains("Microsoft Store", updates.StatusMessage);
    }
}
