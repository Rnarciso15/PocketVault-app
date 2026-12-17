// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth.Onboarding;

public sealed record AcademicOnboardingSnapshot(Guid AccountId, bool MfaConfirmed, bool EmailConfirmed, DateTimeOffset? ActivatedUtc);

/// <summary>
/// Transições do onboarding da conta (2026-12-02: gratuito, sem plano nem pagamento). A conta ativa quando o segundo fator e o
/// email estão provados. As provas são aplicadas apenas por serviços do servidor depois da sua validação; esta política não
/// autentica pedidos nem concede direitos por si só.
/// </summary>
public sealed class AcademicOnboarding
{
    private readonly AcademicOnboardingSnapshot _state;
    private AcademicOnboarding(AcademicOnboardingSnapshot state) => _state = state;

    public Guid AccountId => _state.AccountId;
    public bool CanActivate => _state.MfaConfirmed && _state.EmailConfirmed;
    public DateTimeOffset? ActivatedUtc => _state.ActivatedUtc;

    public static AcademicOnboarding Start(Guid accountId) => Restore(new(accountId, false, false, null));

    public static AcademicOnboarding Restore(AcademicOnboardingSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.AccountId == Guid.Empty || state.ActivatedUtc.HasValue && (!state.MfaConfirmed || !state.EmailConfirmed))
            throw new ArgumentException("O estado do onboarding é inválido.", nameof(state));
        return new(state);
    }

    public AcademicOnboardingSnapshot Snapshot() => _state;
    public AcademicOnboarding ConfirmMfa() => _state.MfaConfirmed ? this : new(_state with { MfaConfirmed = true });
    public AcademicOnboarding ConfirmEmail() => _state.EmailConfirmed ? this : new(_state with { EmailConfirmed = true });

    public AcademicOnboarding Activate(DateTimeOffset now)
    {
        if (!CanActivate) throw new InvalidOperationException("Faltam provas para ativar a conta.");
        return ActivatedUtc.HasValue ? this : new(_state with { ActivatedUtc = now });
    }
}