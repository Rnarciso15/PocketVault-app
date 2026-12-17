// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.App.Presentation;
using PocketVault.Application.Recovery;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.UnitTests;

public sealed class RecoveryKitServiceTests : IAsyncLifetime
{
    private static readonly byte[] Password = "synthetic-current-palavra-passe"u8.ToArray();
    private static readonly byte[] NewPassword = "synthetic-replacement-palavra-passe"u8.ToArray();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PocketVault-recovery-service", Guid.NewGuid().ToString("N"));
    private string DatabasePath => Path.Combine(_root, "vault.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var vault = new VaultService(new SqliteVaultRepository(DatabasePath), new DeterministicTestKeyDerivation(), new AesGcmCryptoService());
        await vault.CreateAsync(Password);
        using var access = await vault.OpenAsync(Password);
        await vault.CreateEntryAsync(access,
            new LoginEntry(Guid.NewGuid(), "Synthetic account", "synthetic-user", "synthetic-palavra-passe", "", "", null, [], false, 0));
    }

    public Task DisposeAsync() => TestDirectory.DeleteAsync(_root);

    [Fact]
    public async Task RecoveryKitResetsPasswordOfflineAndPreservesVaultContents()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new DeterministicTestKeyDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        var clock = new TestClock();
        var service = BuildRecoveryService(repository, crypto, derivation, clock);

        using var access = await vault.OpenAsync(Password);
        using var setup = await service.BeginPreparationAsync(access, Password);
        var firstCode = setup.RecoveryCode;
        Assert.StartsWith("PVKR1-", firstCode, StringComparison.Ordinal);
        Assert.False(await service.ConfirmPreparationAsync(setup, access, "PVKR1-invalid".AsMemory(), Password));
        Assert.Equal(1u, access.Header.SchemaVersion);

        Assert.True(await service.ConfirmPreparationAsync(setup, access, firstCode.AsMemory(), Password));
        Assert.Equal(4u, access.Header.SchemaVersion);
        access.Dispose();

        using var recovery = await service.BeginRecoveryAsync(firstCode.AsMemory());
        using var replacement = await service.PrepareCompletionAsync(recovery, NewPassword);
        var secondCode = replacement.RecoveryCode;
        Assert.True(await service.CompleteRecoveryAsync(recovery, replacement, secondCode.AsMemory()));

