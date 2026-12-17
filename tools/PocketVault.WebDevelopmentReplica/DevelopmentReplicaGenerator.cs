// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.WebDevelopmentReplica;

/// <summary>
/// Creates an encrypted-only development fixture through the same <see cref="VaultService"/>
/// and codecs used by Desktop. Synthetic plaintext exists only while this tool runs.
/// </summary>
public static class DevelopmentReplicaGenerator
{
    /// <summary>Autorização exclusiva desta ferramenta de geração de dados sintéticos.</summary>
    public const string SyntheticPassword = "PocketVault-Web-Development-Only-2026!";
    public const int ExpectedEntryCount = 12;
    public const int ExpectedNoteCount = 4;

    private static readonly SyntheticEntry[] Entries =
    [
        new("Atlas Workspace", "atlas.user@example.test", "Synthetic-Atlas-Password-01!", "https://atlas-workspace.example.test", "Synthetic workspace account.", "Work", true),
        new("Northstar Cloud", "northstar@example.test", "Synthetic-Northstar-Password-02!", "https://northstar-cloud.example.test", "Development cloud tenancy.", "Work", false),
        new("Aurora Mail", "aurora.mail@example.test", "Synthetic-Aurora-Password-03!", "https://aurora-mail.example.test", "Short synthetic mail note.", "Email", true),
        new("Nebula Storage", "storage@example.test", "Synthetic-Nebula-Password-04!", "https://nebula-storage.example.test", "", "Storage", false),
        new("Quartz Admin", "admin@example.test", "Synthetic-Quartz-Password-05!", "https://quartz-admin.example.test", "Administrative test account; never a real service.", "Admin", true),
        new("Lighthouse", "lighthouse@example.test", "Synthetic-Lighthouse-Password-06!", "https://lighthouse.example.test", "Synthetic visual validation entry.", "Personal", false),
        new("Synthetic Banking Demo", "demo.customer@example.test", "Synthetic-Banking-Password-07!", "https://synthetic-banking.example.test", "This is a fictional banking demonstration only.", "Finance", true),
        new("Development Router", "router-admin@example.test", "Synthetic-Router-Password-08!", "https://development-router.example.test", "Local development router placeholder.", "Infrastructure", false),
        new("Example Streaming", "viewer@example.test", "Synthetic-Streaming-Password-09!", "https://example-streaming.example.test", "Synthetic streaming subscription for layout testing.", "Entertainment", false),
        new("Test Forum", "forum.member@example.test", "Synthetic-Forum-Password-10!", "https://test-forum.example.test", "Longer synthetic note used only to exercise detail-panel wrapping and scrolling. It contains no account, token, or personal information.", "Community", false),
        new("Homelab Demo", "", "Synthetic-Homelab-Password-11!", "https://homelab-demo.example.test", "Development-only homelab example.", "Infrastructure", true),
        new("Very Long Synthetic Service Name For Layout Testing", "long-name@example.test", "Synthetic-Long-Password-12!", "https://very-long-synthetic-service-name-for-layout-testing.example.test", "A deliberately longer synthetic note verifies the existing read-only layout without adding UI behavior.", "Testing", false)
    ];

    private static readonly SyntheticNote[] Notes =
    [
        new("Plano de desenvolvimento", "# Desenvolvimento\n\nEsta nota é sintética e usa **Markdown**.", "Work"),
        new("Lista pessoal", "- exercício\n- leitura\n- descanso", "Personal"),
        new("Notas Unicode", "Olá, café, 東京 e uma lista de verificação.\n\n```json\n{\"synthetic\":true}\n```", null),
        new("Runbook sintético", "## Recuperação\n\nNenhum dado real é usado neste ficheiro.", "Infrastructure")
    ];

