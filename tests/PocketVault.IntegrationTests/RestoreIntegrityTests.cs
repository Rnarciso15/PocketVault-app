// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Backups;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Fase 5.1: um restauro nunca substitui um cofre saudável sem evidência de que a cópia preparada
/// se lê por inteiro. Cada tipo de registo cifrado do inventário é estragado à parte — um byte do
/// texto cifrado, dentro de uma base de dados que continua estruturalmente válida — e o restauro
/// tem de recusar antes de promover, deixando o cofre atual byte a byte igual e sem cópia
/// pré-restauro. Só cofres sintéticos, debaixo da pasta de saída dos testes.
/// </summary>
public sealed class RestoreIntegrityTests : IDisposable
{
    private static readonly byte[] Password = "synthetic-integrity-password"u8.ToArray();
    private static readonly ICryptoService Crypto = new AesGcmCryptoService();
    private static readonly IKeyDerivationService Derivation = new CheapDerivation();

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".restore-integrity", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AValidBackupWithEveryKindOfRecordRestores()
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        await vault.AddEntryAsync("depois-do-backup");

        await using (var session = await vault.Restore().PrepareAsync(backup, Password))
        {
            var outcome = await session.CompleteAsync(allowPartial: false);
            Assert.NotNull(outcome.PreservedBackupName);
        }

