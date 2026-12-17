// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Licensing;
using PocketVault.Core.Security;

namespace PocketVault.Web.Application.Commercial;

public enum CloudEntitlementStatus
{
    Active = 0,
    Expired = 1,
    Revoked = 2,
    Unknown = 3,
    Unavailable = 4,
    /// <summary>
    /// Direito Cloud terminado com janela de 30 dias de leitura e exportação pela Web (ADR-0083, ADR-0086 R-20). Só a autoridade
    /// server-side a devolve; nunca concede escrita, sincronização nem acesso por Desktop ou extensão.
    /// </summary>
    ReadOnlyRecovery = 5
}

public enum CloudCredentialKind
{
    WebCookie = 0,
    DesktopBearer = 1,
    ExtensionBearer = 2,
    ExtensionEntryWriter = 3
}

public enum CloudRequestOperation
{
    Read = 0,
    Write = 1,
    Sync = 2
}

/// <summary>Resultado da consulta a uma autoridade server-side; nunca é preenchido a partir do cliente.</summary>
public sealed record CloudEntitlementSnapshot(CloudEntitlementStatus Status, EntitlementState? Entitlement = null);

public interface ICloudEntitlementSource
{
    Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken);
}

public sealed record CloudEntitlementEvaluation(CloudEntitlementStatus Status, long QuotaBytes, DateTimeOffset EvaluatedAtUtc)
{
    public bool IsActive => Status == CloudEntitlementStatus.Active;
    public bool IsReadOnlyRecovery => Status == CloudEntitlementStatus.ReadOnlyRecovery;

    public bool Allows(CloudCredentialKind credential, CloudRequestOperation operation)
    {
        if (!Enum.IsDefined(credential) || !Enum.IsDefined(operation)) return false;
        // Recuperação: leitura e exportação pela Web apenas (nunca sync, escrita, Desktop ou extensão).
        if (IsReadOnlyRecovery)
            return credential == CloudCredentialKind.WebCookie && operation == CloudRequestOperation.Read;
        return IsActive
            && (credential != CloudCredentialKind.ExtensionBearer || operation == CloudRequestOperation.Read)
            && (credential != CloudCredentialKind.ExtensionEntryWriter || operation == CloudRequestOperation.Write);
    }
}

/// <summary>Composição sem autoridade comercial; nenhum pedido Cloud é concedido por omissão.</summary>
public sealed class NoCloudEntitlementSource : ICloudEntitlementSource
{
    public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken) =>
        Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Unknown));
}

public sealed class TimeProviderClock(TimeProvider timeProvider) : IClock
{
    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
}
