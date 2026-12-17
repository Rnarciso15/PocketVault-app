// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Web.Application.Auth;
using PocketVault.Core.Licensing;
using PocketVault.Web.Application.Commercial;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Impede que testes HTTP dependam de user-secrets ou da réplica do computador local.</summary>
internal static class IsolatedWebTestHost
{
    /// <summary>
    /// Chaves PocketVault__* que um programador costuma ter em user-secrets e que mudam o comportamento (envio de email,
    /// Stripe, licenças, bootstrap, privilégios de esquema, descarga do Desktop). Valores seguros por omissão, fixados por
    /// variável de ambiente: vence os user-secrets (carregados só em Development) e chega antes das leituras ansiosas do
    /// Program. Os segredos nunca são lidos; um valor vazio apaga o do user-secret. Os testes que precisam de outro valor
    /// definem a variável (ou a configuração em memória) explicitamente e este código não a sobrepõe.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> DevelopmentSafeDefaults = new Dictionary<string, string>
    {
        ["PocketVault__Email__DeliveryEnabled"] = "false",
        ["PocketVault__Distribution__DesktopBetaDownloadEnabled"] = "false",
        ["PocketVault__SqlServer__AllowSchemaModificationPrivileges"] = "false",
        ["PocketVault__Auth__OwnerBootstrapCode"] = "",
        ["PocketVault__Auth__OwnerBootstrapCodeExpiresUtc"] = "",
        ["PocketVault__Billing__Stripe__SecretKey"] = "",
        ["PocketVault__Billing__Stripe__WebhookSecret"] = "",
        ["PocketVault__Billing__Stripe__Mode"] = "",
        ["PocketVault__Billing__Sandbox__SchemaTargetDatabase"] = "",
        ["PocketVault__Licensing__Sandbox__LifetimePrivateKeyPkcs8Base64"] = "",
        ["PocketVault__Licensing__Sandbox__LifetimeKeyId"] = "",
        ["PocketVault__Licensing__Sandbox__CloudPrivateKeyPkcs8Base64"] = "",
        ["PocketVault__Licensing__Sandbox__CloudKeyId"] = "",
        ["PocketVault__Deployment__Mode"] = "Production",
        ["StripeCheckout__SecretKey"] = "",
        ["StripeCheckout__Enabled"] = "false"
    };

    /// <summary>
    /// O Program lê a configuração antes de o host de teste aplicar a sua; só uma variável de ambiente chega a tempo.
    /// O Sandbox de billing fica desligado em qualquer ambiente; em Development fixam-se também as restantes chaves.
    /// </summary>
    internal static void ApplyEnvironmentDefaults(string environmentName)
    {
        SetIfAbsent("PocketVault__Billing__Sandbox__Enabled", "false");
        if (!string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)) return;
        foreach (var (name, value) in DevelopmentSafeDefaults) SetIfAbsent(name, value);
    }

    private static void SetIfAbsent(string name, string value)
    {
        if (Environment.GetEnvironmentVariable(name) is null) Environment.SetEnvironmentVariable(name, value);
    }

    internal static void Configure(IWebHostBuilder builder, string environmentName = "Testing")
    {
        builder.UseEnvironment(environmentName);
        ApplyEnvironmentDefaults(environmentName);
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:PocketVaultAuth"] = null,
                ["VaultReplica:Path"] = null
            }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAccountIdentityStore>();
            services.AddSingleton<IAccountIdentityStore, SyntheticEmailProofIdentityStore>();
            services.RemoveAll<ICloudEntitlementSource>();
            services.AddSingleton<ICloudEntitlementSource, SyntheticActiveCloudEntitlementSource>();
            services.RemoveAll<ICloudQuotaReservationStore>();
            services.AddSingleton<ICloudQuotaReservationStore, SyntheticCloudQuotaReservationStore>();
        });
    }
}

internal sealed class SyntheticEmailProofIdentityStore : IAccountIdentityStore
{
    public Task<bool> CanClaimInitialOwnerAsync(Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<PendingAccountRegistration?> CreatePendingRegistrationAsync(Guid initialVaultId, string emailNormalized, string passwordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
    public Task<PendingAccountRegistration?> FindPendingRegistrationAsync(Guid registrationId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<PendingAccountRegistration?>(null);
    public Task<Guid?> CompletePendingRegistrationAsync(Guid registrationId, Guid enrollmentId, long acceptedStep, Guid initialVaultId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    public Task<AccountIdentity?> FindByEmailAsync(string emailNormalized, CancellationToken cancellationToken) => Task.FromResult<AccountIdentity?>(null);
    public Task<AccountIdentity?> FindByAccountIdAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult<AccountIdentity?>(null);
    public Task<bool> HasCurrentEmailProofAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(true);
    public Task<bool> UpgradeLegacyAccountAsync(Guid accountId, Guid initialVaultId, string emailNormalized, string passwordHash, CancellationToken cancellationToken) => Task.FromResult(false);
    public Task<Guid?> CreateLoginChallengeAsync(Guid accountId, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    public Task<Guid?> CreatePasswordLoginChallengeAsync(Guid accountId, string expectedPasswordHash, DateTimeOffset now, DateTimeOffset expiresUtc, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    public Task<(string Token, AuthSession Session)?> CompleteLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<(string Token, AuthSession Session)?>(null);
    public Task<Guid?> FindLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    public Task<Guid?> ConsumeLoginChallengeAsync(Guid challengeId, DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
}

internal sealed class SyntheticCloudQuotaReservationStore : ICloudQuotaReservationStore
{
    public bool AllowReservations { get; set; } = true;
    public Task<bool> TryReserveAsync(Guid accountId, Guid vaultId, Guid reservationId, long bytes, long quotaBytes,
        TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(AllowReservations);
    public Task<bool> RenewAsync(Guid accountId, Guid vaultId, Guid reservationId, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(true);
    public Task ReleaseAsync(Guid accountId, Guid vaultId, Guid reservationId, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task ReleaseUploadAsync(Guid vaultId, Guid reservationId, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<bool> CleanupExpiredUploadAsync(Guid accountId, Guid vaultId, Guid reservationId,
        Func<CancellationToken, Task<bool>> cleanupIfMissing, CancellationToken cancellationToken) => cleanupIfMissing(cancellationToken);
    public async Task<(bool HasActiveReservation, T? Result)> ExecuteWithActiveUploadReservationAsync<T>(Guid accountId,
        Guid vaultId, Guid reservationId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) where T : struct =>
        AllowReservations ? (true, await action(cancellationToken)) : (false, default);
    public Task<IReadOnlyList<ExpiredCloudUploadReservation>> ListExpiredUploadsAsync(DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ExpiredCloudUploadReservation>>([]);
}

internal sealed class SyntheticActiveCloudEntitlementSource : ICloudEntitlementSource
{
    public Task<CloudEntitlementSnapshot?> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        return Task.FromResult<CloudEntitlementSnapshot?>(new CloudEntitlementSnapshot(CloudEntitlementStatus.Active, new EntitlementState(false,
            new CloudSubscriptionPeriod(now.AddDays(-1), now.AddDays(1)), 5_000_000_000)));
    }
}
