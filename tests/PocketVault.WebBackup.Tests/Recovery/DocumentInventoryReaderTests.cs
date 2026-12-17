// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Recovery;

namespace PocketVault.WebBackup.Tests.Recovery;

public sealed class DocumentInventoryReaderTests
{
    [Fact]
    public async Task Validates_committed_chunks_by_path_dimensions_and_hash()
    {
        using var fixture = new InventoryFixture();
        var item = await fixture.AddChunkAsync(Guid.NewGuid(), Guid.NewGuid(), 0, 256);
        var row = new DocumentInventoryRow(item.VaultId, item.ContentId, 2, 1, 162, 256, [1, 2, 3], true, true);

        var result = await DocumentInventoryReader.ValidateAsync([row], fixture.Root, fixture.Manifest(), CancellationToken.None);

        Assert.True(result.IsValid);
        Assert.Equal(1, result.CommittedContents);
        Assert.Equal(1, result.ValidatedChunks);
        Assert.Empty(result.Failures);
    }

    [Fact]
    public async Task Missing_or_changed_committed_chunk_fails_validation()
    {
        using var fixture = new InventoryFixture();
        var item = await fixture.AddChunkAsync(Guid.NewGuid(), Guid.NewGuid(), 0, 256);
        var row = new DocumentInventoryRow(item.VaultId, item.ContentId, 2, 1, 162, 256, [1], true, true);
        var manifest = fixture.Manifest();
        File.WriteAllBytes(item.Path, new byte[256]);

        var changed = await DocumentInventoryReader.ValidateAsync([row], fixture.Root, manifest, CancellationToken.None);

        Assert.False(changed.IsValid);
        Assert.Contains(changed.Failures, failure => failure.Code == "DOCUMENT_HASH_MISMATCH");

        File.Delete(item.Path);
        var missing = await DocumentInventoryReader.ValidateAsync([row], fixture.Root, manifest, CancellationToken.None);
        Assert.False(missing.IsValid);
        Assert.Contains(missing.Failures, failure => failure.Code == "DOCUMENT_CHUNK_MISSING");
    }

    [Fact]
    public async Task Rejects_wrong_dimensions_and_reports_uncommitted_rows_as_warnings()
    {
        using var fixture = new InventoryFixture();
        var vault = Guid.NewGuid();
        var content = Guid.NewGuid();
        var invalidCommitted = new DocumentInventoryRow(vault, content, 2, 2, 162, 350, [1], true, true);
        var uploading = new DocumentInventoryRow(Guid.NewGuid(), Guid.NewGuid(), 1, 1, 10, null, null, true, false);
        var aborted = new DocumentInventoryRow(Guid.NewGuid(), Guid.NewGuid(), 3, 1, 10, null, null, true, false);

        var result = await DocumentInventoryReader.ValidateAsync([invalidCommitted, uploading, aborted], fixture.Root,
            new BackupManifest(1, DateTimeOffset.UtcNow, new string('A', 40), false, []), CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Equal(1, result.UploadingContents);
        Assert.Equal(1, result.AbortedContents);
        Assert.Contains(result.Failures, failure => failure.Code == "DOCUMENT_DIMENSIONS_INVALID");
        Assert.Contains(result.Warnings, warning => warning.Code == "DOCUMENT_UPLOAD_INCOMPLETE");
        Assert.Contains(result.Warnings, warning => warning.Code == "DOCUMENT_UPLOAD_ABORTED");
    }

    private sealed class InventoryFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "pv-inventory-test-" + Guid.NewGuid().ToString("N"));
        private readonly List<BackupManifestEntry> _entries = [];

        public InventoryFixture() => Directory.CreateDirectory(Root);

        public async Task<(Guid VaultId, Guid ContentId, string Path)> AddChunkAsync(Guid vaultId, Guid contentId, int index, int length)
        {
            var path = Path.Combine(Root, "documents", vaultId.ToString("N"), contentId.ToString("N"), index.ToString("D6") + ".pvchunk");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = RandomNumberGenerator.GetBytes(length);
            await File.WriteAllBytesAsync(path, bytes);
            var relative = $"documents/{vaultId:N}/{contentId:N}/{index:D6}.pvchunk";
            _entries.Add(new BackupManifestEntry(relative, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)), DateTimeOffset.UtcNow));
            return (vaultId, contentId, path);
        }

        public BackupManifest Manifest() => new(1, DateTimeOffset.UtcNow, new string('A', 40), false, _entries.ToArray());

        public void Dispose()
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); } catch (IOException) { }
        }
    }
}
