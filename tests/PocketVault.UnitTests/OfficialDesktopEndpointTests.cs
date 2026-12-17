// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Accounts;
using System.IO;

namespace PocketVault.UnitTests;

public sealed class OfficialDesktopEndpointTests
{
    [Fact]
    public async Task The_public_composition_uses_only_the_canonical_https_origin()
    {
        var endpoints = new OfficialDesktopEndpointStore();
        Assert.Equal("https://www.pocketvault.pt/", (await endpoints.LoadAsync())!.Address.AbsoluteUri);
        await Assert.ThrowsAsync<NotSupportedException>(async () =>
            await endpoints.SaveAsync(new DesktopServerEndpoint(new Uri("https://alternate.example.test/"))));
        Assert.Equal(OfficialDesktopEndpointStore.Origin, (await endpoints.LoadAsync())!.Address);
    }

    [Fact]
    public async Task Production_ignores_legacy_and_foreign_dpapi_records_and_keeps_official_records()
    {
        var directory = Directory.CreateTempSubdirectory("PocketVault-Origin-");
        try
        {
            var credentialPath = Path.Combine(directory.FullName, "account.bin");
            var activationPath = Path.Combine(directory.FullName, "activation.bin");
            var official = OfficialDesktopEndpointStore.Origin;
            var foreign = new Uri("https://alternate.example.test/");
            var now = DateTimeOffset.UtcNow;
            var credential = new DesktopAccountCredential(Guid.NewGuid(), new string('A', 43), now.AddDays(1));
            var proof = new DesktopActivationRecord(Guid.NewGuid(), credential.DeviceId, now, now);
            var unboundCredentials = new WindowsDpapiDesktopAccountCredentialStore(credentialPath);
            var unboundActivations = new WindowsDpapiDesktopActivationStore(activationPath);
            var credentials = new WindowsDpapiDesktopAccountCredentialStore(credentialPath, official);
            var activations = new WindowsDpapiDesktopActivationStore(activationPath, official);
            foreach (var oldOrigin in new Uri?[] { null, foreign })
            {
                await unboundCredentials.SaveAsync(credential with { IssuerOrigin = oldOrigin }, default);
                await unboundActivations.SaveAsync(proof with { IssuerOrigin = oldOrigin }, default);
                Assert.Null(await credentials.LoadAsync(default));
                Assert.Null(await activations.LoadAsync(default));
            }

            var bound = credential with { IssuerOrigin = official };
            await credentials.SaveAsync(bound, default);
            await activations.SaveAsync(proof, default);
            Assert.Equal(bound, await credentials.LoadAsync(default));
            Assert.Equal(proof with { IssuerOrigin = official }, await activations.LoadAsync(default));
        }
        finally { directory.Delete(recursive: true); }
    }
}
