// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;
using PocketVault.Web.Application.Administration;
using PocketVault.Web.Application.Beta;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.IntegrationTests;

/// <summary>O gate do beta continua a falhar fechado, mas deixa rasto limitado (sem texto da exceção).</summary>
public sealed class BetaAccessGateLoggingTests
{
    [Fact]
    public async Task A_store_failure_closes_the_gate_and_logs_the_failure_type_at_most_once_a_minute()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-11-12T10:00:00Z"));
        var logger = new RecordingLogger();
        var gate = new BetaAccessGate(new FailingStore(), time, logger);

        Assert.False(await gate.UploadsOpenAsync(default));
        Assert.False(await gate.RegistrationOpenAsync(default));
        Assert.Single(logger.Messages);
        Assert.Contains("InvalidOperationException", logger.Messages[0]);
        Assert.DoesNotContain("synthetic secret detail", logger.Messages[0]);

        time.Advance(TimeSpan.FromSeconds(61));
        Assert.False(await gate.UploadsOpenAsync(default));
        Assert.Equal(2, logger.Messages.Count);
    }

    private sealed class RecordingLogger : ILogger<BetaAccessGate>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Messages.Add(formatter(state, exception));
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FailingStore : IBetaAccessStore
    {
        public Task<InviteCreateOutcome> CreateInviteAsync(Guid inviteId, byte[] codeHash, string? label, AdminActionContext actor,
            DateTimeOffset expiresUtc, TransactionalEmail? email, Guid? replaces, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<InviteSummary>> ListInvitesAsync(int offset, int limit, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<InviteSummary?> FindInviteAsync(Guid inviteId, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RevokeInviteAsync(Guid inviteId, AdminActionContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BetaLimits> GetLimitsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("synthetic secret detail");
        public Task<BetaUsage> GetUsageAsync(DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<long> ReadStorageBytesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> UpdateLimitsAsync(int maxActiveAccounts, long maxStorageBytes, AdminActionContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> SetEmergencyStopAsync(bool stopped, AdminActionContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<BetaAuditEntry>> ReadAuditAsync(int offset, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
