// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Tests.Administration;

public sealed class AdminAuthAuditArchiveReaderTests
{
    private static readonly DateTimeOffset ExportedUtc = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public async Task Validates_empty_v1_archive()
    {
        using var fixture = new ArchiveFixture();
        var manifest = fixture.Write([]);

        var result = await ValidateAsync(fixture.Root, manifest);

        Assert.Equal(0L, Read<long>(result, "RowCount"));
    }

    [Fact]
    public async Task Validates_multiple_rows_and_full_width_fields()
    {
        using var fixture = new ArchiveFixture();
        var rows = new[]
        {
            new AuditRow(Guid.Parse("00000000-0000-0000-0000-000000000001"), null,
                "synthetic-empty-event", ExportedUtc.AddMinutes(-1), Guid.NewGuid(), null, null),
            new AuditRow(Guid.Parse("00000000-0000-0000-0000-000000000002"), Guid.NewGuid(),
                string.Concat(Enumerable.Repeat("😀", 100)), ExportedUtc, Guid.NewGuid(), Enumerable.Range(0, 32).Select(value => (byte)value).ToArray(),
                Enumerable.Range(32, 32).Select(value => (byte)value).ToArray())
        };
        var manifest = fixture.Write(rows);

        var result = await ValidateAsync(fixture.Root, manifest);

        Assert.Equal(2L, Read<long>(result, "RowCount"));
    }

    [Theory]
    [InlineData(2, false, false, false, false)]
    [InlineData(1, true, false, false, false)]
    [InlineData(1, false, true, false, false)]
    [InlineData(1, false, false, true, false)]
    [InlineData(1, false, false, false, true)]
    public async Task Rejects_unsupported_or_malformed_archive(int formatVersion, bool oversizedLine,
        bool countMismatch, bool nonMonotonic, bool oversizedIndex)
    {
        using var fixture = new ArchiveFixture();
        var rows = nonMonotonic
            ? new[]
            {
                new AuditRow(Guid.Parse("00000000-0000-0000-0000-000000000002"), null, "synthetic", ExportedUtc, Guid.NewGuid(), null, null),
                new AuditRow(Guid.Parse("00000000-0000-0000-0000-000000000001"), null, "synthetic", ExportedUtc, Guid.NewGuid(), null, null)
            }
            : [new AuditRow(Guid.NewGuid(), null, "synthetic", ExportedUtc, Guid.NewGuid(), null, null)];
        var manifest = fixture.Write(rows, formatVersion, oversizedLine, countMismatch, oversizedIndex);

        await Assert.ThrowsAsync<InvalidDataException>(() => ValidateAsync(fixture.Root, manifest));
    }

    private static async Task<object> ValidateAsync(string root, BackupManifest manifest)
    {
        var type = typeof(BackupBundleService).Assembly.GetType("PocketVault.WebBackup.Administration.AdminAuthAuditArchiveReader");
        Assert.NotNull(type);
        var method = type!.GetMethod("ValidateAsync", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        var task = Assert.IsAssignableFrom<Task>(method!.Invoke(null, [root, manifest, CancellationToken.None]));
        await task;
        return task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    private static T Read<T>(object value, string propertyName) =>
        (T)value.GetType().GetProperty(propertyName)!.GetValue(value)!;

    private sealed record AuditRow(Guid AuditId, Guid? AdministratorId, string EventType, DateTimeOffset AtUtc,
        Guid CorrelationId, byte[]? OperatorHash, byte[]? ReasonHash);

    private sealed class ArchiveFixture : IDisposable
    {
        private readonly string _recordsPath;
        private readonly string _indexPath;

        public ArchiveFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "PocketVaultAuditArchiveReader_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, "admin_auth_audit"));
            _recordsPath = Path.Combine(Root, "admin_auth_audit", "records.ndjson");
            _indexPath = Path.Combine(Root, "admin_auth_audit", "index.json");
        }

        public string Root { get; }

        public BackupManifest Write(AuditRow[] rows, int formatVersion = 1,
            bool oversizedLine = false, bool countMismatch = false, bool oversizedIndex = false)
        {
            var records = Encoding.UTF8.GetBytes(string.Join('\n', rows.Select(row => JsonSerializer.Serialize(row, JsonOptions)))
                + (rows.Length == 0 ? string.Empty : "\n"));
            if (oversizedLine) records = Encoding.UTF8.GetBytes(new string('x', 4097) + "\n");
            File.WriteAllBytes(_recordsPath, records);

            DateTimeOffset? firstAtUtc = rows.Length == 0 ? null : rows[0].AtUtc;
            DateTimeOffset? lastAtUtc = rows.Length == 0 ? null : rows[^1].AtUtc;
            Guid? firstAuditId = rows.Length == 0 ? null : rows[0].AuditId;
            Guid? lastAuditId = rows.Length == 0 ? null : rows[^1].AuditId;
            var index = new
            {
                formatVersion,
                exportedUtc = ExportedUtc,
                rowCount = countMismatch ? rows.Length + 1 : rows.Length,
                firstAtUtc,
                lastAtUtc,
                firstAuditId,
                lastAuditId
            };
            var indexBytes = JsonSerializer.SerializeToUtf8Bytes(index, JsonOptions);
            if (oversizedIndex) indexBytes = Encoding.UTF8.GetBytes(new string('x', 16_385));
            File.WriteAllBytes(_indexPath, indexBytes);

            return new BackupManifest(1, ExportedUtc, new string('A', 40), false,
            [
                Entry("admin_auth_audit/records.ndjson", records),
                Entry("admin_auth_audit/index.json", indexBytes)
            ]);
        }

        private static BackupManifestEntry Entry(string path, byte[] bytes) =>
            new(path, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)), ExportedUtc);

        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}
