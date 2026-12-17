// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Backups;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Application.Backups;
using PocketVault.Application.Lifecycle;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>A subida para o esquema dos documentos, e sobretudo o que ela não faz.</summary>
/// <remarks>
/// A versão do esquema está no AAD do cabeçalho (subi-la reembrulha a VEK) mas já não no contexto autenticado das entradas e
/// notas (senão re-cifrava o cofre). Provam-se a separação (uma entrada anterior à migração continua a autenticar) e que uma
/// migração interrompida não deixa o cofre pior. Cofres sintéticos; nunca uma pen.
/// </remarks>
public sealed class VaultDocumentActivationTests : IDisposable
{
    private static readonly byte[] Password = "synthetic-activation-password"u8.ToArray();

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".documents-activation", Guid.NewGuid().ToString("N"));
    private readonly string _databasePath;

    public VaultDocumentActivationTests()
    {
        Directory.CreateDirectory(_root);
        _databasePath = Path.Combine(_root, "data", "vault.db");
    }

    [Fact]
    public async Task MigratingAVaultWithoutDocumentsChangesTheSchemaAndNothingElse()
    {
        var (vault, notes, _) = Build();
        var (entryId, noteId) = await SeedAsync();

        var entriesBefore = await ReadRawEntriesAsync();
        var notesBefore = await ReadRawNotesAsync();
        var securityBefore = await ReadRawSecurityAsync();

        using (var access = await vault.OpenAsync(Password))
        {
            Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, access.Header.SchemaVersion);
            Assert.Equal(DocumentActivationOutcome.Activated, await Activation().ActivateAsync(access, Password));
            Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, access.Header.SchemaVersion);
        }

        Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, await StoredSchemaAsync());
        Assert.True(await TableExistsAsync("documents"));
        Assert.Empty(await new SqliteVaultRepository(_databasePath).ReadDocumentsAsync());

        // Byte a byte: o que estava cifrado antes está exatamente igual depois. Nada foi
        // re-cifrado, portanto nada pôde ser re-cifrado mal.
        Assert.Equal(entriesBefore, await ReadRawEntriesAsync());
        Assert.Equal(notesBefore, await ReadRawNotesAsync());
        Assert.Equal(securityBefore, await ReadRawSecurityAsync());

        using var reopened = await vault.OpenAsync(Password);
        Assert.Equal("conta", (await vault.ReadEntryAsync(reopened, entryId))!.Name);
        Assert.Equal("Runbook", (await notes.ReadNoteAsync(reopened, noteId))!.Title);
    }

    [Fact]
    public async Task SuccessfulActivationPreservesADeeplyValidatedPreMigrationBackup()
    {
        var (vault, _, _) = Build();
        await SeedAsync();

        using var access = await vault.OpenAsync(Password);
        await Activation().ActivateAsync(access, Password);

        var backup = Assert.Single(Directory.GetFiles(Path.Combine(_root, "backups"), "*.pvbak"));
        var backupSchema = await SchemaAtAsync(backup);
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, backupSchema);
        Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, await StoredSchemaAsync());
        Assert.Empty(Directory.GetDirectories(Path.Combine(_root, "data"), ".restore-*"));
    }

    [Fact]
    public async Task BackupCreationFailureLeavesTheOldSchemaActive()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        using var access = await vault.OpenAsync(Password);
        var events = new List<string>();
        var backups = new TestBackups(events, _ => Task.FromException<BackupDescriptor>(new IOException("synthetic backup failure")));
        var restore = new TestRestoreCoordinator((_, _, _) => throw new InvalidOperationException("Validation must not run."));

        await Assert.ThrowsAsync<IOException>(() => Activation(backups, restore).ActivateAsync(access, Password));

        Assert.Equal(["backup"], events);
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
        Assert.False(await TableExistsAsync("documents"));
        Assert.Equal(0, await ScalarAsync<long>("SELECT COUNT(*) FROM migrations;"));
    }

    [Fact]
    public async Task DeepValidationFailureLeavesTheOldSchemaActiveAndDoesNotPromote()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        using var access = await vault.OpenAsync(Password);
        var events = new List<string>();
        var backups = new TestBackups(events, _ => Task.FromResult(new BackupDescriptor("pre-migration.pvbak", DateTimeOffset.UtcNow, 1)));
        var restore = new TestRestoreCoordinator((_, _, _) =>
        {
            events.Add("validate");
            return Task.FromException<IRestorePreparation>(new InvalidDataException("synthetic deep validation failure"));
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => Activation(backups, restore).ActivateAsync(access, Password));

        Assert.Equal(["backup", "validate"], events);
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
        Assert.False(await TableExistsAsync("documents"));
        Assert.Equal(0, await ScalarAsync<long>("SELECT COUNT(*) FROM migrations;"));
    }

    [Fact]
    public async Task FailedDeepValidationDoesNotPruneAnOlderHealthyBackup()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        var backupDirectory = Path.Combine(_root, "backups");
        var backupService = new SqliteBackupService(_databasePath, backupDirectory);
        var healthyBackup = await backupService.CreateAsync();
        var healthyPath = Path.Combine(backupDirectory, healthyBackup.FileName);
        var oldestCreationTime = DateTime.UtcNow.Date;
        File.SetCreationTimeUtc(healthyPath, oldestCreationTime);
        Assert.Equal(oldestCreationTime, File.GetCreationTimeUtc(healthyPath));

        using var access = await vault.OpenAsync(Password);
        await CorruptFirstEntryEnvelopeAsync();
        for (var index = 0; index < 10; index++)
        {
            var path = Path.Combine(backupDirectory, $"synthetic-{index:D2}.pvbak");
            File.Copy(_databasePath, path);
            File.SetCreationTimeUtc(path, oldestCreationTime.AddSeconds(index + 1));
        }

        Assert.Equal(11, Directory.GetFiles(backupDirectory, "*.pvbak").Length);

        await Assert.ThrowsAsync<BackupIntegrityException>(() => Activation().ActivateAsync(access, Password));

        Assert.True(File.Exists(healthyPath));
        Assert.Equal(12, Directory.GetFiles(backupDirectory, "*.pvbak").Length);
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
    }

    [Fact]
    public async Task ConcurrentBackupWaitsUntilMigrationBackupValidationFinishes()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        var backupDirectory = Path.Combine(_root, "backups");
        var innerBackups = new SqliteBackupService(_databasePath, backupDirectory);
        var healthy = await innerBackups.CreateAsync();
        var healthyPath = Path.Combine(backupDirectory, healthy.FileName);
        var oldestCreationTime = DateTime.UtcNow.Date;
        File.SetCreationTimeUtc(healthyPath, oldestCreationTime);

        using var access = await vault.OpenAsync(Password);
        await CorruptFirstEntryEnvelopeAsync();
        for (var index = 0; index < 10; index++)
        {
            var path = Path.Combine(backupDirectory, $"synthetic-{index:D2}.pvbak");
            File.Copy(_databasePath, path);
            File.SetCreationTimeUtc(path, oldestCreationTime.AddSeconds(index + 1));
        }

        using var operations = new ApplicationOperationCoordinator();
        var backups = new CoordinatedBackupService(innerBackups, operations);
        var validationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishValidation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restore = new TestRestoreCoordinator(async (_, _, _) =>
        {
            validationStarted.SetResult();
            await finishValidation.Task.WaitAsync(TimeSpan.FromSeconds(20));
            throw new InvalidDataException("synthetic deep validation failure");
        });

        var activation = Activation(backups, restore).ActivateAsync(access, Password);
        await validationStarted.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var concurrentBackup = backups.CreateAsync();
        await Task.Delay(150);

        Assert.False(concurrentBackup.IsCompleted);
        Assert.True(File.Exists(healthyPath));

        finishValidation.SetResult();
        await Assert.ThrowsAsync<InvalidDataException>(() => activation);
        await concurrentBackup;
    }

    [Fact]
    public async Task PreparedBackupIsDiscardedBeforeMigrationAndNeverCompleted()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        using var access = await vault.OpenAsync(Password);
        var events = new List<string>();
        var backups = new TestBackups(events, _ => Task.FromResult(new BackupDescriptor("pre-migration.pvbak", DateTimeOffset.UtcNow, 1)));
        var restore = new TestRestoreCoordinator((_, _, liveSession) =>
        {
            events.Add("validate");
            return Task.FromResult<IRestorePreparation>(new TestPreparation(
                new RestorePlan(Guid.NewGuid(), liveSession.Header.VaultId, 0, 0, 0, 0, [], []), events,
                async () => Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync())));
        });

        await Activation(backups, restore).ActivateAsync(access, Password);

        Assert.Equal(["backup", "validate", "discard", "finalize"], events);
        Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, await StoredSchemaAsync());
        Assert.False(restore.Preparation!.Completed);
        Assert.True(restore.Preparation.Disposed);
    }

    [Fact]
    public async Task ActivationDoesNotDeadlockAcrossDocumentWriteAndCoordinatedBackup()
    {
        var (vault, _, documents) = Build();
        await SeedAsync();
        using var operations = new ApplicationOperationCoordinator();
        var backupDirectory = Path.Combine(_root, "backups");
        var contentRoot = Path.Combine(_root, "data", "documents");
        var keyDerivation = new Argon2idKeyDerivationService();
        var crypto = new AesGcmCryptoService();
        var backups = new CoordinatedBackupService(new SqliteBackupService(_databasePath, backupDirectory), operations);
        var restore = new VaultRestoreCoordinator(new VaultRestoreService(_databasePath, contentRoot,
            backupDirectory, keyDerivation, crypto), backupDirectory);
        var activation = new VaultDocumentActivation(new SqliteVaultRepository(_databasePath), keyDerivation, crypto, backups, restore);
        await using var sessions = new VaultSessionManager(vault);
        var session = await sessions.UnlockAsync(Password);
        var service = new SessionDocumentService(documents, activation, operations);

        await service.ActivateAsync(session, Password).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, await StoredSchemaAsync());
        Assert.Single(Directory.GetFiles(backupDirectory, "*.pvbak"));
    }

    [Fact]
    public async Task TheMigrationIsRecordedOnceAndTheVaultIdIsChecked()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        using var access = await vault.OpenAsync(Password);
        await Activation().ActivateAsync(access, Password);

        Assert.Equal(1, await ScalarAsync<long>("SELECT COUNT(*) FROM migrations WHERE schema_version = 2;"));

        // Um cabeçalho migrado de outro cofre não entra aqui, por muito bem formado que esteja.
        var foreign = access.Header with { VaultId = Guid.NewGuid() };
        await Assert.ThrowsAnyAsync<Exception>(() => new SqliteVaultRepository(_databasePath).MigrateToDocumentsSchemaAsync(foreign));
    }

    [Fact]
    public async Task OpeningASchemaOneVaultWithoutTouchingDocumentsWritesNothing()
    {
        // O requisito que motivou a decisão: consultar uma password não pode custar a
        // compatibilidade com versões anteriores.
        var (vault, notes, documents) = Build();
        await SeedAsync();
        var before = Fingerprint();
        var filesBefore = DataFiles();

        using (var access = await vault.OpenAsync(Password))
        {
            await vault.ReadEntriesAsync(access);
            await notes.ReadNotesAsync(access);
            Assert.Empty(await documents.ReadAllAsync(access));
            Assert.False(Activation().IsActive(access));
        }

        Assert.Equal(before, Fingerprint());
        Assert.Equal(filesBefore, DataFiles());
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
        Assert.False(await TableExistsAsync("documents"));
    }

    [Fact]
    public async Task ASchemaOneVaultRefusesToStoreDocumentMetadata()
    {
        // Não basta não haver tabela: pedir para gravar tem de recusar, e recusar antes de
        // escrever seja o que for.
        var (vault, _, documents) = Build();
        await SeedAsync();
        var before = Fingerprint();

        using var access = await vault.OpenAsync(Password);
        await Assert.ThrowsAsync<VaultFormatException>(() => documents.ImportAsync(access,
            new DocumentImportRequest("recibo.pdf", "application/pdf"), new MemoryStream([1, 2, 3]), 3));

        Assert.Equal(before, Fingerprint());
    }

    [Fact]
    public async Task CancellingTheActivationLeavesTheVaultExactlyAsItWas()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        var before = Fingerprint();

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var access = await vault.OpenAsync(Password);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Activation().ActivateAsync(access, Password, cancellation.Token));

        Assert.Equal(before, Fingerprint());
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, access.Header.SchemaVersion);
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
        Assert.False(await TableExistsAsync("documents"));
    }

    [Fact]
    public async Task TheWrongMasterPasswordActivatesNothing()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        var before = Fingerprint();

        using var access = await vault.OpenAsync(Password);
        await Assert.ThrowsAnyAsync<Exception>(
            () => Activation().ActivateAsync(access, "outra-password-sintetica"u8.ToArray()));

        Assert.Equal(before, Fingerprint());
        Assert.False(await TableExistsAsync("documents"));
    }

    [Fact]
    public async Task AbortingJustBeforeTheCommitRollsBackTheTableAndTheHeaderTogether()
    {
        // O ponto de cancelamento da migração é um só, e é imediatamente antes do commit: nessa
        // altura a tabela já foi criada, o registo já foi inserido e o cabeçalho já foi
        // reescrito, tudo dentro da transação. Se a reversão não apanhasse as três coisas,
        // ficaria um cofre a dizer 2 sem tabela, ou com tabela e a dizer 1 — e o segundo é o
        // pior, porque abre e mente.
        //
        // O cabeçalho usado aqui é o da sessão com a versão subida e o embrulho por reembrulhar.
        // O que está em causa é a transação, não a criptografia, e nada disto chega a ser
        // permanente.
        var (vault, _, _) = Build();
        await SeedAsync();
        var before = Fingerprint();

        using var access = await vault.OpenAsync(Password);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var migrated = access.Header with { SchemaVersion = VaultHeaderContextCodec.DocumentsSchemaVersion };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new SqliteVaultRepository(_databasePath).MigrateToDocumentsSchemaAsync(migrated, cancellation.Token));

        Assert.Equal(before, Fingerprint());
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
        Assert.False(await TableExistsAsync("documents"));
        Assert.Equal(0, await ScalarAsync<long>("SELECT COUNT(*) FROM migrations;"));

        // E o cofre continua a abrir, com o embrulho antigo intacto.
        using var reopened = await vault.OpenAsync(Password);
        Assert.Single(await vault.ReadEntriesAsync(reopened));
    }

    [Fact]
    public async Task AVaultThatAlreadyHasAForeignDocumentsTableIsNotDeclaredMigrated()
    {
        // `CREATE TABLE IF NOT EXISTS` não olha para a forma do que já lá está. Sem a
        // verificação, este cofre passaria a declarar esquema 2 com uma tabela onde nada do que
        // se espera cabe — e a falha só apareceria à primeira importação.
        var (vault, _, _) = Build();
        await SeedAsync();
        await ExecuteAsync("CREATE TABLE documents (qualquer_coisa INTEGER);");
        var before = Fingerprint();

        using var access = await vault.OpenAsync(Password);
        await Assert.ThrowsAsync<SqliteException>(() => Activation().ActivateAsync(access, Password));

        Assert.Equal(before, Fingerprint());
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await StoredSchemaAsync());
        Assert.Equal(0, await ScalarAsync<long>("SELECT COUNT(*) FROM migrations;"));
    }

    [Fact]
    public async Task TheVaultKeyIsRewrappedAndEveryOtherEnvelopeIsUntouched()
    {
        var (vault, notes, _) = Build();
        await SeedAsync();
        var wrappedBefore = await ReadRawWrappedKeyAsync();

        using (var access = await vault.OpenAsync(Password))
            await Activation().ActivateAsync(access, Password);

        // A VEK mudou de embrulho — é a única coisa que tinha de mudar.
        Assert.NotEqual(wrappedBefore, await ReadRawWrappedKeyAsync());

        // E abre com a mesma password, e tudo o que lá estava lê-se.
        using var access2 = await vault.OpenAsync(Password);
        Assert.Single(await vault.ReadEntriesAsync(access2));
        Assert.Single(await notes.ReadNotesAsync(access2));
        Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, access2.Header.SchemaVersion);
    }

    [Fact]
    public async Task ChangingTheMasterPasswordAfterMigrationKeepsTheNewSchema()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        using (var access = await vault.OpenAsync(Password))
            await Activation().ActivateAsync(access, Password);

        var other = "outra-password-sintetica-2"u8.ToArray();
        using (var access = await vault.OpenAsync(Password))
            await vault.ChangeMasterPasswordAsync(access, Password, other);

        Assert.Equal(VaultHeaderContextCodec.DocumentsSchemaVersion, await StoredSchemaAsync());
        using var reopened = await vault.OpenAsync(other);
        Assert.Single(await vault.ReadEntriesAsync(reopened));
    }

    [Fact]
    public async Task AnOlderBuildRefusesTheMigratedVault()
    {
        // A regra que foi distribuída antes de existir esquema 2 é literalmente esta, e está
        // aqui reescrita porque o código que a continha já não existe nesta compilação. Se um dia
        // deixar de recusar, é porque a versão preparatória não estava a fazer o que se pensava.
        static bool ReleasedBuildAccepts(uint schemaVersion) => schemaVersion == 1;

        var (vault, _, _) = Build();
        await SeedAsync();
        Assert.True(ReleasedBuildAccepts(await StoredSchemaAsync()));

        using (var access = await vault.OpenAsync(Password))
            await Activation().ActivateAsync(access, Password);

        Assert.False(ReleasedBuildAccepts(await StoredSchemaAsync()));

        // E esta versão continua a recusar o que vier à frente dela.
        await SetStoredSchemaAsync(VaultHeaderContextCodec.SupportedSchemaVersion + 1);
        await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => vault.OpenAsync(Password));
    }

    [Fact]
    public async Task ActivatingTwiceIsANoOp()
    {
        var (vault, _, _) = Build();
        await SeedAsync();

        using (var access = await vault.OpenAsync(Password))
            Assert.Equal(DocumentActivationOutcome.Activated, await Activation().ActivateAsync(access, Password));

        var after = Fingerprint();

        using (var access = await vault.OpenAsync(Password))
        {
            Assert.True(Activation().IsActive(access));
            Assert.Equal(DocumentActivationOutcome.AlreadyActive, await Activation().ActivateAsync(access, Password));
            Assert.Equal(DocumentActivationOutcome.AlreadyActive, await Activation().ActivateAsync(access, Password));
        }

        Assert.Equal(after, Fingerprint());
        Assert.Equal(1, await ScalarAsync<long>("SELECT COUNT(*) FROM migrations;"));
    }

    [Fact]
    public async Task RepeatingTheMigrationDirectlyOnTheRepositoryIsAlsoANoOp()
    {
        var (vault, _, _) = Build();
        await SeedAsync();
        using var access = await vault.OpenAsync(Password);
        await Activation().ActivateAsync(access, Password);

        var header = access.Header;
        var after = Fingerprint();
        Assert.False(await new SqliteVaultRepository(_databasePath).MigrateToDocumentsSchemaAsync(header));
        Assert.Equal(after, Fingerprint());
    }

    private (VaultService Vault, VaultNoteService Notes, VaultDocumentService Documents) Build()
    {
        var repository = new SqliteVaultRepository(_databasePath);
        var crypto = new AesGcmCryptoService();
        var store = new DocumentContentStore(Path.Combine(_root, "data", "documents"), crypto);
        return (new VaultService(repository, new Argon2idKeyDerivationService(), crypto),
            new VaultNoteService(repository, crypto),
            new VaultDocumentService(repository, store, crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter()));
    }

    private VaultDocumentActivation Activation()
    {
        var backupDirectory = Path.Combine(_root, "backups");
        var contentRoot = Path.Combine(_root, "data", "documents");
        var keyDerivation = new Argon2idKeyDerivationService();
        var crypto = new AesGcmCryptoService();
        var backupService = new SqliteBackupService(_databasePath, backupDirectory);
        var restore = new VaultRestoreCoordinator(
            new VaultRestoreService(_databasePath, contentRoot, backupDirectory, keyDerivation, crypto), backupDirectory);
        return new VaultDocumentActivation(new SqliteVaultRepository(_databasePath), keyDerivation, crypto,
            backupService, restore);
    }

    private VaultDocumentActivation Activation(IPreMigrationBackupService backups, IVaultRestoreCoordinator restore) =>
        new(new SqliteVaultRepository(_databasePath), new Argon2idKeyDerivationService(),
            new AesGcmCryptoService(), backups, restore);

    private sealed class TestBackups(List<string> events,
        Func<CancellationToken, Task<BackupDescriptor>> create) : IBackupService, IPreMigrationBackupService
    {
        public Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BackupDescriptor>>([]);

        public Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default)
        {
            events.Add("backup");
            return create(cancellationToken);
        }

        public async Task<BackupDescriptor> CreateAndValidateAsync(
            Func<BackupDescriptor, CancellationToken, Task> validateAsync,
            CancellationToken cancellationToken = default)
        {
            var backup = await CreateAsync(cancellationToken);
            await validateAsync(backup, cancellationToken);
            events.Add("finalize");
            return backup;
        }

        public Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class TestRestoreCoordinator(
        Func<string, ReadOnlyMemory<byte>, VaultAccess, Task<IRestorePreparation>> prepare) : IVaultRestoreCoordinator
    {
        public TestPreparation? Preparation { get; private set; }

        public Task<IRestorePreparation> PrepareAsync(string fileName, string masterPassword,
            IProgress<RestoreProgress>? progress, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async Task<IRestorePreparation> PrepareForValidationAsync(string fileName,
            ReadOnlyMemory<byte> masterPassword, VaultAccess liveSession, CancellationToken cancellationToken)
        {
            var result = await prepare(fileName, masterPassword, liveSession);
            Preparation = result as TestPreparation;
            return result;
        }
    }

    private sealed class TestPreparation(RestorePlan plan, List<string> events, Func<Task> onDispose) : IRestorePreparation
    {
        public RestorePlan Plan => plan;
        public bool CanRecordPartialRestore => false;
        public bool Completed { get; private set; }
        public bool Disposed { get; private set; }

        public Task<RestoreOutcome> CompleteAsync(bool allowPartial, CancellationToken cancellationToken)
        {
            Completed = true;
            throw new InvalidOperationException("A validação pré-migração nunca pode promover o restauro.");
        }

        public async ValueTask DisposeAsync()
        {
            Disposed = true;
            events.Add("discard");
            await onDispose();
        }
    }

    private async Task<(Guid EntryId, Guid NoteId)> SeedAsync()
    {
        var (vault, notes, _) = Build();
        await vault.CreateAsync(Password);
        using var access = await vault.OpenAsync(Password);
        var entry = await vault.CreateEntryAsync(access, new LoginEntry(Guid.NewGuid(), "conta", "utilizador",
            "segredo-sintetico", "", "", null, [], false, 0));
        var note = await notes.CreateNoteAsync(access, new Note(Guid.Empty, "Runbook", "conteúdo sintético",
            null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        return (entry.Id, note.Id);
    }

    private async Task<SqliteConnection> OpenRawAsync(bool writable = false)
    {
        SqliteConnection.ClearAllPools();
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = writable ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await connection.OpenAsync();
        return connection;
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = await OpenRawAsync();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)Convert.ChangeType(await command.ExecuteScalarAsync(), typeof(T))!;
    }

    private async Task<uint> StoredSchemaAsync() =>
        (uint)await ScalarAsync<long>("SELECT schema_version FROM vault_header WHERE singleton = 1;");

    private static async Task<uint> SchemaAtAsync(string databasePath)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await connection.OpenAsync();
        await using (connection)
        {
            var command = connection.CreateCommand();
            command.CommandText = "SELECT schema_version FROM vault_header WHERE singleton = 1;";
            return (uint)Convert.ToInt64(await command.ExecuteScalarAsync());
        }
    }

    private async Task SetStoredSchemaAsync(uint version)
    {
        await using var connection = await OpenRawAsync(writable: true);
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE vault_header SET schema_version = $v WHERE singleton = 1;";
        command.Parameters.AddWithValue("$v", version);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<bool> TableExistsAsync(string name)
    {
        await using var connection = await OpenRawAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", name);
        return await command.ExecuteScalarAsync() is not null;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await OpenRawAsync(writable: true);
        var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private Task<string> ReadRawEntriesAsync() => ReadRawBlobsAsync("SELECT envelope FROM entries ORDER BY entry_id;");
    private Task<string> ReadRawNotesAsync() => ReadRawBlobsAsync("SELECT envelope FROM notes ORDER BY note_id;");
    private Task<string> ReadRawWrappedKeyAsync() => ReadRawBlobsAsync("SELECT wrapped_vault_key FROM vault_header;");

    private async Task<string> ReadRawSecurityAsync() =>
        await TableExistsAsync("vault_security") ? await ReadRawBlobsAsync("SELECT metadata FROM vault_security;") : "<sem tabela>";

    private async Task<string> ReadRawBlobsAsync(string sql)
    {
        await using var connection = await OpenRawAsync();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var parts = new List<string>();
        while (await reader.ReadAsync())
        {
            if (reader.IsDBNull(0)) { parts.Add("<null>"); continue; }
            var length = reader.GetBytes(0, 0, null, 0, 0);
            var bytes = new byte[length];
            reader.GetBytes(0, 0, bytes, 0, bytes.Length);
            parts.Add(Convert.ToHexString(bytes));
        }
        return string.Join('|', parts);
    }

    private async Task CorruptFirstEntryEnvelopeAsync()
    {
        await using var connection = await OpenRawAsync(writable: true);
        var read = connection.CreateCommand();
        read.CommandText = "SELECT entry_id, envelope FROM entries ORDER BY entry_id LIMIT 1";
        byte[] id;
        byte[] envelope;
        await using (var reader = await read.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            id = (byte[])reader[0];
            envelope = (byte[])reader[1];
        }

        envelope[^1] ^= 0x01;
        var update = connection.CreateCommand();
        update.CommandText = "UPDATE entries SET envelope = $envelope WHERE entry_id = $id";
        update.Parameters.AddWithValue("$envelope", envelope);
        update.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, await update.ExecuteNonQueryAsync());
    }

    private string Fingerprint()
    {
        SqliteConnection.ClearAllPools();
        using var stream = File.OpenRead(_databasePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private string[] DataFiles() =>
        [.. Directory.GetFiles(Path.GetDirectoryName(_databasePath)!).Select(Path.GetFileName).OrderBy(name => name)!];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
