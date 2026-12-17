// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// A porta do segundo fator no desbloqueio. Controlo da aplicação, não proteção do cofre:
/// ver ADR-0011.
/// </summary>
public sealed class ShellSecondFactorTests
{
    [Fact]
    public async Task PasswordRelockKeepsTheSecondFactorTrust()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Shell.SecondFactorCode = "123456";
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        await fixture.Shell.LockAsync();
        Assert.Equal(UnlockOutcome.MissingPassword, await fixture.Shell.UnlockOrCreateAsync("", ""));
        Assert.Equal(UnlockOutcome.Unlocked, await fixture.Shell.UnlockOrCreateAsync("synthetic-only", ""));
        Assert.Equal(1, fixture.Totp.Verifications);
        Assert.True(fixture.Shell.IsUnlocked);
    }

    [Fact]
    public async Task LockWhileAwaitingCodeClearsThePendingGate()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Shell.SecondFactorCode = "123456";
        await fixture.Shell.LockAsync();
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Equal("", fixture.Shell.SecondFactorCode);
        Assert.False(fixture.Totp.Trusted);
    }
    [Fact]
    public async Task WithoutEnrolmentTheVaultOpensExactlyAsBefore()
    {
        await using var fixture = new PresentationFixture();

        var outcome = await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        Assert.Equal(UnlockOutcome.Unlocked, outcome);
        Assert.True(fixture.Shell.IsUnlocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Equal(0, fixture.Totp.Verifications);
    }

    [Fact]
    public async Task TheRightPasswordAloneDoesNotRevealTheVault()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;

        var outcome = await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        // A sessão existe, mas o cofre não é revelado: é essa a diferença entre um segundo
        // passo e um enfeite.
        Assert.Equal(UnlockOutcome.AwaitingSecondFactor, outcome);
        Assert.True(fixture.Shell.IsAwaitingSecondFactor);
        Assert.False(fixture.Shell.IsUnlocked);
    }

    [Fact]
    public async Task TheCodeOpensTheVaultAndLandsOnTheUsualPage()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        fixture.Shell.SecondFactorCode = "123456";
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();

        Assert.True(fixture.Shell.IsUnlocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Equal("Acesso rápido", fixture.Shell.Section);
        // O código não fica em memória depois de servir.
        Assert.Equal("", fixture.Shell.SecondFactorCode);
    }

    [Fact]
    public async Task AValidCodeIsNotTreatedAsARejectedPasswordWhenOptionalServerSetupFails()
    {
        await using var fixture = new PresentationFixture(serverEndpoints: new FailingServerEndpointStore());
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();

        Assert.True(fixture.Shell.IsUnlocked);
        Assert.False(fixture.Shell.IsLocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Equal(1, fixture.Totp.Verifications);
        Assert.DoesNotContain("palavra-passe", fixture.Shell.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DuplicateCodeSubmissionsCompleteTheAuthenticatedSessionOnlyOnce()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Totp.VerificationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Totp.VerificationRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;

        var first = fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        await fixture.Totp.VerificationStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        fixture.Totp.VerificationRelease.TrySetResult();
        await first;

        Assert.Equal(1, fixture.Totp.Verifications);
        Assert.True(fixture.Shell.IsUnlocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
    }

    [Fact]
    public async Task ManualLockDuringCodeVerificationCannotRestoreTheRevokedSession()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Totp.VerificationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Totp.VerificationRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;

        var verification = fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        await fixture.Totp.VerificationStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var session = fixture.Sessions.Current!;
        var revoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = session.CancellationToken.Register(() => revoked.TrySetResult());
        var locking = fixture.Shell.LockAsync();
        await revoked.Task.WaitAsync(TimeSpan.FromSeconds(3));
        fixture.Totp.VerificationRelease.TrySetResult();
        await Task.WhenAll(locking, verification).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(fixture.Shell.IsLocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Null(fixture.Sessions.Current);
        Assert.False(fixture.Totp.Trusted);
    }

    [Fact]
    public async Task CancellingDuringCodeVerificationCannotRestoreTheRevokedSession()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Totp.VerificationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Totp.VerificationRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;

        var verification = fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        await fixture.Totp.VerificationStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var session = fixture.Sessions.Current!;
        var revoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = session.CancellationToken.Register(() => revoked.TrySetResult());
        var cancelling = fixture.Shell.CancelSecondFactorCommand.ExecuteAsync();
        await revoked.Task.WaitAsync(TimeSpan.FromSeconds(3));
        fixture.Totp.VerificationRelease.TrySetResult();
        await Task.WhenAll(cancelling, verification).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(fixture.Shell.IsLocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Null(fixture.Sessions.Current);
        Assert.False(fixture.Totp.Trusted);
    }

    [Fact]
    public async Task DisposingShellDuringCodeVerificationDrainsTheOperationWithoutDeadlock()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Totp.VerificationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Totp.VerificationRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;

        var verification = fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();
        await fixture.Totp.VerificationStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var session = fixture.Sessions.Current!;
        var revoked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = session.CancellationToken.Register(() => revoked.TrySetResult());
        var shutdown = fixture.DisposeShellAsync();
        await revoked.Task.WaitAsync(TimeSpan.FromSeconds(3));
        fixture.Totp.VerificationRelease.TrySetResult();

        await Task.WhenAll(shutdown, verification).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(fixture.Totp.Trusted);
        await fixture.DisposeAsync();
    }

    [Fact]
    public async Task ACommunicationFailureDuringCodeVerificationLeavesTheVaultLockedWithSafeFeedback()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        fixture.Totp.VerificationFailure = new IOException("synthetic verification transport failure");
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Shell.SecondFactorCode = fixture.Totp.ExpectedCode;

        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();

        Assert.True(fixture.Shell.IsLocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Equal("Não foi possível verificar o código.", fixture.Shell.UnlockError);
        Assert.DoesNotContain(fixture.Totp.ExpectedCode, fixture.Shell.UnlockError);
    }

    [Fact]
    public async Task AWrongCodeSaysSoAndKeepsTheVaultShut()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        fixture.Shell.SecondFactorCode = "000000";
        await fixture.Shell.SubmitSecondFactorCommand.ExecuteAsync();

        Assert.False(fixture.Shell.IsUnlocked);
        Assert.True(fixture.Shell.HasSecondFactorError);
        Assert.DoesNotContain("123456", fixture.Shell.SecondFactorError);
        // Enganar-se a escrever seis dígitos não obriga a repetir a password e a esperar
        // outra vez pelo Argon2id.
        Assert.True(fixture.Shell.IsAwaitingSecondFactor);
        Assert.Equal("", fixture.Shell.SecondFactorCode);
    }

    [Fact]
    public async Task CancellingMfaLocksAndAllowsFreshPasswordAndMfaAuthentication()
    {
        await using var fixture = new PresentationFixture();
        fixture.Totp.Enrolled = true;
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        await fixture.Shell.CancelSecondFactorCommand.ExecuteAsync();

        Assert.False(fixture.Shell.IsUnlocked);
        Assert.False(fixture.Shell.IsAwaitingSecondFactor);
        Assert.True(fixture.Shell.IsLocked);

        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        Assert.False(fixture.Shell.IsUnlocked);
        Assert.True(fixture.Shell.IsAwaitingSecondFactor);
        Assert.True(fixture.Shell.IsLocked);
    }

    [Fact]
    public async Task EnrolmentStoresNothingUntilACodeProvesThePhoneHasTheSecret()
    {
        await using var fixture = new PresentationFixture();
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        await fixture.Shell.NavigateAsync("Segurança");

        await fixture.Shell.Security.StartEnrolmentCommand.ExecuteAsync();
        Assert.True(fixture.Shell.Security.IsEnrolling);
        Assert.False(fixture.Totp.Enrolled);

        fixture.Shell.Security.ConfirmationCode = "999999";
        await fixture.Shell.Security.ConfirmEnrolmentCommand.ExecuteAsync();
        // Um segredo mal copiado descobre-se agora, não da próxima vez que o cofre abrir.
        Assert.False(fixture.Totp.Enrolled);
        Assert.True(fixture.Shell.Security.HasTotpMessage);

        fixture.Shell.Security.ConfirmationCode = "123456";
        await fixture.Shell.Security.ConfirmEnrolmentCommand.ExecuteAsync();
        Assert.True(fixture.Totp.Enrolled);
        Assert.True(fixture.Shell.Security.IsTotpEnrolled);
        Assert.False(fixture.Shell.Security.IsEnrolling);
    }

    [Fact]
    public async Task CancellingEnrolmentLeavesNothingBehind()
    {
        await using var fixture = new PresentationFixture();
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        await fixture.Shell.Security.StartEnrolmentCommand.ExecuteAsync();

        await fixture.Shell.Security.CancelEnrolmentCommand.ExecuteAsync();

        Assert.False(fixture.Shell.Security.IsEnrolling);
        Assert.Null(fixture.Shell.Security.EnrolmentSecret);
        Assert.False(fixture.Totp.Enrolled);
    }

    private sealed class FailingServerEndpointStore : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<DesktopServerEndpoint?>(new IOException("synthetic endpoint read failure"));

        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
