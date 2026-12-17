// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using PocketVault.Application.Notes;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Notes;
using PocketVault.Core.Persistence;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.UnitTests.Notes;

public sealed class NotesExportTests : IAsyncLifetime
{
    private readonly string _directory = AppDataVaultPaths.ResolveUnderRoot("tmp", "SyntheticNoteExports", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExportsOnlyExactMarkdownUtf8AtChosenDestination()
    {
        var destination = Path.Combine(_directory, "chosen", "nota.md");
        var note = Draft("# Sintético\r\n\r\n**texto** 😀");

        await Exporter().ExportAsync(note, destination, false);

        Assert.Equal("# Sintético\r\n\r\n**texto** 😀"u8.ToArray(), await File.ReadAllBytesAsync(destination));
        Assert.Equal(new[] { destination }, Directory.GetFiles(_directory, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingExplicitDestinationDoesNotCreateFiles(string destination)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Exporter().ExportAsync(Draft("sintético"), destination, false));
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task AlreadyCancelledExportDoesNotCreateDestinationOrPartial()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Exporter().ExportAsync(Draft("sintético"), Path.Combine(_directory, "nota.md"), false, cancellation.Token));
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public async Task ExistingDestinationIsPreservedUnlessOverwriteIsExplicit()
    {
        Directory.CreateDirectory(_directory);
        var destination = Path.Combine(_directory, "nota.md");
        await File.WriteAllBytesAsync(destination, "original sintético"u8.ToArray());

        await Assert.ThrowsAsync<DocumentExportConflictException>(() =>
            Exporter().ExportAsync(Draft("substituto sintético"), destination, false));
        Assert.Equal("original sintético"u8.ToArray(), await File.ReadAllBytesAsync(destination));

        await Exporter().ExportAsync(Draft("substituto sintético"), destination, true);
        Assert.Equal("substituto sintético"u8.ToArray(), await File.ReadAllBytesAsync(destination));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task ReadingAndExportingExistingNoteWithoutPremiumDoesNotChangeVault()
    {
        var database = Path.Combine(_directory, "vault.db");
        var repository = new SqliteVaultRepository(database);
        var header = new VaultHeader(2, 1, Guid.NewGuid(), KdfAlgorithm.Argon2id, KdfParameters.Recommended,
            new byte[16], Guid.NewGuid(), [1]);
        await repository.CreateAsync(header);
        using var access = new VaultAccess(header, new SensitiveBuffer(new byte[32]));
        var crypto = new AesGcmCryptoService();
        var allowed = new VaultNoteService(repository, crypto);
        var saved = await allowed.CreateNoteAsync(access, Draft("# Recuperação sintética"));
        var before = await File.ReadAllBytesAsync(database);
        var readOnly = new VaultNoteService(repository, crypto);

        var read = await readOnly.ReadNoteAsync(access, saved.Id);
        Assert.NotNull(read);
        await Exporter().ExportAsync(read, Path.Combine(_directory, "export", "nota.md"), false);

        Assert.Equal(before, await File.ReadAllBytesAsync(database));
        Assert.Equal("# Recuperação sintética"u8.ToArray(), await File.ReadAllBytesAsync(Path.Combine(_directory, "export", "nota.md")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TemporaryPlaintextBytesAreClearedWhenWriterCompletesOrFails(bool fail)
    {
        var writer = new CapturingWriter(fail);
        var exporter = new NoteExportService(writer);
        if (fail)
            await Assert.ThrowsAsync<IOException>(() => exporter.ExportAsync(Draft("sintético"), "chosen.md", false));
        else
            await exporter.ExportAsync(Draft("sintético"), "chosen.md", false);

        Assert.NotNull(writer.Bytes);
        Assert.All(writer.Bytes, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task ContentAboveNoteLimitIsRejectedBeforeFilesAreCreated()
    {
        await Assert.ThrowsAsync<NoteFormatException>(() => Exporter().ExportAsync(
            Draft(new string('x', Note.MaximumContentLength + 1)), Path.Combine(_directory, "nota.md"), false));
        Assert.False(Directory.Exists(_directory));
    }

    private static NoteExportService Exporter() => new(new FileDocumentExportWriter());
    private static Note Draft(string content) => new(Guid.Empty, "Título sintético", content, null,
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    // Captura o buffer na fronteira de I/O; a stream não o copia para podermos provar a limpeza.
    private sealed class CapturingWriter(bool fail) : IDocumentExportWriter
    {
        public byte[]? Bytes { get; private set; }

        public async Task WriteAsync(string destinationPath, bool overwrite, Func<Stream, Task> write, CancellationToken cancellationToken)
        {
            using var stream = new CapturingStream(bytes => Bytes = bytes, fail);
            await write(stream);
        }
    }

    private sealed class CapturingStream(Action<byte[]> capture, bool fail) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Assert.True(MemoryMarshal.TryGetArray(buffer, out var segment));
            capture(segment.Array!);
            return fail ? ValueTask.FromException(new IOException("Falha sintética de escrita.")) : ValueTask.CompletedTask;
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => TestDirectory.DeleteAsync(_directory);
}
