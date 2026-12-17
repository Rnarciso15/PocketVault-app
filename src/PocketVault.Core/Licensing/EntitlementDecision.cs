// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Licensing;

/// <summary>Decisão comercial; não substitui autenticação, sessão desbloqueada ou autorização por cofre.</summary>
public sealed record EntitlementDecision
{
    internal EntitlementDecision(bool lifetime, bool cloudActive, long effectiveQuota, bool recovery, DateTimeOffset evaluatedAtUtc)
    {
        LocalPremiumLifetime = lifetime;
        CloudSubscriptionActive = cloudActive;
        CloudStorageQuota = effectiveQuota;
        CanRecoverCloudData = recovery;
        EvaluatedAtUtc = evaluatedAtUtc;
    }

    public bool LocalPremiumLifetime { get; }
    public bool CloudSubscriptionActive { get; }
    public long CloudStorageQuota { get; }
    public DateTimeOffset EvaluatedAtUtc { get; }
    public bool CanManageLocalPasswords => true;
    public bool CanReadExistingLocalData => true;
    public bool CanExportExistingLocalData => true;
    public bool CanCreateOrEditLocalPremium => LocalPremiumLifetime || CloudSubscriptionActive;
    public bool CanAccessWeb => CloudSubscriptionActive;
    public bool CanSynchronizeCloud => CloudSubscriptionActive;
    public bool CanRecoverCloudData { get; }
}