        await vault.ReopenAsync();
        Assert.DoesNotContain("depois-do-backup", await vault.EntryNamesAsync());
        Assert.Equal(3, (await vault.EntryNamesAsync()).Length);
        Assert.Equal(2, (await new VaultNoteService(vault.Repository, Crypto).ReadNotesAsync(vault.Access)).Count);
        Assert.Single(await vault.Documents.ReadAllAsync(vault.Access));
        Assert.NotNull(await vault.Security.ReadTotpAsync(vault.Access.Header, vault.Access.VaultKey.ToArray()));
    }

    public static TheoryData<string> DamagedRecordKinds => ["entries", "notes", "documents", "private", "totp"];

    [Theory]
    [MemberData(nameof(DamagedRecordKinds))]
    public async Task ACorruptedCiphertextOfAnyKindIsRefusedBeforeAnythingIsPromoted(string kind)
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        CorruptRecord(backup, kind);
        var before = vault.Snapshot();

        var refusal = await Assert.ThrowsAsync<BackupIntegrityException>(() => vault.Restore().PrepareAsync(backup, Password));

        Assert.Contains(refusal.RecordKind, ExpectedKind(kind));
        vault.AssertUntouched(before);
    }

    [Fact]
    public async Task ACorruptedHeaderIsRefusedAndPromotesNothing()
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        Update(backup, connection =>
        {
            var key = (byte[])Scalar(connection, "SELECT wrapped_vault_key FROM vault_header WHERE singleton = 1")!;
            key[^1] ^= 0x01;
            Execute(connection, "UPDATE vault_header SET wrapped_vault_key = $v WHERE singleton = 1", key);
        });
        var before = vault.Snapshot();

        // A chave embrulhada não autentica: é indistinguível de uma password errada, e é tratada como tal.
        await Assert.ThrowsAsync<VaultAuthenticationException>(() => vault.Restore().PrepareAsync(backup, Password));
        vault.AssertUntouched(before);
    }

    [Fact]
    public async Task StructuralSqliteCorruptionIsRefusedAndPromotesNothing()
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        var bytes = File.ReadAllBytes(backup);
        for (var i = 4096; i < 4096 + 12; i++) bytes[i] = 0xFF;
        File.WriteAllBytes(backup, bytes);
        var before = vault.Snapshot();

        await Assert.ThrowsAsync<FullBackupFormatException>(() => vault.Restore().PrepareAsync(backup, Password));
        vault.AssertUntouched(before);
    }

    [Fact]
    public async Task TheWrongPasswordPromotesNothing()
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        var before = vault.Snapshot();

        await Assert.ThrowsAsync<VaultAuthenticationException>(() => vault.Restore().PrepareAsync(backup, "outra-password-sintetica"u8.ToArray()));
        vault.AssertUntouched(before);
    }

    /// <summary>Cancelar a meio da verificação dos registos não promove nada e não deixa a preparação para trás.</summary>
    [Fact]
    public async Task CancellingDuringValidationPromotesNothing()
    {
        using var vault = await RichVaultAsync(extraEntries: 200);
        var backup = await vault.BackupAsync();
        var before = vault.Snapshot();
        using var cancellation = new CancellationTokenSource();
        var progress = new Inline(value => { if (value.Phase == RestorePhase.Verifying && value.BytesDone >= 50) cancellation.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vault.Restore().PrepareAsync(backup, Password, null, progress, cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        vault.AssertUntouched(before);
    }

    /// <summary>
    /// Uma falha a meio da validação (a revogação da sessão viva enquanto se verificam registos)
    /// também não promove nada.
    /// </summary>
    [Fact]
    public async Task AFailureDuringValidationPromotesNothing()
    {
        using var vault = await RichVaultAsync(extraEntries: 50);
        var backup = await vault.BackupAsync();
        CorruptRecord(backup, "notes");
        var before = vault.Snapshot();
        var verifiedBeforeFailure = 0L;
        var progress = new Inline(value => { if (value.Phase == RestorePhase.Verifying) verifiedBeforeFailure = value.BytesDone; });

        await Assert.ThrowsAsync<BackupIntegrityException>(() => vault.Restore().PrepareAsync(backup, Password, null, progress));

        Assert.True(verifiedBeforeFailure >= 53, $"verificados {verifiedBeforeFailure}");
        vault.AssertUntouched(before);
    }

    /// <summary>
    /// A troca falha depois de a cópia pré-restauro existir (o ficheiro do cofre está preso por
    /// outro processo): o cofre atual fica igual, a cópia pré-restauro fica, e a preparação sai.
    /// </summary>
    [Fact]
    public async Task AFailedSwapAfterThePreRestoreCopyLeavesTheLiveVaultAsItWas()
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        var before = vault.Snapshot();

        await using var session = await vault.Restore().PrepareAsync(backup, Password);
        Exception? failure;
        using (new FileStream(vault.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            failure = await Record.ExceptionAsync(() => session.CompleteAsync(allowPartial: false));

        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.GetType().Name ?? "a troca não falhou");
        Assert.Equal(before.Database, vault.DatabaseFingerprint());
        Assert.Single(Directory.EnumerateFiles(vault.BackupDirectory, "pre-restore-*.pvbak"));
        await session.DisposeAsync();
        Assert.Empty(Directory.EnumerateDirectories(vault.DataDirectory, ".restore-*"));
        await vault.ReopenAsync();
        Assert.Equal(3, (await vault.EntryNamesAsync()).Length);
    }

    /// <summary>A cópia pré-restauro sobrevive a mais de dez backups e às regras diária e semanal.</summary>
    [Fact]
    public async Task PreRestoreCopiesSurviveNormalRetention()
    {
        using var vault = await RichVaultAsync();
        var backup = await vault.BackupAsync();
        await using (var session = await vault.Restore().PrepareAsync(backup, Password))
            await session.CompleteAsync(allowPartial: false);
        var preRestore = Assert.Single(Directory.EnumerateFiles(vault.BackupDirectory, "pre-restore-*.pvbak"));
        // Um backup normal e a cópia pré-restauro, com a mesma idade: fora das janelas diária (5 dias)
        // e semanal (4 semanas) e atrás dos dez mais recentes.
        await vault.ReopenAsync();
        var service = new SqliteBackupService(vault.DatabasePath, vault.BackupDirectory);
        var oldNormal = Path.Combine(vault.BackupDirectory, (await service.CreateAsync()).FileName);
        File.SetCreationTimeUtc(oldNormal, DateTime.UtcNow.AddDays(-90));
        File.SetCreationTimeUtc(preRestore, DateTime.UtcNow.AddDays(-90));

        // Catorze backups espalhados pelas últimas seis semanas: cinco dias e quatro semanas mais recentes
        // do que as duas cópias antigas, e mais de dez ficheiros mais novos.
        for (var i = 13; i >= 0; i--)
        {
            var created = Path.Combine(vault.BackupDirectory, (await service.CreateAsync()).FileName);
            File.SetCreationTimeUtc(created, DateTime.UtcNow.AddDays(-3 * i));
        }
        await service.CreateAsync();

        Assert.False(File.Exists(oldNormal), "a retenção normal não correu: o teste não prova nada");
        Assert.True(File.Exists(preRestore));
    }

    [Fact]
    public async Task InvalidBackupDoesNotDisplaceAnOlderValidatedRecoveryPoint()
    {
        using var vault = await RichVaultAsync();
        var service = new SqliteBackupService(vault.DatabasePath, vault.BackupDirectory);
        var createdAt = DateTime.UtcNow;
        var backups = new List<string>();

        for (var i = 0; i < 10; i++)
        {
            var descriptor = await service.CreateAsync();
            var path = Path.Combine(vault.BackupDirectory, descriptor.FileName);
            backups.Add(path);
            var ageInDays = i switch
            {
                0 => 60,
                <= 5 => i - 1,
                6 => 8,
                7 => 15,
                8 => 22,
                _ => 29
            };
            File.SetCreationTimeUtc(path, createdAt.AddDays(-ageInDays));
        }

        var olderValidatedBackup = backups[0];
        var invalidBackup = Path.Combine(vault.BackupDirectory, "untrusted.pvbak");
        await File.WriteAllTextAsync(invalidBackup, "not a SQLite database");
        File.SetCreationTimeUtc(invalidBackup, createdAt.AddMinutes(1));

        await service.RestoreAsync(Path.GetFileName(olderValidatedBackup), confirmed: true);

        Assert.True(File.Exists(olderValidatedBackup), "a backup inválida não pode ocupar uma vaga e causar a remoção de uma cópia validada");
        Assert.True(File.Exists(invalidBackup), "a retenção automática não deve apagar ficheiros que não validou");
    }

    [Fact]
    public void PreRestorePrefixRecognitionIsLimitedToExactPrefix()
    {
        Assert.True(SqliteBackupService.IsPreRestore("pre-restore-0123.pvbak"));
        Assert.True(SqliteBackupService.IsPreRestore(Path.Combine("x", "PRE-RESTORE-abc.pvbak")));
        Assert.False(SqliteBackupService.IsPreRestore("backup-0123.pvbak"));
        Assert.False(SqliteBackupService.IsPreRestore("backup-pre-restore-0123.pvbak"));
    }

    private static string ExpectedKind(string kind) => kind switch
    {
        "entries" => "entrada",
        "notes" => "nota",
        "documents" => "documento",
        "private" => "metadados privados",
        "totp" => "segundo fator",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Muda um byte do texto cifrado (a última posição, na etiqueta) de um registo, e só um.</summary>
    private static void CorruptRecord(string backup, string kind) => Update(backup, connection =>
    {
        switch (kind)
        {
            case "entries": FlipLastByte(connection, "entries", "entry_id"); break;
            case "notes": FlipLastByte(connection, "notes", "note_id"); break;
            case "documents": FlipLastByte(connection, "documents", "document_id"); break;
            case "private":
            case "totp":
                var json = (byte[])Scalar(connection, "SELECT metadata FROM vault_security WHERE singleton = 1")!;
                var metadata = JsonSerializer.Deserialize<VaultSecurityMetadata>(json)!;
                var target = kind == "private" ? metadata.PrivateEnvelope! : metadata.TotpEnvelope!;
                var payload = target.Payload;
                payload[^1] ^= 0x01;
                metadata = kind == "private"
                    ? metadata with { PrivateEnvelope = target with { Payload = payload } }
                    : metadata with { TotpEnvelope = target with { Payload = payload } };
                Execute(connection, "UPDATE vault_security SET metadata = $v WHERE singleton = 1", JsonSerializer.SerializeToUtf8Bytes(metadata));
                break;
        }
    });

    private static void FlipLastByte(SqliteConnection connection, string table, string idColumn)
    {
        var command = connection.CreateCommand();
        command.CommandText = $"SELECT {idColumn}, envelope FROM {table} ORDER BY {idColumn} LIMIT 1";
        byte[] id, envelope;
        using (var reader = command.ExecuteReader())
        {
            Assert.True(reader.Read(), $"sem linhas em {table}");
            id = (byte[])reader[0];
            envelope = (byte[])reader[1];
        }
        envelope[^1] ^= 0x01;
        var update = connection.CreateCommand();
        update.CommandText = $"UPDATE {table} SET envelope = $v WHERE {idColumn} = $id";
        update.Parameters.AddWithValue("$v", envelope);
        update.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, update.ExecuteNonQuery());
    }

    private static void Update(string database, Action<SqliteConnection> change)
    {
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            connection.Open();
            change(connection);
        }
        SqliteConnection.ClearAllPools();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql, byte[] value)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$v", value);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private async Task<SyntheticVault> RichVaultAsync(int extraEntries = 0)
    {
        var vault = new SyntheticVault(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        await vault.CreateAsync();
        for (var i = 0; i < 3; i++) await vault.AddEntryAsync($"conta-{i}");
        for (var i = 0; i < extraEntries; i++) await vault.AddEntryAsync($"extra-{i:D4}");
        var notes = new VaultNoteService(vault.Repository, Crypto);
        for (var i = 0; i < 2; i++)
            await notes.CreateNoteAsync(vault.Access, new Note(Guid.Empty, $"nota-{i}", "conteúdo sintético", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        await vault.Documents.ImportAsync(vault.Access, new DocumentImportRequest("contrato-sintetico.pdf", "application/pdf"), new MemoryStream(new byte[3000]), 3000);
        var key = vault.Access.VaultKey.ToArray();
        try
        {
            await vault.Security.EnrolTotpAsync(vault.Access.Header, key, RandomNumberGenerator.GetBytes(20), TotpParameters.Default);
            var store = new VaultPrivateMetadataStore(vault.Repository, Crypto);
            var current = await store.ReadAsync(vault.Access.Header, key);
            await store.WriteAsync(vault.Access.Header, key, current);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        return vault;
    }

    private sealed class SyntheticVault : IDisposable
    {
        private VaultAccess? _access;

        public SyntheticVault(string root)
        {
            DataDirectory = Path.Combine(root, "data");
            DatabasePath = Path.Combine(DataDirectory, "vault.db");
            ContentRoot = Path.Combine(DataDirectory, "documents");
            BackupDirectory = Path.Combine(root, "backups");
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(BackupDirectory);
        }

        public string DataDirectory { get; }
        public string DatabasePath { get; }
        public string ContentRoot { get; }
        public string BackupDirectory { get; }
        public VaultAccess Access => _access ?? throw new InvalidOperationException();
        public SqliteVaultRepository Repository => new(DatabasePath);
        public VaultDocumentService Documents => new(Repository, new DocumentContentStore(ContentRoot, Crypto), Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter());
        public VaultSecurityService Security => new(Repository, Derivation, Crypto, new MfaKeyDerivationService(), new RecoveryKeyService());

        public async Task CreateAsync()
        {
            var vault = new VaultService(Repository, Derivation, Crypto);
            _ = await new MfaVaultService(vault, Repository, Derivation, Security, new RecoveryKeyService()).CreateWithRecoveryAsync(Password);
            _access = await vault.OpenAsync(Password);
            await DocumentActivationFactory.Create(Repository, Derivation, Crypto, ContentRoot).ActivateAsync(_access, Password);
            _access.Dispose();
            _access = await vault.OpenAsync(Password);
        }

        public async Task ReopenAsync()
        {
            _access?.Dispose();
            SqliteConnection.ClearAllPools();
            _access = await new VaultService(Repository, Derivation, Crypto).OpenAsync(Password);
        }

        public Task AddEntryAsync(string name) => new VaultService(Repository, Derivation, Crypto).CreateEntryAsync(Access,
            new LoginEntry(Guid.NewGuid(), name, "utilizador", "segredo-sintetico", "", "", null, [], false, 0));

        public async Task<string[]> EntryNamesAsync() =>
            [.. (await new VaultService(Repository, Derivation, Crypto).ReadEntriesAsync(Access)).Select(entry => entry.Name).Order()];

        public async Task<string> BackupAsync()
        {
            SqliteConnection.ClearAllPools();
            var descriptor = await new SqliteBackupService(DatabasePath, BackupDirectory).CreateAsync();
            return Path.Combine(BackupDirectory, descriptor.FileName);
        }

        public VaultRestoreService Restore() => new(DatabasePath, ContentRoot, BackupDirectory, Derivation, Crypto);

        public string DatabaseFingerprint()
        {
            SqliteConnection.ClearAllPools();
            using var stream = File.OpenRead(DatabasePath);
            return Convert.ToHexString(SHA256.HashData(stream));
        }

        public (string Database, string[] Backups, string[] Content) Snapshot() =>
            (DatabaseFingerprint(), [.. Directory.EnumerateFiles(BackupDirectory).Select(Path.GetFileName).Order()!],
             [.. Directory.EnumerateFiles(ContentRoot, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(ContentRoot, f)).Order()]);

        /// <summary>O cofre atual byte a byte igual, sem cópia pré-restauro nova, sem conteúdo novo e sem preparação deixada.</summary>
        public void AssertUntouched((string Database, string[] Backups, string[] Content) before)
        {
            Assert.Equal(before.Database, DatabaseFingerprint());
            Assert.Equal<string>(before.Backups, Directory.EnumerateFiles(BackupDirectory).Select(f => Path.GetFileName(f)).Order().ToArray());
            Assert.Empty(Directory.EnumerateFiles(BackupDirectory, "pre-restore-*"));
            Assert.Equal<string>(before.Content, Directory.EnumerateFiles(ContentRoot, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(ContentRoot, f)).Order().ToArray());
            Assert.Empty(Directory.EnumerateDirectories(DataDirectory, ".restore-*"));
        }

        public void Dispose() => _access?.Dispose();
    }

    private sealed class Inline(Action<RestoreProgress> report) : IProgress<RestoreProgress>
    {
        public void Report(RestoreProgress value) => report(value);
    }

    private sealed class CheapDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            var material = new byte[password.Length + salt.Length];
            password.CopyTo(material);
            salt.CopyTo(material.AsSpan(password.Length));
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength, salt.ToArray(), "testes"u8.ToArray());
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
    }
}
