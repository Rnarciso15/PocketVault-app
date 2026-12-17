// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Notes against a real SQLite vault in a temporary directory. Synthetic data only; nothing
/// here touches a real vault or a removable volume.
/// </summary>
public sealed class VaultNotePersistenceTests : IDisposable
{
    private readonly string _directory = Path.Combine(AppContext.BaseDirectory, "tmp", "PocketVaultNoteTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task NotesRoundTripWithOptimisticConcurrency()
    {
        var (_, vault, notes) = CreateVault("notes.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            using var access = await vault.OpenAsync(password);

            var created = await notes.CreateNoteAsync(access, Note("Runbook", "# Passo 1\n\n```kql\nSecurityEvent | take 10\n```"));
            var read = await notes.ReadNoteAsync(access, created.Id);

            Assert.NotNull(read);
            Assert.Equal("Runbook", read.Title);
            Assert.Contains("SecurityEvent | take 10", read.Content);

            var updated = await notes.UpdateNoteAsync(access, read with { Content = read.Content + "\n\nlinha nova" });
            Assert.Contains("linha nova", updated.Content);

            // A stale revision must lose, exactly as it does for entries.
            await Assert.ThrowsAsync<VaultConcurrencyException>(() => notes.UpdateNoteAsync(access, read with { Title = "Obsoleto" }));

            await notes.DeleteNoteAsync(access, updated.Id, updated.Revision);
            Assert.Empty(await notes.ReadNotesAsync(access));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task AVaultThatNeverHeldANoteStillOpensAndReportsNone()
    {
        // The notes table is created on demand. A vault written before notes existed has no
        // such table, and reading must answer "none" rather than fail.
        var (_, vault, notes) = CreateVault("empty.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            using var access = await vault.OpenAsync(password);
            Assert.Empty(await notes.ReadNotesAsync(access));
            Assert.Null(await notes.ReadNoteAsync(access, Guid.NewGuid()));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ANoteCannotBeTransplantedIntoAnotherVault()
    {
        var passwordA = "synthetic password A"u8.ToArray();
        var passwordB = "synthetic password B"u8.ToArray();
        try
        {
            var (repositoryA, vaultA, notesA) = CreateVault("a.db");
            var (repositoryB, vaultB, notesB) = CreateVault("b.db");
            await vaultA.CreateAsync(passwordA);
            await vaultB.CreateAsync(passwordB);

            using var accessA = await vaultA.OpenAsync(passwordA);
            using var accessB = await vaultB.OpenAsync(passwordB);
            var created = await notesA.CreateNoteAsync(accessA, Note("Segredo", "conteúdo sintético"));

            var stored = Assert.Single(await repositoryA.ReadNotesAsync());
            await repositoryB.CreateNoteAsync(stored);

            // The vault id is authenticated in the envelope context, so B rejects A's note.
            await Assert.ThrowsAnyAsync<Exception>(() => notesB.ReadNoteAsync(accessB, created.Id));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordA);
            CryptographicOperations.ZeroMemory(passwordB);
        }
    }

    [Fact]
    public async Task ANoteEnvelopeCannotBeReadAsAnEntry()
    {
        // The purpose byte is authenticated. Presenting a note's envelope in the entries table
        // must not decrypt as a password, or the two record types would be interchangeable.
        var (repository, vault, notes) = CreateVault("purpose.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            using var access = await vault.OpenAsync(password);
            var created = await notes.CreateNoteAsync(access, Note("Nota", "texto sintético"));

            var stored = Assert.Single(await repository.ReadNotesAsync());
            await repository.CreateEntryAsync(new EncryptedEntry(stored.NoteId, stored.Revision, stored.Envelope));

            await Assert.ThrowsAnyAsync<Exception>(() => vault.ReadEntriesAsync(access));
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task TheStoredEnvelopeRevealsNeitherTitleNorContent()
    {
        var (repository, vault, notes) = CreateVault("opaque.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            using var access = await vault.OpenAsync(password);
            await notes.CreateNoteAsync(access, Note("TituloMuitoDistintivo", "ConteudoMuitoDistintivo"));

            var stored = Assert.Single(await repository.ReadNotesAsync());
            var bytes = System.Text.Encoding.UTF8.GetString(stored.Envelope);

            Assert.DoesNotContain("TituloMuitoDistintivo", bytes, StringComparison.Ordinal);
            Assert.DoesNotContain("ConteudoMuitoDistintivo", bytes, StringComparison.Ordinal);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task PaddingHidesTheDifferenceBetweenTwoShortNotes()
    {
        // Two notes of very different length inside the same bucket must produce envelopes of
        // the same size, or the file leaks how much someone wrote.
        var (repository, vault, notes) = CreateVault("padding.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            using var access = await vault.OpenAsync(password);
            await notes.CreateNoteAsync(access, Note("A", "curta"));
            await notes.CreateNoteAsync(access, Note("B", new string('x', 200)));

            var stored = await repository.ReadNotesAsync();
            Assert.Equal(2, stored.Count);
            Assert.Equal(stored[0].Envelope.Length, stored[1].Envelope.Length);
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    [Fact]
    public async Task ARevokedSessionCannotWriteANote()
    {
        // Security invariant 16 applies to notes exactly as it does to entries.
        var (repository, vault, notes) = CreateVault("revoked.db");
        var password = "synthetic master password"u8.ToArray();
        try
        {
            await vault.CreateAsync(password);
            var access = await vault.OpenAsync(password);
            access.Revoke();

            await Assert.ThrowsAsync<VaultLockedException>(() => notes.CreateNoteAsync(access, Note("Nunca", "não deve chegar ao disco")));
            Assert.Empty(await repository.ReadNotesAsync());
        }
        finally { CryptographicOperations.ZeroMemory(password); }
    }

    private (SqliteVaultRepository Repository, VaultService Vault, VaultNoteService Notes) CreateVault(string name)
    {
        Directory.CreateDirectory(_directory);
        var repository = new SqliteVaultRepository(Path.Combine(_directory, name));
        var crypto = new AesGcmCryptoService();
        return (repository, new VaultService(repository, new Argon2idKeyDerivationService(), crypto), new VaultNoteService(repository, crypto));
    }

    private static Note Note(string title, string content) =>
        new(Guid.Empty, title, content, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) TestDirectory.Delete(_directory); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