    public static async Task WriteAsync(string outputPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var json = await GenerateJsonAsync(cancellationToken);
        var fullPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath) ?? throw new ArgumentException("An output directory is required.", nameof(outputPath)));
        await File.WriteAllBytesAsync(fullPath, json, cancellationToken);
        CryptographicOperations.ZeroMemory(json);
    }

    public static async Task<byte[]> GenerateJsonAsync(CancellationToken cancellationToken = default)
    {
        var repository = new InMemoryVaultRepository();
        var service = new VaultService(
            repository,
            new Argon2idKeyDerivationService(),
            new AesGcmCryptoService());
        var password = Encoding.UTF8.GetBytes(SyntheticPassword);
        VaultAccess? access = null;

        try
        {
            await service.CreateAsync(password, cancellationToken);
            access = await service.OpenAsync(password, cancellationToken);
            var notes = new VaultNoteService(repository, new AesGcmCryptoService());

            for (var index = 0; index < Entries.Length; index++)
            {
                var item = Entries[index];
                await service.CreateEntryAsync(
                    access,
                    new LoginEntry(
                        Guid.NewGuid(), item.Name, item.Username, item.Password, item.Url,
                        item.Notes, item.Category, [], item.IsFavorite, 0),
                    cancellationToken);
            }

            foreach (var item in Notes)
            {
                var now = DateTimeOffset.UnixEpoch.AddDays(20_000 + item.Title.Length);
                await notes.CreateNoteAsync(
                    access,
                    new Note(Guid.NewGuid(), item.Title, item.Content, item.Category, now, now),
                    cancellationToken);
            }

            return Serialize(repository.Header, repository.Entries, repository.Notes);
        }
        finally
        {
            access?.Revoke();
            CryptographicOperations.ZeroMemory(password);
            repository.Dispose();
        }
    }

    public static IReadOnlyList<string> KnownPlaintextFragments => Entries
        .SelectMany(entry => new[] { entry.Name, entry.Username, entry.Password, entry.Url, entry.Notes })
        .Where(value => !string.IsNullOrEmpty(value))
        .ToArray();

    public static IReadOnlyList<string> KnownNotePlaintextFragments => Notes
        .SelectMany(note => new[] { note.Title, note.Content, note.Category })
        .Where(value => !string.IsNullOrEmpty(value))
        .Cast<string>()
        .ToArray();

    private static byte[] Serialize(
        VaultHeader header,
        IReadOnlyList<EncryptedEntry> entries,
        IReadOnlyList<EncryptedNote> notes)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 2);
            writer.WritePropertyName("header");
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", header.FormatVersion);
            writer.WriteNumber("schemaVersion", header.SchemaVersion);
            writer.WriteString("vaultId", Base64Url(header.VaultId));
            writer.WriteNumber("kdfAlgorithm", (byte)header.KdfAlgorithm);
            writer.WriteNumber("kdfMemoryKiB", header.KdfParameters.MemoryKiB);
            writer.WriteNumber("kdfIterations", header.KdfParameters.Iterations);
            writer.WriteNumber("kdfParallelism", header.KdfParameters.Parallelism);
            writer.WriteString("salt", Base64Url(header.Salt));
            writer.WriteString("vaultKeyId", Base64Url(header.VaultKeyId));
            writer.WriteString("wrappedVaultKey", Base64Url(header.WrappedVaultKey));
            writer.WriteEndObject();
            writer.WritePropertyName("entries");
            writer.WriteStartArray();
            foreach (var entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("entryId", Base64Url(entry.EntryId));
                writer.WriteString("envelope", Base64Url(entry.Envelope));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WritePropertyName("notes");
            writer.WriteStartArray();
            foreach (var note in notes)
            {
                writer.WriteStartObject();
                writer.WriteString("noteId", Base64Url(note.NoteId));
                writer.WriteString("envelope", Base64Url(note.Envelope));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    private static string Base64Url(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Base64Url(bytes);
    }

    private static string Base64Url(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    private sealed record SyntheticEntry(
        string Name,
        string Username,
        string Password,
        string Url,
        string Notes,
        string Category,
        bool IsFavorite);

    private sealed record SyntheticNote(string Title, string Content, string? Category);

    private sealed class InMemoryVaultRepository : IVaultRepository, IDisposable
    {
        private VaultHeader? _header;
        private readonly List<EncryptedEntry> _entries = [];
        private readonly List<EncryptedNote> _notes = [];

        public VaultHeader Header => Clone(_header ?? throw new InvalidOperationException("The header is unavailable."));
        public IReadOnlyList<EncryptedEntry> Entries => _entries.Select(Clone).ToArray();
        public IReadOnlyList<EncryptedNote> Notes => _notes.Select(Clone).ToArray();

        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default)
        {
            _header = Clone(header);
            return Task.CompletedTask;
        }

        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Header);

        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default)
        {
            _header = Clone(header);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Entries);

        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_entries.FirstOrDefault(entry => entry.EntryId == entryId) is { } entry ? Clone(entry) : null);

        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default)
        {
            _entries.Add(Clone(entry));
            return Task.CompletedTask;
        }

        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default)
        {
            _entries.AddRange(entries.Select(Clone));
            return Task.CompletedTask;
        }

        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<EncryptedNote>> ReadNotesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Notes);

        public Task<EncryptedNote?> ReadNoteAsync(Guid noteId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_notes.FirstOrDefault(note => note.NoteId == noteId) is { } note ? Clone(note) : null);

        public Task CreateNoteAsync(EncryptedNote note, CancellationToken cancellationToken = default)
        {
            _notes.Add(Clone(note));
            return Task.CompletedTask;
        }

        public Task<bool> UpdateNoteAsync(EncryptedNote note, long expectedRevision, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<bool> DeleteNoteAsync(Guid noteId, long expectedRevision, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public void Dispose()
        {
            if (_header is not null)
            {
                CryptographicOperations.ZeroMemory(_header.Salt);
                CryptographicOperations.ZeroMemory(_header.WrappedVaultKey);
            }

            foreach (var entry in _entries)
            {
                CryptographicOperations.ZeroMemory(entry.Envelope);
            }

            foreach (var note in _notes)
            {
                CryptographicOperations.ZeroMemory(note.Envelope);
            }

            _entries.Clear();
            _notes.Clear();
        }

        private static VaultHeader Clone(VaultHeader header) => new(
            header.FormatVersion,
            header.SchemaVersion,
            header.VaultId,
            header.KdfAlgorithm,
            header.KdfParameters,
            header.Salt.ToArray(),
            header.VaultKeyId,
            header.WrappedVaultKey.ToArray());

        private static EncryptedEntry Clone(EncryptedEntry entry) => new(
            entry.EntryId,
            entry.Revision,
            entry.Envelope.ToArray());

        private static EncryptedNote Clone(EncryptedNote note) => new(
            note.NoteId,
            note.Revision,
            note.Envelope.ToArray());
    }
}
