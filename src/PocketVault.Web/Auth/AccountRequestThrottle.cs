// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;

namespace PocketVault.Web.Auth;

/// <summary>
/// Limite por identificador (email normalizado ou conta) para pedidos que enfileiram email, independente da origem: uma
/// botnet com muitos IPs não consegue encher a fila de email contra uma só vítima. O identificador nunca é guardado em
/// claro: a chave de partição é um HMAC-SHA256 com chave aleatória do processo (não reversível por dicionário, não
/// sobrevive a reinícios; o limite é por processo, adequado a uma instância única e conservador em várias).
/// O chamador responde SEMPRE da mesma forma (202), tenha ou não sido descartado, para não criar oráculo.
/// </summary>
internal sealed class AccountRequestThrottle : IDisposable
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly PartitionedRateLimiter<string> _limiter;

    public AccountRequestThrottle(AccountRateLimitSettings settings)
    {
        _limiter = PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(key, _ =>
            new FixedWindowRateLimiterOptions
            {
                PermitLimit = key.StartsWith("reset:", StringComparison.Ordinal)
                    ? settings.PasswordResetRequestPerEmailPerHour
                    : settings.VerificationResendPerAccountPerHour,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    }

    /// <summary>Devolve <c>false</c> quando o endereço já esgotou os pedidos da hora; o pedido deve ser descartado em silêncio.</summary>
    public bool TryAcquirePasswordReset(string emailNormalized) => TryAcquire("reset:", emailNormalized);

    public bool TryAcquireVerificationResend(Guid accountId) => TryAcquire("resend:", accountId.ToString("N"));

    private bool TryAcquire(string purpose, string identifier)
    {
        var digest = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(identifier));
        using var lease = _limiter.AttemptAcquire(purpose + Convert.ToHexString(digest.AsSpan(0, 16)));
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
