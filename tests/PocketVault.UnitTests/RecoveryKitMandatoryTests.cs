// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

/// <summary>O passo obrigatório do kit num cofre novo (ADR-0057, adenda 2026-12-05). Só dados sintéticos.</summary>
public sealed class RecoveryKitMandatoryTests
{
    private sealed class MemoryRequirement : IRecoveryKitRequirementStore
    {
        public bool Pending;
        public bool Throws;
        public bool IsPending() => Throws ? throw new IOException() : Pending;
        public void MarkPending() { if (Throws) throw new IOException(); Pending = true; }
        public void Clear() { if (Throws) throw new IOException(); Pending = false; }
    }

    [Fact]
    public async Task ANewVaultMustCompleteTheKitStepBeforeTheVaultIsUsable()
    {
        var requirement = new MemoryRequirement();
        await using var fixture = new PresentationFixture(kitRequirement: requirement);

        await fixture.UnlockAsync(); // cria o cofre (IsCreatingVault) e abre-o

        Assert.True(fixture.Shell.IsUnlocked);
        Assert.True(fixture.Shell.RecoveryKit.IsSetupRequired);
        Assert.True(fixture.Shell.ShowRecoveryKitSetup);
        Assert.False(fixture.Shell.RecoveryKit.CanDismiss);
        Assert.True(requirement.Pending, "A marca persiste para o passo voltar se a aplicação fechar a meio.");
    }

    [Fact]
    public async Task TheStepComesBackAfterLockingAndIsNeverSkippedByLocking()
    {
        var requirement = new MemoryRequirement();
        await using var fixture = new PresentationFixture(kitRequirement: requirement);
        await fixture.UnlockAsync();

        await fixture.Shell.LockAsync();
        Assert.False(fixture.Shell.ShowRecoveryKitSetup);   // bloqueado: nada por cima do ecrã de bloqueio
        Assert.True(requirement.Pending);                    // mas a marca fica

        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        Assert.True(fixture.Shell.ShowRecoveryKitSetup);
    }

    [Fact]
    public async Task AFailureToWriteTheMarkerNeverDisablesTheStepNorBlocksTheVaultIrreversibly()
    {
        var requirement = new MemoryRequirement { Throws = true };
        await using var fixture = new PresentationFixture(kitRequirement: requirement);

        await fixture.UnlockAsync();

        Assert.True(fixture.Shell.ShowRecoveryKitSetup);     // continua obrigatório nesta sessão
        await fixture.Shell.LockAsync();                      // e bloquear continua a funcionar
        Assert.False(fixture.Shell.IsUnlocked);
    }

    [Fact]
    public async Task AnExistingVaultWithoutMarkerIsNeverBlocked()
    {
        var requirement = new MemoryRequirement();
        await using var fixture = new PresentationFixture(kitRequirement: requirement);
        fixture.Shell.RecoveryKit.EvaluateSetupRequirement(vaultCreatedThisSession: false);

        Assert.False(fixture.Shell.RecoveryKit.IsSetupRequired);
        Assert.False(requirement.Pending);
    }

    [Fact]
    public async Task ConfirmingNeedsTheUserDeclarationAndConfirmationNeverClaimsTheCodeIsSafe()
    {
        await using var fixture = new PresentationFixture(kitRequirement: new MemoryRequirement());
        var kit = fixture.Shell.RecoveryKit;
        Assert.False(kit.Acknowledged);
        Assert.False(kit.ConfirmCommand.CanExecute(null));
        kit.Confirmation = "PVKR1-x";
        Assert.False(kit.ConfirmCommand.CanExecute(null)); // sem declaração e sem preparação, nunca
        // As mensagens ao utilizador não prometem segurança verificada.
        Assert.DoesNotContain("guardado em segurança", kit.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheKitFileCarriesTheCodeAndTheWarningsButNothingAboutTheVault()
    {
        var text = RecoveryKitDocument.Build("PVKR1-AAAA-BBBB", new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));

        Assert.Contains("PVKR1-AAAA-BBBB", text);
        Assert.Contains("2026-12-05", text);
        Assert.Contains("fora deste computador", text);
        Assert.Contains("não substitui uma cópia de segurança do cofre", text);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SavingTheKitFileWritesReadsBackAndRefusesTheApplicationDataFolder()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PocketVault-kit-file-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "kit.txt");
            var ok = WpfRecoveryKitFileSaver.Write(path, "synthetic kit text");
            Assert.Equal(RecoveryKitFileOutcome.Saved, ok.Outcome);
            Assert.Equal("synthetic kit text", File.ReadAllText(path));

            var inside = Path.Combine(PocketVault.Core.Persistence.AppDataVaultPaths.Root, "config", "kit.txt");
            var refused = WpfRecoveryKitFileSaver.Write(inside, "synthetic kit text");
            Assert.Equal(RecoveryKitFileOutcome.Failed, refused.Outcome);
            Assert.False(File.Exists(inside));

            // Uma pasta inexistente é uma falha recuperável, não uma exceção.
            var failed = WpfRecoveryKitFileSaver.Write(Path.Combine(directory, "nope", "kit.txt"), "x");
            Assert.Equal(RecoveryKitFileOutcome.Failed, failed.Outcome);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void TheRequirementMarkerHoldsNoSecretAndSurvivesRestarts()
    {
        var path = Path.Combine(Path.GetTempPath(), "PocketVault-kit-marker-tests", Guid.NewGuid().ToString("N"), "pending.flag");
        try
        {
            var store = new FileRecoveryKitRequirementStore(path);
            Assert.False(store.IsPending());
            store.MarkPending();
            Assert.True(new FileRecoveryKitRequirementStore(path).IsPending());
            Assert.Equal(0, new FileInfo(path).Length);
            store.Clear();
            Assert.False(store.IsPending());
        }
        finally { var d = Path.GetDirectoryName(path)!; if (Directory.Exists(d)) Directory.Delete(d, true); }
    }

    private static void ForgetCreation(PocketVault.App.ShellViewModel shell) =>
        typeof(PocketVault.App.ShellViewModel).GetField("_vaultCreatedThisRun", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(shell, false);

    [Fact]
    public async Task AnExistingVaultWithoutKitGetsAQuietReminderThatNeverBlocksUnlockOrUse()
    {
        var requirement = new MemoryRequirement();
        await using var fixture = new PresentationFixture(kitRequirement: requirement);
        await fixture.UnlockAsync();
        // Simula um cofre antigo: sem a marca, sem passo obrigatório e sem kit.
        await fixture.Shell.LockAsync();
        requirement.Pending = false;
        ForgetCreation(fixture.Shell);
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");
        fixture.Shell.RecoveryKit.DismissReminder();
        await fixture.Shell.LockAsync();
        requirement.Pending = false;
        ForgetCreation(fixture.Shell);
        await fixture.Shell.UnlockOrCreateAsync("synthetic-only", "synthetic-only");

        Assert.True(fixture.Shell.IsUnlocked);
        Assert.False(fixture.Shell.RecoveryKit.IsSetupRequired || fixture.Shell.ShowRecoveryKitSetup);
        Assert.True(fixture.Shell.RecoveryKit.ShowReminder, "O aviso volta em cada desbloqueio enquanto não houver kit.");
        fixture.Shell.RecoveryKit.DismissReminder();
        Assert.False(fixture.Shell.RecoveryKit.ShowReminder);
        Assert.True(fixture.Shell.IsUnlocked);
    }
}
