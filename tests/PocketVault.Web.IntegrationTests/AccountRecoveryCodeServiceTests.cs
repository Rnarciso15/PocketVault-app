// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountRecoveryCodeServiceTests
{
    [Fact]
    public async Task IssuesEightUniqueHighEntropyCodesAndStoresOnlyDigests()
    {
        var store = new RecordingRecoveryCodeStore();
        var service = new AccountRecoveryCodeService(store);

        var codes = await service.IssueAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(8, codes.Count);
        Assert.Equal(8, codes.Distinct(StringComparer.Ordinal).Count());
        Assert.All(codes, code => Assert.Matches("^[A-Za-z0-9_-]{43}$", code));
        Assert.Equal(8, store.Hashes.Count);
        Assert.All(store.Hashes, hash => Assert.Equal(32, hash.Length));
        Assert.DoesNotContain(store.Hashes, hash => codes.Any(code => System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(hash, System.Text.Encoding.ASCII.GetBytes(code))));
    }

    private sealed class RecordingRecoveryCodeStore : IAccountRecoveryCodeStore
    {
        public IReadOnlyList<byte[]> Hashes { get; private set; } = [];
        public Task ReplaceRecoveryCodeHashesAsync(Guid accountId, IReadOnlyList<byte[]> hashes, CancellationToken cancellationToken)
        {
            Hashes = hashes.Select(hash => hash.ToArray()).ToArray();
            return Task.CompletedTask;
        }
        public Task<bool> ConsumeRecoveryCodeAsync(Guid accountId, string code, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
