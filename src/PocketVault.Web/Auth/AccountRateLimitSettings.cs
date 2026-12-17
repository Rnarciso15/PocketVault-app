// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;

namespace PocketVault.Web.Auth;

/// <summary>
/// Limites de pedidos das rotas de conta. Os limites POR ORIGEM e POR CONTA são constantes de segurança; os tetos globais
/// são o último recurso (protegem a base e o SMTP de uma inundação distribuída) e ficam muito acima dos anteriores, para
/// que uma só origem nunca esgote o balde de todos. Os tetos e os limites por identificador podem ser ajustados por
/// configuração (<c>PocketVault:RateLimits:*</c>), com validação estrita: um valor inválido impede o arranque.
/// </summary>
internal sealed record AccountRateLimitSettings
{
    public const string SectionName = "PocketVault:RateLimits";

    public const int AuthenticationPerOrigin = 20;
    public const int VaultPerAccountAndOrigin = 30;
    public const int PasswordResetRequestPerOriginPerHour = 5;
    public const int PasswordResetCompletePerOriginPerHour = 10;
    public const int AccountDeletionPerAccountAndOriginPer10Minutes = 5;
    /// <summary>Envio do formulário de feedback/suporte: 5 por 10 minutos por origem (ver <c>AddFeedbackRateLimits</c>).</summary>
    public const int FeedbackSubmitPerOriginPer10Minutes = 5;
    private const int Maximum = 10_000_000;

    public int AuthGlobalPerMinute { get; init; } = 1200;
    public int VaultWritesGlobalPerMinute { get; init; } = 6000;
    public int VaultReadsGlobalPerMinute { get; init; } = 6000;
    public int PasswordResetRequestGlobalPerHour { get; init; } = 3000;
    public int PasswordResetCompleteGlobalPerHour { get; init; } = 3000;
    /// <summary>
    /// Teto global dos envios de feedback e suporte (partilham a política <c>feedback-submit</c>): último recurso contra muitas origens a
    /// encher a caixa de suporte e o outbox. Muito acima do limite por origem; excedido, o pedido recebe 429 neutro.
    /// </summary>
    public int FeedbackSubmitGlobalPerHour { get; init; } = 600;
    /// <summary>Pedidos de reposição aceites por endereço de email (qualquer origem) e hora; os restantes são descartados em silêncio.</summary>
    public int PasswordResetRequestPerEmailPerHour { get; init; } = 3;
    public int VerificationResendPerAccountPerHour { get; init; } = 3;

    public static AccountRateLimitSettings FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var defaults = new AccountRateLimitSettings();
        return new AccountRateLimitSettings
        {
            AuthGlobalPerMinute = Read(section, nameof(AuthGlobalPerMinute), defaults.AuthGlobalPerMinute, AuthenticationPerOrigin),
            VaultWritesGlobalPerMinute = Read(section, nameof(VaultWritesGlobalPerMinute), defaults.VaultWritesGlobalPerMinute, VaultPerAccountAndOrigin),
            VaultReadsGlobalPerMinute = Read(section, nameof(VaultReadsGlobalPerMinute), defaults.VaultReadsGlobalPerMinute, VaultPerAccountAndOrigin),
            PasswordResetRequestGlobalPerHour = Read(section, nameof(PasswordResetRequestGlobalPerHour), defaults.PasswordResetRequestGlobalPerHour, PasswordResetRequestPerOriginPerHour),
            PasswordResetCompleteGlobalPerHour = Read(section, nameof(PasswordResetCompleteGlobalPerHour), defaults.PasswordResetCompleteGlobalPerHour, PasswordResetCompletePerOriginPerHour),
            FeedbackSubmitGlobalPerHour = Read(section, nameof(FeedbackSubmitGlobalPerHour), defaults.FeedbackSubmitGlobalPerHour, FeedbackSubmitPerOriginPer10Minutes),
            PasswordResetRequestPerEmailPerHour = Read(section, nameof(PasswordResetRequestPerEmailPerHour), defaults.PasswordResetRequestPerEmailPerHour, 1, 100),
            VerificationResendPerAccountPerHour = Read(section, nameof(VerificationResendPerAccountPerHour), defaults.VerificationResendPerAccountPerHour, 1, 100)
        };
    }

    // O mínimo dos tetos globais é o limite por origem correspondente: um teto abaixo dele reintroduziria o defeito em que
    // uma só origem consome o limite de todas. As mensagens não incluem o valor lido.
    private static int Read(IConfigurationSection section, string name, int fallback, int minimum, int maximum = Maximum)
    {
        var text = section[name];
        if (text is null) return fallback;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < minimum || value > maximum)
            throw new InvalidOperationException($"The rate limit setting {SectionName}:{name} must be an integer between {minimum} and {maximum}.");
        return value;
    }
}
