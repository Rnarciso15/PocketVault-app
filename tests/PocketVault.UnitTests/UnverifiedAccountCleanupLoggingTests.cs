// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;

namespace PocketVault.UnitTests;

/// <summary>Falha transitória do limpador de contas por verificar: regista só o tipo da exceção. Só dados sintéticos.</summary>
public sealed class UnverifiedAccountCleanupLoggingTests
{
    [Fact]
    public async Task A_failing_account_is_skipped_and_only_the_exception_type_is_logged()
    {
        var logger = new CapturingLogger();
        var account = new ExpiredUnverifiedAccount(Guid.NewGuid(), "synthetic-hash");
        var service = new UnverifiedAccountCleanupService(new Candidates(account), new ThrowingDeletion(), null, logger);

        var deleted = await service.CleanAsync(CancellationToken.None);

        Assert.Equal(0, deleted);
        var failure = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains(nameof(InvalidOperationException), failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SYNTHETIC-SECRET-DETAIL", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(account.AccountId.ToString(), failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Entry(LogLevel Level, string Message);

    private sealed class CapturingLogger : ILogger<UnverifiedAccountCleanupService>
    {
        public List<Entry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(new Entry(logLevel, formatter(state, exception)));
    }

    private sealed class Candidates(ExpiredUnverifiedAccount account) : IUnverifiedAccountStore
    {
        public Task<IReadOnlyList<ExpiredUnverifiedAccount>> FindExpiredAsync(DateTimeOffset createdBefore, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExpiredUnverifiedAccount>>([account]);
    }

    private sealed class ThrowingDeletion : IAccountDeletionStore
    {
        public Task<AccountDeletionStoreOutcome> DeleteAsync(Guid accountId, string expectedPasswordHash, TransactionalEmail? confirmation,
            DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("SYNTHETIC-SECRET-DETAIL");
    }
}
