// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Http;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class IdempotencyGateTests
{
    [Fact]
    public async Task Unavailable_reservation_returns_503_before_the_write_runs()
    {
        var store = new SyntheticStore { FailBegin = true };
        var writes = 0;
        var result = await IdempotencyGate.ExecuteAsync(store, Guid.NewGuid(), Guid.NewGuid(), "synthetic descriptor",
            _ => { writes++; return Task.FromResult(new IdempotentOutcome(201)); }, CancellationToken.None);
        Assert.Equal(503, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(0, writes);
        Assert.Equal(0, store.Abandons);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_completion_does_not_abandon_or_repeat_the_write(bool completionWasCommitted)
    {
        var store = new SyntheticStore { FailComplete = true, CompletionWasCommitted = completionWasCommitted };
        var writes = 0;
        var vault = Guid.NewGuid();
        var key = Guid.NewGuid();
        Task<IdempotentOutcome> Write(CancellationToken _) { writes++; return Task.FromResult(new IdempotentOutcome(201)); }
        var first = await IdempotencyGate.ExecuteAsync(store, vault, key, "synthetic descriptor", Write, CancellationToken.None);
        Assert.Equal(503, Assert.IsAssignableFrom<IStatusCodeHttpResult>(first).StatusCode);
        Assert.Equal(0, store.Abandons);
        var retry = await IdempotencyGate.ExecuteAsync(store, vault, key, "synthetic descriptor", Write, CancellationToken.None);
        Assert.Equal(completionWasCommitted ? 201 : 409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(retry).StatusCode);
        Assert.Equal(1, writes);
    }

    [Fact]
    public async Task A_cancelled_request_still_releases_its_key_so_the_retry_is_not_stuck_in_progress()
    {
        var store = new SyntheticStore { AbandonHonoursToken = true };
        var vault = Guid.NewGuid();
        var key = Guid.NewGuid();
        using var cancelled = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IdempotencyGate.ExecuteAsync(store, vault, key, "synthetic descriptor",
            async token => { await cancelled.CancelAsync(); token.ThrowIfCancellationRequested(); return new IdempotentOutcome(201); }, cancelled.Token));
        Assert.Equal(1, store.Abandons);
        var retry = await IdempotencyGate.ExecuteAsync(store, vault, key, "synthetic descriptor", _ => Task.FromResult(new IdempotentOutcome(201)), CancellationToken.None);
        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(retry).StatusCode);
    }

    private sealed class SyntheticStore : IIdempotencyStore
    {
        public bool FailBegin { get; init; }
        public bool FailComplete { get; init; }
        public bool CompletionWasCommitted { get; init; }
        public bool AbandonHonoursToken { get; init; }
        public int Abandons { get; private set; }
        private bool reserved;
        private bool completed;

        public Task<IdempotencyDecision> BeginAsync(Guid vaultId, Guid key, byte[] requestHash, CancellationToken cancellationToken)
        {
            if (FailBegin) throw new IdempotencyUnavailableException();
            if (reserved) return Task.FromResult(new IdempotencyDecision(completed ? IdempotencyState.Replay : IdempotencyState.InProgress,
                completed ? 201 : null));
            reserved = true;
            return Task.FromResult(new IdempotencyDecision(IdempotencyState.New));
        }
        public Task CompleteAsync(Guid vaultId, Guid key, int status, byte[]? body, CancellationToken cancellationToken)
        {
            completed = CompletionWasCommitted;
            if (FailComplete) throw new IdempotencyUnavailableException();
            completed = true;
            return Task.CompletedTask;
        }
        public Task AbandonAsync(Guid vaultId, Guid key, CancellationToken cancellationToken)
        {
            if (AbandonHonoursToken) cancellationToken.ThrowIfCancellationRequested();   // como a base de dados: um token cancelado impede a limpeza
            Abandons++; reserved = false; return Task.CompletedTask;
        }
        public Task<int> PurgeAsync(TimeSpan olderThan, CancellationToken cancellationToken, int maximum = int.MaxValue) => Task.FromResult(0);
    }
}
