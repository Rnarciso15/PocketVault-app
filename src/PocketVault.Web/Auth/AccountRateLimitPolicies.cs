// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace PocketVault.Web.Auth;

internal static class AccountRateLimitPolicies
{
    public const string VaultReadsPolicy = "vault-reads";
    public const string PasswordResetRequestPolicy = "password-reset-request";
    public const string PasswordResetCompletePolicy = "password-reset-complete";
    public const string AccountDeletionPolicy = "account-deletion";
    public const string ProfilePhotoWritesPolicy = "profile-photo-writes";
    // Partilha direta (ADR-0100): um limite por operação, por conta e origem, para que uma operação barata (recusar) nunca esgote
    // a quota de outra sensível (criar, registar identidade) e cada uma possa ser testada e ajustada isoladamente.
    /// <summary>Criação de partilhas: 30 por 10 minutos.</summary>
    public const string SharingCreatePolicy = "sharing-create";
    /// <summary>Registo e rotação da identidade criptográfica: 10 por hora.</summary>
    public const string SharingIdentityPolicy = "sharing-identity";
    /// <summary>Aceitar ou recusar partilhas recebidas: 60 por 10 minutos.</summary>
    public const string SharingRespondPolicy = "sharing-respond";
    /// <summary>Revogar partilhas enviadas: 60 por 10 minutos.</summary>
    public const string SharingRevokePolicy = "sharing-revoke";
    /// <summary>Consulta de identidades de outras contas: 20 por minuto por conta e origem (trava a enumeração).</summary>
    public const string SharingLookupsPolicy = "sharing-lookups";
    /// <summary>Avatar de família (ADR-0086, adenda de 2026-11-24): 5 envios/remoções por 10 minutos por conta e origem.</summary>
    public const string FamilyAvatarWritesPolicy = "family-avatar-writes";
    /// <summary>Leitura do avatar pelo titular: 120 pedidos por minuto por conta e origem (uma lista de 5 membros recarregada com folga).</summary>
    public const string FamilyAvatarReadsPolicy = "family-avatar-reads";
    /// <summary>Nome do perfil da conta (completar o nome): 10 alterações por 10 minutos por conta e origem.</summary>
    public const string AccountProfileNameWritesPolicy = "account-profile-name-writes";
    /// <summary>Revalidação da ativação do Desktop (ADR-0062, adenda de 2026-11-17): 30 pedidos/min por conta e origem.</summary>
    /// <summary>Envio público de feedback/suporte (registada em <c>AddFeedbackRateLimits</c>); aqui só ganha o teto global.</summary>
    public const string FeedbackSubmitPolicy = "feedback-submit";
    /// <summary>Relé de verificação de passwords expostas (ADR-0113): 30 pedidos por minuto por conta e origem (verificar um cofre inteiro é raro e explícito).</summary>
    public const string PwnedRangePolicy = "pwned-range";
    public const string DesktopProfileReadsPolicy = "desktop-profile-reads";

