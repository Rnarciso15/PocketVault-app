// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Onboarding;

/// <summary>O que aconteceu ao assistente inicial neste dispositivo.</summary>
public enum OnboardingOutcome
{
    /// <summary>Ainda não foi apresentado (ou o estado local não existe / não se lê).</summary>
    Pending = 0,
    Completed = 1,
    Skipped = 2,
}

/// <summary>
/// Estado local, por dispositivo, do assistente inicial. Nada sensível e nada do cofre: só «concluído/saltado».
/// Falhas de leitura contam como «Pendente»; falhas de escrita nunca impedem o uso da aplicação.
/// </summary>
public interface IOnboardingStateStore
{
    OnboardingOutcome Load();
    void Save(OnboardingOutcome outcome);
}
