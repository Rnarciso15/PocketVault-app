// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Auth.Onboarding;

namespace PocketVault.UnitTests;

public sealed class AcademicOnboardingTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-14T12:00:00Z");

    [Fact]
    public void ActivationRequiresMfaAndCurrentEmailProofAndNothingElse()
    {
        var state = AcademicOnboarding.Start(Guid.NewGuid());
        Assert.False(state.CanActivate);
        Assert.False(state.ConfirmMfa().CanActivate);
        Assert.False(state.ConfirmEmail().CanActivate);
        Assert.True(state.ConfirmMfa().ConfirmEmail().CanActivate);
    }

    [Fact]
    public void ActivationWithoutProofsIsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => AcademicOnboarding.Start(Guid.NewGuid()).Activate(Now));
        Assert.Throws<InvalidOperationException>(() => AcademicOnboarding.Start(Guid.NewGuid()).ConfirmMfa().Activate(Now));
    }

    [Fact]
    public void RepeatedProofsAndActivationAreIdempotent()
    {
        var state = AcademicOnboarding.Start(Guid.NewGuid()).ConfirmMfa().ConfirmEmail().Activate(Now);
        Assert.Same(state, state.ConfirmMfa());
        Assert.Same(state, state.ConfirmEmail());
        Assert.Same(state, state.Activate(Now.AddHours(1)));
        Assert.Equal(Now, state.ActivatedUtc);
    }

    [Fact]
    public void RestoreRejectsInconsistentPersistentState()
    {
        var snapshot = AcademicOnboarding.Start(Guid.NewGuid()).Snapshot();
        Assert.Throws<ArgumentException>(() => AcademicOnboarding.Restore(snapshot with { ActivatedUtc = Now }));
        Assert.Throws<ArgumentException>(() => AcademicOnboarding.Restore(snapshot with { ActivatedUtc = Now, MfaConfirmed = true }));
        Assert.Throws<ArgumentException>(() => AcademicOnboarding.Start(Guid.Empty));
    }
}