    /// <summary>
    /// Dois níveis. Por origem (IP; IPv6 por /64) e por conta+origem decidem quem é limitado. O limiter global é só o
    /// último recurso contra uma inundação distribuída e fica muito acima dos limites por origem (valores em
    /// <see cref="AccountRateLimitSettings"/>): com 20/min globais, uma só origem esgotava o balde de todos os clientes.
    /// </summary>
    public static void AddAccountRateLimits(this RateLimiterOptions options, AccountRateLimitSettings settings)
    {
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
            var (key, limit, window) = policy switch
            {
                "auth" => ("service:auth", settings.AuthGlobalPerMinute, TimeSpan.FromMinutes(1)),
                EncryptedVaultRecordEndpoints.WritesRateLimiterPolicy => ("service:writes", settings.VaultWritesGlobalPerMinute, TimeSpan.FromMinutes(1)),
                VaultReadsPolicy => ("service:reads", settings.VaultReadsGlobalPerMinute, TimeSpan.FromMinutes(1)),
                PasswordResetRequestPolicy => ("service:password-reset-request", settings.PasswordResetRequestGlobalPerHour, TimeSpan.FromHours(1)),
                PasswordResetCompletePolicy => ("service:password-reset-complete", settings.PasswordResetCompleteGlobalPerHour, TimeSpan.FromHours(1)),
                ProfilePhotoWritesPolicy => ("service:profile-photo-writes", settings.VaultWritesGlobalPerMinute, TimeSpan.FromMinutes(1)),
                SharingCreatePolicy or SharingIdentityPolicy or SharingRespondPolicy or SharingRevokePolicy => ("service:sharing-writes", settings.VaultWritesGlobalPerMinute, TimeSpan.FromMinutes(1)),
                SharingLookupsPolicy => ("service:sharing-lookups", settings.VaultReadsGlobalPerMinute, TimeSpan.FromMinutes(1)),
                FamilyAvatarWritesPolicy => ("service:family-avatar-writes", settings.VaultWritesGlobalPerMinute, TimeSpan.FromMinutes(1)),
                FamilyAvatarReadsPolicy => ("service:family-avatar-reads", settings.VaultReadsGlobalPerMinute, TimeSpan.FromMinutes(1)),
                FeedbackSubmitPolicy => ("service:feedback-submit", settings.FeedbackSubmitGlobalPerHour, TimeSpan.FromHours(1)),
                AccountProfileNameWritesPolicy => ("service:account-profile-name-writes", settings.VaultWritesGlobalPerMinute, TimeSpan.FromMinutes(1)),
                PwnedRangePolicy => ("service:pwned-range", 600, TimeSpan.FromMinutes(1)),
                _ => (string.Empty, 0, TimeSpan.Zero)
            };
            return limit == 0
                ? RateLimitPartition.GetNoLimiter("service:unlimited")
                : RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit,
                    Window = window,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });

        options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
            "auth:origin:" + ClientOrigin.Key(context), _ => CreateOptions(AccountRateLimitSettings.AuthenticationPerOrigin)));
        options.AddPolicy(PasswordResetRequestPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "password-reset-request:origin:" + ClientOrigin.Key(context),
            _ => CreateOptions(AccountRateLimitSettings.PasswordResetRequestPerOriginPerHour, TimeSpan.FromHours(1))));
        options.AddPolicy(PasswordResetCompletePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "password-reset-complete:origin:" + ClientOrigin.Key(context),
            _ => CreateOptions(AccountRateLimitSettings.PasswordResetCompletePerOriginPerHour, TimeSpan.FromHours(1))));
        options.AddPolicy(AccountDeletionPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "account-deletion:" + AccountAndOrigin(context),
            _ => CreateOptions(AccountRateLimitSettings.AccountDeletionPerAccountAndOriginPer10Minutes, TimeSpan.FromMinutes(10))));
        options.AddPolicy(EncryptedVaultRecordEndpoints.WritesRateLimiterPolicy, context =>
            RateLimitPartition.GetFixedWindowLimiter(
                (context.Items[WebAuthKeys.ValidatedExtensionEntryWriter] is true ? "write:extension:" : "write:") + AccountAndOrigin(context),
                _ => CreateOptions(AccountRateLimitSettings.VaultPerAccountAndOrigin)));
        options.AddPolicy(VaultReadsPolicy, context =>
            RateLimitPartition.GetFixedWindowLimiter("read:" + AccountAndOrigin(context), _ => CreateOptions(AccountRateLimitSettings.VaultPerAccountAndOrigin)));
        options.AddPolicy(DesktopProfileReadsPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "desktop-profile:" + AccountAndOrigin(context), _ => CreateOptions(30)));
        options.AddPolicy(ProfilePhotoWritesPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "profile-photo:" + AccountAndOrigin(context), _ => CreateOptions(10, TimeSpan.FromMinutes(10))));
        options.AddPolicy(SharingCreatePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "sharing-create:" + AccountAndOrigin(context), _ => CreateOptions(SharingRateLimits.CreatePer10Minutes, TimeSpan.FromMinutes(10))));
        options.AddPolicy(SharingIdentityPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "sharing-identity:" + AccountAndOrigin(context), _ => CreateOptions(SharingRateLimits.IdentityPerHour, TimeSpan.FromHours(1))));
        options.AddPolicy(SharingRespondPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "sharing-respond:" + AccountAndOrigin(context), _ => CreateOptions(SharingRateLimits.RespondPer10Minutes, TimeSpan.FromMinutes(10))));
        options.AddPolicy(SharingRevokePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "sharing-revoke:" + AccountAndOrigin(context), _ => CreateOptions(SharingRateLimits.RevokePer10Minutes, TimeSpan.FromMinutes(10))));
        options.AddPolicy(SharingLookupsPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "sharing-lookup:" + AccountAndOrigin(context), _ => CreateOptions(SharingRateLimits.LookupPerMinute)));
        options.AddPolicy(FamilyAvatarWritesPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "family-avatar-write:" + AccountAndOrigin(context), _ => CreateOptions(5, TimeSpan.FromMinutes(10))));
        options.AddPolicy(FamilyAvatarReadsPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "family-avatar-read:" + AccountAndOrigin(context), _ => CreateOptions(120)));
        options.AddPolicy(PwnedRangePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "pwned-range:" + AccountAndOrigin(context), _ => CreateOptions(30)));
        options.AddPolicy(AccountProfileNameWritesPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
            "profile-name:" + AccountAndOrigin(context), _ => CreateOptions(10, TimeSpan.FromMinutes(10))));
    }

    private static FixedWindowRateLimiterOptions CreateOptions(int limit, TimeSpan? window = null) => new()
    {
        PermitLimit = limit,
        Window = window ?? TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true
    };

    private static string AccountAndOrigin(HttpContext context)
    {
        var accountId = context.Items[WebAuthKeys.AuthenticatedAccountId] as Guid?
            ?? context.Items[WebAuthKeys.ValidatedExtensionAccountId] as Guid?;
        return accountId is { } account
            ? $"{account:D}:{ClientOrigin.Key(context)}"
            : $"anonymous:{ClientOrigin.Key(context)}";
    }
}

/// <summary>Limites da partilha entre contas (ADR-0100), por conta e origem; públicos para os testes verificarem o que a API promete.</summary>
internal static class SharingRateLimits
{
    public const int CreatePer10Minutes = 30;
    public const int IdentityPerHour = 10;
    public const int RespondPer10Minutes = 60;
    public const int RevokePer10Minutes = 60;
    public const int LookupPerMinute = 20;
}
