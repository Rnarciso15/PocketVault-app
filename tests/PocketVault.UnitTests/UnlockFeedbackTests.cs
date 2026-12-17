// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>
/// O ecrã bloqueado do redesign mostra cada problema junto do campo a que pertence. Estes testes
/// fixam onde vai cada mensagem; o que acontece à password e à sessão é o que já estava coberto.
/// </summary>
public sealed class UnlockFeedbackTests
{
    [Fact]
    public async Task AMissingPasswordIsShownAtThePasswordField()
    {
        await using var fixture = new PresentationFixture();
        var outcome = await fixture.Shell.UnlockOrCreateAsync("", "");

        Assert.Equal(UnlockOutcome.MissingPassword, outcome);
        Assert.Equal("Introduz a palavra-passe principal.", fixture.Shell.UnlockError);
        Assert.True(fixture.Shell.HasUnlockError);
        Assert.False(fixture.Shell.HasConfirmationError);
    }

    [Fact]
    public async Task ADifferentConfirmationIsShownAtTheConfirmationOnly()
    {
        await using var fixture = new PresentationFixture();
        Assert.True(fixture.Shell.IsCreatingVault, "A fixture devia arrancar sem cofre.");

        var outcome = await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-other");

        Assert.Equal(UnlockOutcome.ConfirmationMismatch, outcome);
        Assert.Equal("As palavras-passe não coincidem.", fixture.Shell.ConfirmationError);
        Assert.False(fixture.Shell.HasUnlockError);
        Assert.True(fixture.Shell.IsLocked);
    }

    [Fact]
    public async Task ARefusedPasswordSaysSoUntilThePersonTypesAgain()
    {
        await using var fixture = new PresentationFixture();
        fixture.Vault.RejectOpen = true;

        var outcome = await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        Assert.Equal(UnlockOutcome.Rejected, outcome);
        Assert.True(fixture.Shell.IsLocked);
        Assert.Equal("Não foi possível desbloquear. Confirma a palavra-passe e tenta outra vez.", fixture.Shell.UnlockError);
        Assert.DoesNotContain("synthetic", fixture.Shell.UnlockError);

        fixture.Shell.ClearUnlockFeedback();
        Assert.False(fixture.Shell.HasUnlockError);
    }

    [Fact]
    public async Task AnUnexpectedUnlockFailureShowsSanitizedFeedback()
    {
        await using var fixture = new PresentationFixture();
        fixture.Vault.OpenError = new NotSupportedException("synthetic exception details");

        var outcome = await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        Assert.Equal(UnlockOutcome.Rejected, outcome);
        Assert.True(fixture.Shell.IsLocked);
        Assert.Equal("Ocorreu um erro inesperado ao desbloquear. O cofre continua bloqueado; tenta novamente.", fixture.Shell.UnlockError);
        Assert.DoesNotContain("synthetic exception details", fixture.Shell.UnlockError);
    }

    [Fact]
    public async Task TheCodeCannotBeSubmittedBeforeSixDigits()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        Assert.Equal(UnlockOutcome.AwaitingSecondFactor, await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only"));

        fixture.Shell.SecondFactorCode = "482";
        Assert.False(fixture.Shell.SubmitSecondFactorCommand.CanExecute(null));
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        Assert.Equal(0, fixture.Totp.Verifications);

        fixture.Shell.SecondFactorCode = "482913";
        Assert.True(fixture.Shell.SubmitSecondFactorCommand.CanExecute(null));
    }

    [Fact]
    public async Task TypingAgainAfterAWrongCodeRemovesTheError()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.UnlockAsync();

        fixture.Shell.SecondFactorCode = "000000";
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        Assert.True(fixture.Shell.HasSecondFactorError);
        Assert.Equal("", fixture.Shell.SecondFactorCode);

        fixture.Shell.SecondFactorCode = "1";
        Assert.False(fixture.Shell.HasSecondFactorError);
        Assert.True(fixture.Shell.IsAwaitingSecondFactor);
    }
}
