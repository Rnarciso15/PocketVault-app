// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Application.Replica;
using PocketVault.Web.Application.Vault;
using PocketVault.Web.Infrastructure.Auth;
using PocketVault.Web.Infrastructure.Replica;
using PocketVault.Web.Infrastructure.Vault;

namespace PocketVault.Web.Infrastructure;

public static class WebInfrastructureServices
{
    /// <summary>Liga as portas do <c>Web.Application</c> aos adaptadores: SQL Server, Data Protection (TOTP), DPAPI (operador local), QRCoder, ficheiro da réplica e pasta em disco dos documentos.</summary>
    /// <param name="authConnectionString">A ligação à base de contas. Sem ela o host arranca, mas as rotas com base falham.</param>
    /// <param name="initialVaultId">O cofre a que a conta do dono pertence.</param>
    /// <param name="replicaPath">O ficheiro da réplica cifrada, ou <c>null</c> se não estiver configurada. Ignorado quando <paramref name="readsFromStore"/> é verdadeiro.</param>
    /// <param name="documentsPath">
    /// A pasta dos blocos cifrados dos documentos (<c>Vault:DocumentsPath</c>), absoluta e <b>fora</b> da pasta do site, ou
    /// <c>null</c> se ainda não há documentos neste servidor. Uma pasta dentro do site faz o servidor recusar arrancar.
    /// </param>
    /// <param name="readsFromStore">
    /// Se as leituras vêm do armazém em vez do ficheiro (<c>Vault:ReplicaSource=Store</c>, ADR-0036 F3). Por omissão
    /// <c>false</c>: o comportamento de sempre não muda enquanto o operador não confirmar a importação no G4.
    /// </param>
    private static HttpClient NewProviderClient() =>
        new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) }) { Timeout = TimeSpan.FromSeconds(10) };

    public static IServiceCollection AddPocketVaultWebInfrastructure(this IServiceCollection services,
        string? authConnectionString, Guid initialVaultId, string? replicaPath, string? documentsPath = null,
        bool readsFromStore = false)
    {
        var connectionString = authConnectionString ?? "Server=127.0.0.1,1;Database=pocketvault_auth_unconfigured;Integrated Security=true;Encrypt=true;TrustServerCertificate=false;Connect Timeout=1";
        services.AddSingleton(new PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider(connectionString));
        services.AddSingleton(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthSchemaReadinessChecker(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>(),
            provider.GetService<PocketVault.Web.Infrastructure.SqlServer.SqlServerAdditionalSchemaTables>()));
        services.AddSingleton<IAuthStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString, null,
            provider.GetService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
        services.AddSingleton<IAccountIdentityStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString, null,
            provider.GetService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
        services.AddSingleton<IAccountPasskeyStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString, null,
            provider.GetService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
        services.AddSingleton<IAccountRecoveryCodeStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString, null,
            provider.GetService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
        services.AddSingleton(provider => new PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString,
            provider.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(),
            provider.GetRequiredService<IConfiguration>().GetValue<bool>("PocketVault:Email:DeliveryEnabled")));
        services.AddSingleton<PocketVault.Web.Application.Email.IAccountPasswordResetRequestQueue>(provider =>
            provider.GetRequiredService<PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox>());
        services.AddSingleton<IAccountEmailStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString,
            provider.GetRequiredService<PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox>(),
            provider.GetService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
        services.AddSingleton<IPasskeyChallengeStore, PocketVault.Web.Infrastructure.SqlServer.SqlServerPasskeyChallengeStore>();
        services.AddSingleton<IExtensionAuthStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerExtensionAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<IDesktopAccountAuthStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerDesktopAccountAuthStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<IDesktopClientStore>(provider =>
        {
            // Uma só autoridade para o limite de dispositivos: a quota técnica (PocketVault:Quotas:MaxRegisteredDevices).
            // O valor antigo do beta só vale se estiver configurado explicitamente (compatibilidade com instalações existentes).
            var configuration = provider.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
            var explicitBeta = configuration?["PocketVault:Beta:MaxDesktopClientsPerAccount"] is not null
                ? provider.GetService<PocketVault.Web.Application.Beta.BetaAccessOptions>()?.MaxDesktopClientsPerAccount
                : null;
            var limit = explicitBeta
                ?? provider.GetService<PocketVault.Web.Application.Quotas.CloudTechnicalQuotas>()?.MaxRegisteredDevices
                ?? new PocketVault.Web.Application.Quotas.CloudTechnicalQuotas().MaxRegisteredDevices;
            return new PocketVault.Web.Infrastructure.SqlServer.SqlServerDesktopClientStore(
                provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString, limit);
        });
        services.AddSingleton<PocketVault.Web.Application.Beta.IBetaAccessStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerBetaAccessStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString,
            provider.GetRequiredService<PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox>(),
            provider.GetService<PocketVault.Web.Application.Beta.AccountLimitsOptions>()));
        services.AddSingleton<PocketVault.Web.Application.Beta.ICloudStorageReconciliation>(provider =>
        {
            // Cache curta com single-flight (0 desliga); o varrimento soma tabelas inteiras.
            var seconds = int.TryParse(provider.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["PocketVault:Admin:StorageReconciliationCacheSeconds"],
                System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var configured) && configured <= 600
                ? configured : (int)PocketVault.Web.Application.Beta.CachedCloudStorageReconciliation.DefaultLifetime.TotalSeconds;
            return new PocketVault.Web.Application.Beta.CachedCloudStorageReconciliation(
                new PocketVault.Web.Infrastructure.SqlServer.SqlServerCloudStorageReconciler(
                    provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>()),
                provider.GetService<TimeProvider>() ?? TimeProvider.System, TimeSpan.FromSeconds(seconds),
                provider.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()?.CreateLogger("PocketVault.Web.CloudStorage"));
        });
        services.AddSingleton<PocketVault.Web.Application.Beta.IBetaAccessGate>(provider => new PocketVault.Web.Application.Beta.BetaAccessGate(
            provider.GetRequiredService<PocketVault.Web.Application.Beta.IBetaAccessStore>(), provider.GetService<TimeProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<PocketVault.Web.Application.Beta.BetaAccessGate>>()));
        services.AddSingleton<IEncryptedVaultRecordStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerEncryptedVaultRecordStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddHostedService<PocketVault.Web.Infrastructure.Vault.VaultChangeRetentionService>();
        services.AddHostedService<PocketVault.Web.Infrastructure.Vault.IdempotencyRetentionService>();
        // ADR-0111: identidades externas (a secção PocketVault:ExternalLogin é ligada no Program). O HttpClient é privado de cada
        // fornecedor (não entra no contentor): sem redirecionamentos automáticos e com tempos limite curtos.
        services.AddSingleton<PocketVault.Web.Application.ExternalLogin.IExternalIdentityStore>(provider =>
            new PocketVault.Web.Infrastructure.SqlServer.SqlServerExternalIdentityStore(
                provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<PocketVault.Web.Application.ExternalLogin.IExternalIdentityProvider>(provider =>
            new PocketVault.Web.Infrastructure.ExternalLogin.GoogleExternalIdentityProvider(NewProviderClient(),
                provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<PocketVault.Web.Application.ExternalLogin.ExternalLoginOptions>>(),
                provider.GetService<TimeProvider>() ?? TimeProvider.System,
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PocketVault.Web.Infrastructure.ExternalLogin.GoogleExternalIdentityProvider>>()));
        services.AddSingleton<PocketVault.Web.Application.Security.IPwnedRangeRelay>(_ => new PocketVault.Web.Infrastructure.Security.PwnedRangeRelay(NewProviderClient()));
        services.AddSingleton<ICloudQuotaReservationStore, PocketVault.Web.Infrastructure.SqlServer.SqlServerCloudQuotaReservationStore>();
        services.AddSingleton<IDocumentUploadCoordinator>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerDocumentUploadCoordinator(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>()));
        services.AddSingleton<IVaultHeaderStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerVaultHeaderStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<IIdempotencyStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerIdempotencyStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<IDocumentContentsStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerDocumentContentsStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<IAccountDeletionStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerAccountDeletionStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString,
            provider.GetRequiredService<PocketVault.Web.Infrastructure.Email.SqlServerEmailOutbox>(), 0,
            provider.GetService<Microsoft.Extensions.Logging.ILogger<PocketVault.Web.Infrastructure.SqlServer.SqlServerAccountDeletionStore>>()));
        services.AddSingleton<IDocumentContentPurgeStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerDocumentContentPurgeStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString));
        services.AddSingleton<ITotpStore>(provider => new PocketVault.Web.Infrastructure.SqlServer.SqlServerTotpStore(
            provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString, initialVaultId));
        services.AddSingleton<IAdminTotpSecretProtector, DpapiTotpSecretProtector>();
        services.AddSingleton<ITotpSecretProtector>(provider => new DataProtectionTotpSecretProtector(
            provider.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(),
            provider.GetRequiredService<IAdminTotpSecretProtector>()));
        services.AddSingleton<ITotpQrRenderer, QrCoderTotpQrRenderer>();
        services.AddSingleton<IEncryptedVaultSnapshotReader>(provider =>
        {
        if (readsFromStore)
                return new PocketVault.Web.Infrastructure.SqlServer.SqlServerEncryptedVaultSnapshotReader(
                    provider.GetRequiredService<PocketVault.Web.Infrastructure.SqlServer.SqlServerConnectionProvider>().ConnectionString);
            return EncryptedVaultReplicaPath.TryResolve(replicaPath, out var path)
                ? new FileEncryptedVaultSnapshotReader(path)
                : new UnavailableEncryptedVaultSnapshotReader();
        });

        // Built here, and not by a factory, so that a folder inside the site is refused when the host starts and not
        // by the first upload, months from now.
        IVaultDocumentContentStore documents;
        if (string.IsNullOrWhiteSpace(documentsPath)) documents = new UnavailableDocumentContentStore();
        else
        {
            DiskDocumentContentStore.RequireOutside(documentsPath, AppContext.BaseDirectory);
            documents = new DiskDocumentContentStore(documentsPath);
        }
        services.AddSingleton(documents);
        return services;
    }
}
