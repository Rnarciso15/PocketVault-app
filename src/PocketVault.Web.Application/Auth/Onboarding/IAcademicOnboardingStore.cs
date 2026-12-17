// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth.Onboarding;

public sealed record StoredAcademicOnboarding(AcademicOnboarding State, long Revision);

/// <summary>Persistência com compare-and-swap; uma revisão antiga nunca substitui provas mais recentes.</summary>
public interface IAcademicOnboardingStore
{
    Task<StoredAcademicOnboarding?> ReadAsync(Guid accountId, CancellationToken cancellationToken);
    Task<bool> CreateAsync(AcademicOnboarding state, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(AcademicOnboarding state, long expectedRevision, CancellationToken cancellationToken);
}