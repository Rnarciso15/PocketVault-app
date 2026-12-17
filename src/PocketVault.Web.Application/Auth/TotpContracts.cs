// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

/// <summary>Who is allowed to start or finish registering an authenticator.</summary>
public abstract record EnrollmentAuthority
{
    /// <summary>The bootstrap secret was presented (the caller has already checked it, in fixed time).</summary>
    public sealed record Bootstrap : EnrollmentAuthority;

    /// <summary>An authenticated session for this account.</summary>
    public sealed record Session(Guid AccountId, string SessionToken) : EnrollmentAuthority;
    /// <summary>Inscrição pendente identificada pelo ID opaco, antes de existir sessão.</summary>
    public sealed record Registration(Guid RegistrationId) : EnrollmentAuthority;

}

public enum TotpAttemptOutcome { Signed, WrongCode, Replay, Locked, LockedNow, NotEnrolled }

public sealed record TotpAttempt(TotpAttemptOutcome Outcome, Guid? AccountId);

/// <summary>Os limites do TOTP da conta (ADR-0033), num só sítio para o serviço, a base e a resposta HTTP dizerem o mesmo.</summary>
public static class TotpPolicy
{
    public static readonly TimeSpan EnrollmentLifetime = TimeSpan.FromMinutes(10);
    public const int MaximumFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);
}

/// <summary>A credencial TOTP da conta e o contador de tentativas. A verificação do código é de quem chama.</summary>
public interface ITotpStore
{
    Task<bool> CanBeginAsync(EnrollmentAuthority authority, CancellationToken cancellationToken);
    Task<Guid> CreateEnrollmentAsync(Guid? accountId, byte[] protectedSecret, CancellationToken cancellationToken);
    Task<byte[]?> FindEnrollmentSecretAsync(Guid enrollmentId, EnrollmentAuthority authority, CancellationToken cancellationToken);
    Task<(string Token, AuthSession Session)?> ConfirmEnrollmentAsync(Guid enrollmentId, EnrollmentAuthority authority,
        long acceptedStep, CancellationToken cancellationToken);
    Task<Guid> CreateRegistrationEnrollmentAsync(Guid registrationId, byte[] protectedSecret, CancellationToken cancellationToken);
    Task<byte[]?> FindRegistrationEnrollmentSecretAsync(Guid registrationId, Guid enrollmentId, CancellationToken cancellationToken);
    Task<TotpAttempt> AttemptAccountLoginAsync(Guid accountId, Func<byte[], long?> findStep, CancellationToken cancellationToken);
    /// <summary>
    /// Rota legada anónima (<c>/api/auth/legacy/login/totp</c>): o Owner SEM password do cofre inicial. É a única tentativa que
    /// escolhe a conta pelo cofre inicial, porque uma conta legada não tem outro fator; nunca alcança contas com password.
    /// </summary>
    Task<TotpAttempt> AttemptLegacyLoginAsync(Func<byte[], long?> findStep, CancellationToken cancellationToken);
    /// <summary>Conta ativa já provada por sessão Web viva (com ou sem password): o contador é o desta conta e de mais nenhuma.</summary>
    Task<TotpAttempt> AttemptSessionAccountLoginAsync(Guid accountId, Func<byte[], long?> findStep, CancellationToken cancellationToken);
}

/// <summary>Protege o segredo TOTP em repouso. Nunca o devolve em claro fora da memória de quem chama.</summary>
public interface ITotpSecretProtector
{
    byte[] Protect(ReadOnlySpan<byte> secret);
    byte[]? Unprotect(byte[] protectedSecret);
}

/// <summary>Protetor separado para TOTP administrativo legado, provisionado por operação local Windows.</summary>
public interface IAdminTotpSecretProtector : ITotpSecretProtector { }

/// <summary>Desenha o código QR do registo do autenticador, linha a linha, com `1` e `0`.</summary>
public interface ITotpQrRenderer
{
    string[] Rows(string text);
}