        using var reopened = await vault.OpenAsync(NewPassword);
        var entry = Assert.Single(await vault.ReadEntriesAsync(reopened));
        Assert.Equal("Synthetic account", entry.Name);
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => vault.OpenAsync(Password));
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => service.BeginRecoveryAsync(firstCode.AsMemory()));

        using var secondRecovery = await service.BeginRecoveryAsync(secondCode.AsMemory());
        Assert.False(secondRecovery.IsRevoked);
    }

    [Fact]
    public async Task VerifyingTheActiveKitConfirmsTheSavedCodeWithoutChangingAnything()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new DeterministicTestKeyDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        var service = BuildRecoveryService(repository, crypto, derivation, new TestClock());
        using var access = await vault.OpenAsync(Password);

        // Sem kit, nada a verificar.
        Assert.False(await service.VerifyActiveKitAsync(access, RecoveryKitKeyCodec.Format(new byte[32]).AsMemory()));

        using var setup = await service.BeginPreparationAsync(access, Password);
        var code = setup.RecoveryCode;
        Assert.True(await service.ConfirmPreparationAsync(setup, access, code.AsMemory(), Password));
        var before = await repository.ReadAsync();

        Assert.True(await service.VerifyActiveKitAsync(access, code.AsMemory()));
        Assert.False(await service.VerifyActiveKitAsync(access, RecoveryKitKeyCodec.Format(new byte[32]).AsMemory()));
        Assert.False(await service.VerifyActiveKitAsync(access, "not-a-code".AsMemory()));

        var after = await repository.ReadAsync();
        Assert.Equal(before.Header.SchemaVersion, after.Header.SchemaVersion);
        Assert.Equal(before.Kit!.Generation, after.Kit!.Generation);
        Assert.Equal(before.Header.WrappedVaultKey, after.Header.WrappedVaultKey);
    }

    [Fact]
    public async Task ANewVaultGoesThroughTheWholeMandatoryJourneyAndRecoversWithTheGeneratedKit()
    {
        // Percurso: criar cofre → password mestra → gerar kit → confirmar → perder a password → recuperar só com o kit.
        var repository = new SqliteVaultRepository(DatabasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new DeterministicTestKeyDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        var service = BuildRecoveryService(repository, crypto, derivation, new TestClock());

        string code;
        using (var access = await vault.OpenAsync(Password))
        {
            using var setup = await service.BeginPreparationAsync(access, Password);
            code = setup.RecoveryCode;
            Assert.Equal(1u, access.Header.SchemaVersion);
            Assert.False(await service.ConfirmPreparationAsync(setup, access, (code[..^1] + (code[^1] == 'A' ? 'B' : 'A')).AsMemory(), Password));
            Assert.Null((await repository.ReadAsync()).Kit);                                  // erro de transcrição: nada gravado
            Assert.True(await service.ConfirmPreparationAsync(setup, access, code.AsMemory(), Password));
        }

        // O servidor/ficheiros nunca receberam o código: a base só tem o descriptor cifrado.
        var state = await repository.ReadAsync();
        Assert.DoesNotContain(code, Convert.ToBase64String(state.Kit!.WrappedVaultKey), StringComparison.Ordinal);

        using var recovery = await service.BeginRecoveryAsync(code.AsMemory());
        using var replacement = await service.PrepareCompletionAsync(recovery, NewPassword);
        Assert.True(await service.CompleteRecoveryAsync(recovery, replacement, replacement.RecoveryCode.AsMemory()));

        using var reopened = await vault.OpenAsync(NewPassword);
        Assert.Equal("Synthetic account", Assert.Single(await vault.ReadEntriesAsync(reopened)).Name);
    }

    [Fact]
    public async Task RecoveryCodeWithIncorrectConfirmationDoesNotWrite()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new DeterministicTestKeyDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        var service = BuildRecoveryService(repository, crypto, derivation, new TestClock());
        using var access = await vault.OpenAsync(Password);
        using var preparation = await service.BeginPreparationAsync(access, Password);

        Assert.False(await service.ConfirmPreparationAsync(preparation, access,
            RecoveryKitKeyCodec.Format(new byte[32]).AsMemory(), Password));

        Assert.Equal(1u, (await repository.ReadHeaderAsync()).SchemaVersion);
        Assert.Null((await repository.ReadAsync()).Kit);
    }

    private async Task<(RecoveryKitViewModel Vm, VaultSessionManager Sessions, SqliteVaultRepository Repository)> BuildViewModelAsync(TestClock? clock = null, IRecoveryKitPrinter? printer = null)
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new DeterministicTestKeyDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        var sessions = new VaultSessionManager(vault);
        await sessions.UnlockAsync(Password);
        var service = BuildRecoveryService(repository, crypto, derivation, clock ?? new TestClock());
        var vm = new RecoveryKitViewModel(service, () => sessions.Current, _ => { }, printer: printer);
        return (vm, sessions, repository);
    }

    [Fact]
    public async Task ExportVerifiesThePasswordWithTheRealSessionAndWritesEveryEntryAsCsv()
    {
        var repository = new SqliteVaultRepository(DatabasePath);
        var crypto = new AesGcmCryptoService();
        var derivation = new DeterministicTestKeyDerivation();
        var vault = new VaultService(repository, derivation, crypto);
        await using var sessions = new VaultSessionManager(vault);
        var session = await sessions.UnlockAsync(Password);
        using var coordinator = new PocketVault.Application.Lifecycle.ApplicationOperationCoordinator();
        var entries = new PocketVault.Application.Vaults.SessionVaultService(vault, coordinator);
        await entries.CreateEntryAsync(session, new LoginEntry(Guid.NewGuid(), "Site, A", "ana@exemplo.test", "p\"w,1", "https://exemplo.test", "nota", null, [], false, 0));
        var export = new PocketVault.Application.Export.PasswordExportService(entries, BuildRecoveryService(repository, crypto, derivation, new TestClock()));

        Assert.False(await export.VerifyPasswordAsync(session, "errada"));
        Assert.False(await export.VerifyPasswordAsync(session, ""));
        Assert.True(await export.VerifyPasswordAsync(session, System.Text.Encoding.UTF8.GetString(Password)));

        using var stream = new MemoryStream();
        var count = await export.ExportAsync(session, stream);
        var text = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(count + 1, lines.Length);
        Assert.Equal("name,url,username,password,note", lines[0]);
        Assert.Contains("\"Site, A\",https://exemplo.test,ana@exemplo.test,\"p\"\"w,1\",nota", lines);

        // Ida e volta: os formatos Bitwarden e KeePassXC são reconhecidos pelo importador e levam a pasta como categoria.
        foreach (var (format, expected, header) in new[] {
            (PocketVault.Application.Export.ExportFormat.Bitwarden, PocketVault.Core.Import.ImportFormat.Bitwarden, PocketVault.Application.Export.PasswordExportService.BitwardenHeader),
            (PocketVault.Application.Export.ExportFormat.KeePassXc, PocketVault.Core.Import.ImportFormat.KeePassXc, PocketVault.Application.Export.PasswordExportService.KeePassHeader) })
        {
            using var other = new MemoryStream();
            await export.ExportAsync(session, other, format);
            using var reader = new PocketVault.Core.Import.CsvRecordReader(new StringReader(System.Text.Encoding.UTF8.GetString(other.ToArray())));
            Assert.True(reader.TryReadRecord());
            Assert.True(PocketVault.Core.Import.ImportColumnMap.TryDetect(reader.Current, out var map));
            Assert.Equal(expected, map.Format);
            Assert.Equal(header, string.Join(',', reader.Current));
            Assert.True(reader.TryReadRecord());
            var outcome = PocketVault.Core.Import.ImportRowMapper.Map(map, reader.Current, 1);
            Assert.Equal("p\"w,1", outcome.Entry!.Password);
            Assert.Equal("Site, A", outcome.Entry.Name);
            Assert.Equal("nota", outcome.Entry.Notes);
        }
    }

    [Fact]
    public async Task ConfirmingThroughTheViewModelActivatesTheKitWithTheRealSession()
    {
        var (vm, sessions, repository) = await BuildViewModelAsync();
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        Assert.True(vm.IsShowingCode, vm.Message);
        var code = vm.RecoveryCode;

        vm.Confirmation = code; vm.Acknowledged = true; vm.Password = "synthetic-current-palavra-passe";
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.HasKit, vm.Message);
        Assert.NotNull((await repository.ReadAsync()).Kit);
    }

    [Fact]
    public async Task AWrongPasswordOrTypoNeverDiscardsThePreparedCodeAndTheUserCanRetry()
    {
        var (vm, sessions, repository) = await BuildViewModelAsync();
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        var code = vm.RecoveryCode;

        vm.Confirmation = code; vm.Acknowledged = true; vm.Password = "synthetic-wrong-palavra-passe";
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.False(vm.HasKit);
        Assert.True(vm.IsShowingCode, "Uma palavra-passe errada não pode deitar fora o código já mostrado.");
        Assert.Equal(code, vm.RecoveryCode);
        Assert.Null((await repository.ReadAsync()).Kit);

        vm.Password = "synthetic-current-palavra-passe";
        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.HasKit, vm.Message);
    }

    [Fact]
    public async Task ConfirmingNeedsThePasswordTypedAgainSoAnEmptyOneNeverReachesTheService()
    {
        var (vm, sessions, repository) = await BuildViewModelAsync();
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        Assert.Equal("", vm.Password);                       // a password não fica guardada depois de gerar
        vm.Confirmation = vm.RecoveryCode; vm.Acknowledged = true;

        Assert.False(vm.ConfirmCommand.CanExecute(null));    // antes: o botão estava ativo e a falha deitava o código fora
        vm.Password = "synthetic-current-palavra-passe";
        Assert.True(vm.ConfirmCommand.CanExecute(null));
        Assert.Null((await repository.ReadAsync()).Kit);
    }

    [Fact]
    public async Task AnExpiredPreparationExplainsItAndNeverActivatesTheOldCode()
    {
        var clock = new TestClock();
        var (vm, sessions, repository) = await BuildViewModelAsync(clock);
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        clock.Advance(TimeSpan.FromMinutes(11));

        vm.Confirmation = vm.RecoveryCode; vm.Acknowledged = true; vm.Password = "synthetic-current-palavra-passe";
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(vm.HasKit);
        Assert.Contains("tempo", vm.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.IsShowingCode);                      // tem de gerar outro; o antigo nunca foi ativado
        Assert.Null((await repository.ReadAsync()).Kit);
        Assert.True(sessions.Current!.IsUnlocked);           // e o cofre continua utilizável
    }

    /// <summary>Um cofre criado como na aplicação (com chave de recuperação do 2.º fator, ou seja, com metadados de segurança) e Argon2id real.</summary>
    [Fact]
    public async Task AVaultCreatedLikeTheAppWithSecondFactorMetadataActivatesTheKitThroughTheViewModel()
    {
        var root = Path.Combine(_root, "app-like");
        Directory.CreateDirectory(root);
        var dbPath = Path.Combine(root, "vault.db");
        var repository = new SqliteVaultRepository(dbPath);
        var crypto = new AesGcmCryptoService();
        var derivation = new PocketVault.Infrastructure.Cryptography.Argon2idKeyDerivationService();
        var vault = new VaultService(repository, derivation, crypto);
        var security = new VaultSecurityService(repository, derivation, crypto, new MfaKeyDerivationService(), new RecoveryKeyService());
        var mfa = new MfaVaultService(vault, repository, derivation, security, new RecoveryKeyService());
        var pw = "synthetic-app-like-palavra-passe"u8.ToArray();
        await mfa.CreateWithRecoveryAsync(pw);

        var sessions = new VaultSessionManager(vault);
        await using var _ = sessions;
        await sessions.UnlockAsync(pw);
        var backupDirectory = Path.Combine(root, "backups");
        var restore = new VaultRestoreCoordinator(new VaultRestoreService(dbPath, Path.Combine(root, "documents"), backupDirectory, derivation, crypto), backupDirectory);
        var service = new RecoveryKitService(repository, new RecoveryKitCryptography(crypto), derivation, crypto,
            new VaultPrivateMetadataStore(repository, crypto),
            new RecoveryKitMigrationService(repository, new SqliteBackupService(dbPath, backupDirectory), restore), new TestClock());
        var vm = new RecoveryKitViewModel(service, () => sessions.Current, _ => { });

        vm.Password = "synthetic-app-like-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        Assert.True(vm.IsShowingCode, vm.Message);
        vm.Confirmation = vm.RecoveryCode; vm.Acknowledged = true; vm.Password = "synthetic-app-like-palavra-passe";
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.HasKit, vm.Message + " | " + vm.LastFailure);
    }

    private RecoveryKitService BuildRecoveryService(SqliteVaultRepository repository, ICryptoService crypto,
        IKeyDerivationService derivation, IClock clock)
    {
        var backupDirectory = Path.Combine(_root, "backups");
        var backups = new SqliteBackupService(DatabasePath, backupDirectory);
        var restore = new VaultRestoreCoordinator(new VaultRestoreService(DatabasePath,
            Path.Combine(_root, "documents"), backupDirectory, derivation, crypto), backupDirectory);
        var privateMetadata = new VaultPrivateMetadataStore(repository, crypto);
        return new RecoveryKitService(repository, new RecoveryKitCryptography(crypto), derivation, crypto,
            privateMetadata, new RecoveryKitMigrationService(repository, backups, restore), clock);
    }

    // ---- Ecrã único (ADR-0105 §9): verificação por três grupos sorteados e impressão opcional ----

    private static string GroupOf(string code, int position) => code.Split('-')[position];

    private static void EnterGroups(RecoveryKitViewModel vm, string code, bool correct = true)
    {
        var typed = vm.VerificationPositions.Select(p => correct ? GroupOf(code, p) : "AAAA").ToArray();
        vm.GroupInput1 = typed[0]; vm.GroupInput2 = typed[1]; vm.GroupInput3 = typed[2];
    }

    private sealed class FakePrinter(RecoveryKitPrintOutcome outcome = RecoveryKitPrintOutcome.Printed) : IRecoveryKitPrinter
    {
        public List<string> Documents { get; } = [];
        public Task<RecoveryKitPrintResult> PrintAsync(string document, CancellationToken cancellationToken = default)
        { Documents.Add(document); return Task.FromResult(new RecoveryKitPrintResult(outcome)); }
    }

    [Fact]
    public async Task ThreeDistinctGroupsAreAskedInOrderAndRedrawnAfterAWrongAnswer()
    {
        var (vm, sessions, _) = await BuildViewModelAsync();
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        var first = vm.VerificationPositions.ToArray();
        Assert.Equal(3, first.Length);
        Assert.Equal(first.Distinct().Count(), first.Length);
        Assert.All(first, p => Assert.InRange(p, 1, 13));
        Assert.Equal(first.Order().ToArray(), first);
        Assert.Contains($"{first[0]}, {first[1]} e {first[2]}", vm.VerificationPrompt);

        // Posições novas a cada tentativa falhada (probabilisticamente: 286 combinações; 40 tentativas nunca repetem todas).
        var seen = new HashSet<string> { vm.VerificationPrompt };
        for (var i = 0; i < 40; i++)
        {
            EnterGroups(vm, vm.RecoveryCode, correct: false); vm.Acknowledged = true; vm.Password = "synthetic-current-palavra-passe";
            await vm.ConfirmCommand.ExecuteAsync(null);
            seen.Add(vm.VerificationPrompt);
        }
        Assert.True(seen.Count > 1);
    }

    [Fact]
    public async Task AWrongGroupNeverActivatesTheKitNorRevealsTheRightOne()
    {
        var (vm, sessions, repository) = await BuildViewModelAsync();
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        var code = vm.RecoveryCode;
        var asked = vm.VerificationPositions.ToArray();
        EnterGroups(vm, code, correct: false); vm.Acknowledged = true; vm.Password = "synthetic-current-palavra-passe";
        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(vm.HasKit);
        Assert.Null((await repository.ReadAsync()).Kit);
        Assert.True(vm.IsShowingCode);                        // o código continua válido para outra tentativa
        foreach (var p in asked) Assert.DoesNotContain(GroupOf(code, p), vm.Message);
        Assert.Equal("", vm.GroupInput1);                     // as respostas erradas não ficam
    }

    [Fact]
    public async Task TheRightGroupsActivateTheKitThroughTheSameCryptographicConfirmation()
    {
        var (vm, sessions, repository) = await BuildViewModelAsync();
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        vm.Acknowledged = true; vm.Password = "synthetic-current-palavra-passe";
        Assert.False(vm.ConfirmCommand.CanExecute(null));      // faltam os grupos
        vm.GroupInput1 = GroupOf(vm.RecoveryCode, vm.VerificationPositions[0]).ToLowerInvariant();
        vm.GroupInput2 = GroupOf(vm.RecoveryCode, vm.VerificationPositions[1]);
        Assert.False(vm.ConfirmCommand.CanExecute(null));      // faltam três
        vm.GroupInput3 = GroupOf(vm.RecoveryCode, vm.VerificationPositions[2]);
        Assert.True(vm.ConfirmCommand.CanExecute(null));

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(vm.HasKit, vm.Message);
        Assert.NotNull((await repository.ReadAsync()).Kit);
        Assert.Equal("", vm.RecoveryCode);                     // o estado sensível é limpo ao concluir
    }

    [Fact]
    public async Task PrintingIsOptInTextOnlyAndNeverClosesTheStep()
    {
        var printer = new FakePrinter();
        var (vm, sessions, _) = await BuildViewModelAsync(printer: printer);
        await using var _ = sessions;
        Assert.False(vm.PrintCommand.CanExecute(null));        // sem código gerado não há o que imprimir
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        Assert.Empty(printer.Documents);                       // nunca imprime sozinho
        Assert.True(vm.PrintCommand.CanExecute(null));

        await vm.PrintCommand.ExecuteAsync(null);

        var doc = Assert.Single(printer.Documents);
        Assert.Contains(vm.RecoveryCode, doc);
        Assert.Contains("Código de recuperação", doc);
        Assert.True(vm.IsShowingCode);                         // imprimir não ativa nem fecha nada
        Assert.False(vm.HasKit);
        Assert.NotEmpty(vm.PrintMessage);
        Assert.Contains("fila de impressão", RecoveryKitViewModel.PrintWarning);
    }

    [Fact]
    public async Task ACancelledPrintKeepsTheCodeAndSaysNothingWasPrinted()
    {
        var printer = new FakePrinter(RecoveryKitPrintOutcome.Cancelled);
        var (vm, sessions, _) = await BuildViewModelAsync(printer: printer);
        await using var _ = sessions;
        vm.Password = "synthetic-current-palavra-passe";
        await vm.PrepareCommand.ExecuteAsync(null);
        await vm.PrintCommand.ExecuteAsync(null);
        Assert.Contains("Nada foi impresso", vm.PrintMessage);
        Assert.True(vm.IsShowingCode);
    }

    private sealed class DeterministicTestKeyDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt,
            KdfParameters parameters, int outputLength)
        {
            if (outputLength != 32) throw new ArgumentOutOfRangeException(nameof(outputLength));
            return HMACSHA256.HashData(password, salt);
        }
    }

    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = DateTimeOffset.Parse("2026-10-22T12:00:00Z");
        public void Advance(TimeSpan duration) => UtcNow += duration;
    }
}
