// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Application.Beta;

public enum InviteStatus { Pending, Used, Expired, Revoked }

public static class BetaCapacityLimits
{
    public const int MaximumActiveAccounts = 25;
    public const long MaximumStorageBytes = 15_000_000_000L;
}

public sealed record InviteSummary(Guid InviteId, string? Label, DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc,
    DateTimeOffset? UsedUtc, DateTimeOffset? RevokedUtc, Guid? UsedByAccountId, InviteStatus Status);

public sealed record BetaLimits(int MaxActiveAccounts, long MaxStorageBytes, bool EmergencyStop, DateTimeOffset UpdatedUtc);

public sealed record BetaUsage(int ActiveAccounts, int PendingInvites, int UsedInvites, int ExpiredInvites, int RevokedInvites, long StorageBytes)
{
    /// <summary>Contas ativas com o email verificado (as que contam para o teto <c>max_active_accounts</c>).</summary>
    public int VerifiedAccounts { get; init; }

    /// <summary>Contas ativas com o email por verificar (contam para o teto próprio <see cref="AccountLimitsOptions.MaxUnverifiedAccounts"/>).</summary>
    public int UnverifiedAccounts { get; init; }
}

public enum InviteCreateOutcome { Created, AlreadyExists, AccountCeilingReached, EmergencyStop, EmailQueueFull, NotReplaceable }

public sealed record AdminActionContext(Guid AdministratorId, Guid CorrelationId, DateTimeOffset Now);

/// <summary>Convites e limites do beta público (ADR-0078). O convite guarda só o hash do código; o email vive apenas no payload da fila.</summary>
public interface IBetaAccessStore
{
    /// <summary>
    /// Cria o convite (e, na mesma transação, a mensagem na faixa autenticada da fila). <paramref name="replaces"/> revoga antes o
    /// convite pendente indicado (reenvio). O <paramref name="inviteId"/> fornecido pelo chamador torna a operação idempotente.
    /// </summary>
    Task<InviteCreateOutcome> CreateInviteAsync(Guid inviteId, byte[] codeHash, string? label, AdminActionContext actor,
        DateTimeOffset expiresUtc, TransactionalEmail? email, Guid? replaces, CancellationToken cancellationToken);

    Task<IReadOnlyList<InviteSummary>> ListInvitesAsync(int offset, int limit, DateTimeOffset now, CancellationToken cancellationToken);
    Task<InviteSummary?> FindInviteAsync(Guid inviteId, DateTimeOffset now, CancellationToken cancellationToken);
    Task<bool> RevokeInviteAsync(Guid inviteId, AdminActionContext actor, CancellationToken cancellationToken);

    Task<BetaLimits> GetLimitsAsync(CancellationToken cancellationToken);
    Task<BetaUsage> GetUsageAsync(DateTimeOffset now, CancellationToken cancellationToken);
    Task<long> ReadStorageBytesAsync(CancellationToken cancellationToken);
    Task<bool> UpdateLimitsAsync(int maxActiveAccounts, long maxStorageBytes, AdminActionContext actor, CancellationToken cancellationToken);
    Task<bool> SetEmergencyStopAsync(bool stopped, AdminActionContext actor, CancellationToken cancellationToken);

    Task<IReadOnlyList<BetaAuditEntry>> ReadAuditAsync(int offset, int limit, CancellationToken cancellationToken);
}

public sealed record BetaAuditEntry(Guid AuditId, DateTimeOffset AtUtc, Guid? AdministratorId, string Action, Guid? InviteId, string? Detail, Guid CorrelationId);


public sealed record BetaAccessOptions
{
    public const string SectionName = "PocketVault:Beta";
    public static readonly TimeSpan InviteLifetime = TimeSpan.FromDays(14);
    public const int MaximumLabelLength = 64;

    public int MaxDesktopClientsPerAccount { get; init; } = 5;

    public BetaAccessOptions Validate()
    {
        if (MaxDesktopClientsPerAccount is < 1 or > 20)
            throw new InvalidOperationException("PocketVault beta access configuration is invalid.");
        return this;
    }
}

/// <summary>
/// Tetos configuráveis de contas (ADR-0091 adenda 2026-11-18). As contas <b>por verificar</b> (email por provar, de registo público ou
/// convite) têm um teto próprio, independente do teto de contas verificadas (<c>max_active_accounts</c>, administrável em SQL).
/// </summary>
public sealed record AccountLimitsOptions
{
    public const string SectionName = "PocketVault:Accounts";
    public const int DefaultMaxUnverifiedAccounts = 100;
    public const int MinimumMaxUnverifiedAccounts = 1;
    public const int MaximumMaxUnverifiedAccounts = 1000;

    public int MaxUnverifiedAccounts { get; init; } = DefaultMaxUnverifiedAccounts;

    /// <summary>Contas por verificar que uma mesma origem (IP; /64 em IPv6) pode criar na janela (I2, 2026-11-18).</summary>
    public const int DefaultMaxUnverifiedPerOrigin = 5;
    public int MaxUnverifiedPerOrigin { get; init; } = DefaultMaxUnverifiedPerOrigin;
    /// <summary>Janela do limite por origem, em horas; por omissão 168 (o prazo do limpador, 7 dias).</summary>
    public const int DefaultUnverifiedOriginWindowHours = 168;
    public int UnverifiedOriginWindowHours { get; init; } = DefaultUnverifiedOriginWindowHours;

    public AccountLimitsOptions Validate()
    {
        if (MaxUnverifiedPerOrigin is < 1 or > 100 || UnverifiedOriginWindowHours is < 1 or > 720)
            throw new InvalidOperationException("PocketVault account limits configuration is invalid.");
        if (MaxUnverifiedAccounts is < MinimumMaxUnverifiedAccounts or > MaximumMaxUnverifiedAccounts)
            throw new InvalidOperationException("PocketVault account limits configuration is invalid.");
        return this;
    }
}
