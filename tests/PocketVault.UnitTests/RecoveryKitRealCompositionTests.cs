// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.Application.Lifecycle;
using PocketVault.Core.Persistence;

namespace PocketVault.UnitTests;

/// <summary>
/// O kit pela composição real (Argon2id, cópia pré-migração, agendador de cópias). Só corre quando o processo arranca com
/// <c>POCKETVAULT_TEST_PROFILE_ROOT</c> (perfil descartável): nunca toca em %LOCALAPPDATA%. Dados sintéticos.
/// </summary>
public sealed class RecoveryKitRealCompositionTests
{
    [Fact]
    public async Task TheKitActivatesThroughTheRealCompositionOnADisposableProfile()
    {
        if (Environment.GetEnvironmentVariable(AppDataVaultPaths.TestProfileEnvironmentVariable) is null) return;
        var operations = new ApplicationOperationCoordinator();
        ShellViewModel? shell = null;
        var dependencies = CompositionRoot.Compose(operations, () => shell?.Session, () => IntPtr.Zero,
            () => new MemoryStream(), () => Task.CompletedTask, () => Task.FromResult(true));
        // O diálogo real da chave do 2.º fator é modal (esperaria por um clique): troca-se só ele.
        shell = new ShellViewModel(dependencies with { Dialogs = new FeaturePresentationTests.TestDialogs() });
        Assert.Equal(UnlockOutcome.Unlocked, await shell.UnlockOrCreateAsync("synthetic-palavra-passe-12345", "synthetic-palavra-passe-12345"));
        var kit = shell.RecoveryKit;
        Assert.True(kit.IsSetupRequired);

        kit.Password = "synthetic-palavra-passe-12345";
        await kit.PrepareCommand.ExecuteAsync(null);
        Assert.True(kit.IsShowingCode, kit.Message + " | " + kit.LastFailure);
        var code = kit.RecoveryCode;
        kit.Confirmation = kit.RecoveryCode; kit.Acknowledged = true; kit.Password = "synthetic-palavra-passe-12345";
        await kit.ConfirmCommand.ExecuteAsync(null);

        Assert.True(kit.HasKit, kit.Message + " | " + kit.LastFailure);
        Assert.False(kit.IsSetupRequired);
        await shell.LockAsync();

        // Perdeu a password: recupera só com o kit gerado e abre com a nova.
        shell.StartVaultRecovery();
        kit.InputCode = code;
        await kit.BeginRecoveryCommand.ExecuteAsync(null);
        Assert.True(kit.IsRecovering, kit.Message);
        kit.NewPassword = "synthetic-new-palavra-passe-67890"; kit.NewPasswordConfirmation = "synthetic-new-palavra-passe-67890";
        await kit.CompleteRecoveryCommand.ExecuteAsync(null);
        Assert.True(kit.IsShowingCode, kit.Message + " | " + kit.LastFailure);
        kit.Confirmation = kit.RecoveryCode; kit.Acknowledged = true;
        await kit.ConfirmRecoveryCommand.ExecuteAsync(null);
        Assert.True(kit.IsRecoveryComplete, kit.Message);
        shell.CancelVaultRecovery();
        Assert.Equal(UnlockOutcome.Unlocked, await shell.UnlockOrCreateAsync("synthetic-new-palavra-passe-67890", ""));
        Assert.True(shell.IsUnlocked);
    }
}
