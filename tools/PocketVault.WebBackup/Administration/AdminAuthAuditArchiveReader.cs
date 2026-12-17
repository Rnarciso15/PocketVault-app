// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketVault.WebBackup.Bundles;

namespace PocketVault.WebBackup.Administration;

public sealed record AdminAuthAuditArchiveIndex(
    [property: JsonRequired] int FormatVersion,
    [property: JsonRequired] DateTimeOffset ExportedUtc,
    [property: JsonRequired] long RowCount,
    [property: JsonRequired] DateTimeOffset? FirstAtUtc,
    [property: JsonRequired] DateTimeOffset? LastAtUtc,
    [property: JsonRequired] Guid? FirstAuditId,
    [property: JsonRequired] Guid? LastAuditId);

public static class AdminAuthAuditArchiveReader
{
    public const string RecordsRelativePath = "admin_auth_audit/records.ndjson";
    public const string IndexRelativePath = "admin_auth_audit/index.json";
    public const int MaximumLineBytes = 4096;
    public const int MaximumIndexBytes = 16_384;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 8
    };

    public static async Task<AdminAuthAuditArchiveIndex> ValidateAsync(string extractedDirectory,
        BackupManifest manifest, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extractedDirectory);
        ArgumentNullException.ThrowIfNull(manifest);
        var root = Path.GetFullPath(extractedDirectory);
        if (!Directory.Exists(root) || IsReparsePoint(root))
            throw new InvalidDataException("The audit archive extraction directory is unavailable or unsafe.");

        if (manifest.Entries is null) throw new InvalidDataException("The audit archive file inventory is invalid.");
        if (manifest.Entries.Count != 2
            || manifest.Entries.Count(entry => entry.Path == RecordsRelativePath) != 1
            || manifest.Entries.Count(entry => entry.Path == IndexRelativePath) != 1)
            throw new InvalidDataException("The audit archive file inventory is invalid.");
        var recordsEntry = manifest.Entries.Single(entry => entry.Path == RecordsRelativePath);
        var indexEntry = manifest.Entries.Single(entry => entry.Path == IndexRelativePath);

        var recordsPath = ResolveSafePath(root, RecordsRelativePath);
        var indexPath = ResolveSafePath(root, IndexRelativePath);
        if (!File.Exists(recordsPath) || !File.Exists(indexPath)
            || IsReparsePoint(recordsPath) || IsReparsePoint(indexPath))
            throw new InvalidDataException("An audit archive file is unavailable or unsafe.");
        if (new FileInfo(indexPath).Length > MaximumIndexBytes)
            throw new InvalidDataException("The audit archive index exceeds supported limits.");

        var indexBytes = await ReadBoundedAsync(indexPath, MaximumIndexBytes, cancellationToken).ConfigureAwait(false);
        if (indexBytes.Length != indexEntry.Length || indexBytes.Length > MaximumIndexBytes)
            throw new InvalidDataException("The audit archive index length is invalid.");
        var index = DeserializeStrict<AdminAuthAuditArchiveIndex>(indexBytes);
        if (index.FormatVersion != 1 || index.RowCount < 0 || index.ExportedUtc.Offset != TimeSpan.Zero)
            throw new InvalidDataException("The audit archive format version or row count is unsupported.");

        var recordsInfo = new FileInfo(recordsPath);
        if (recordsInfo.Length != recordsEntry.Length)
            throw new InvalidDataException("The audit archive records length is invalid.");
        await using var records = new FileStream(recordsPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);

        long rowCount = 0;
        AdminAuthAuditArchiveRecord? first = null;
        AdminAuthAuditArchiveRecord? previous = null;
        var lineBuffer = ArrayPool<byte>.Shared.Rent(MaximumLineBytes + 1);
        try
        {
            await using var buffered = new BufferedStream(records, 81920);
            while (ReadLine(buffered, lineBuffer, cancellationToken) is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (line.Length == 0)
                    throw new InvalidDataException("The audit archive contains an empty record.");
                var current = DeserializeStrict<AdminAuthAuditArchiveRecord>(line);
                ValidateRecord(current);
                if (previous is not null && Compare(previous, current) >= 0)
                    throw new InvalidDataException("The audit archive records are not in unique chronological order.");
                first ??= current;
                previous = current;
                rowCount = checked(rowCount + 1);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(lineBuffer, clearArray: true);
        }

        if (rowCount != index.RowCount)
            throw new InvalidDataException("The audit archive row count does not match its index.");
        if (rowCount == 0)
        {
            if (index.FirstAtUtc is not null || index.LastAtUtc is not null
                || index.FirstAuditId is not null || index.LastAuditId is not null)
                throw new InvalidDataException("The empty audit archive index contains row bounds.");
        }
        else if (first is null || previous is null
            || index.FirstAtUtc is null || !index.FirstAtUtc.Value.EqualsExact(first.AtUtc)
            || index.FirstAuditId != first.AuditId
            || index.LastAtUtc is null || !index.LastAtUtc.Value.EqualsExact(previous.AtUtc)
            || index.LastAuditId != previous.AuditId)
        {
            throw new InvalidDataException("The audit archive index does not match its first and last records.");
        }

        return index;
    }

    private static T DeserializeStrict<T>(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The audit archive contains invalid JSON.");
        var properties = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
            if (!properties.Add(property.Name))
                throw new InvalidDataException("The audit archive contains duplicate JSON fields.");
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidDataException("The audit archive contains an empty JSON object.");
    }

    private static void ValidateRecord(AdminAuthAuditArchiveRecord record)
    {
        if (record.EventType is null || record.EventType.Length > 200
            || record.OperatorHash is { Length: > 32 } || record.ReasonHash is { Length: > 32 })
            throw new InvalidDataException("An audit archive record exceeds the SQL column limits.");
    }

    private static int Compare(AdminAuthAuditArchiveRecord left, AdminAuthAuditArchiveRecord right)
    {
        var byTime = left.AtUtc.CompareTo(right.AtUtc);
        return byTime != 0 ? byTime : StringComparer.OrdinalIgnoreCase.Compare(
            left.AuditId.ToString("D"), right.AuditId.ToString("D"));
    }

    private static async Task<byte[]> ReadBoundedAsync(string path, int maximum, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var output = new MemoryStream((int)Math.Min(stream.Length, maximum));
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) return output.ToArray();
            if (output.Length + read > maximum)
                throw new InvalidDataException("The audit archive index exceeds supported limits.");
            output.Write(buffer, 0, read);
        }
    }

    private static byte[]? ReadLine(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var length = 0;
        while (true)
        {
            if ((length & 0xff) == 0) cancellationToken.ThrowIfCancellationRequested();
            var value = stream.ReadByte();
            if (value < 0)
            {
                if (length == 0) return null;
                throw new InvalidDataException("The audit archive records do not end with a line feed.");
            }
            if (value == '\n')
            {
                if (length > 0 && buffer[length - 1] == '\r') length--;
                var line = new byte[length];
                Buffer.BlockCopy(buffer, 0, line, 0, length);
                return line;
            }
            if (length == MaximumLineBytes)
                throw new InvalidDataException("An audit archive record exceeds supported limits.");
            buffer[length++] = (byte)value;
        }
    }

    private static string ResolveSafePath(string root, string relativePath)
    {
        var path = Path.GetFullPath(relativePath.Replace('/', Path.DirectorySeparatorChar), root);
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("An audit archive path is unsafe.");
        var current = new DirectoryInfo(Path.GetDirectoryName(path)!);
        while (current is not null && current.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("An audit archive path contains a reparse point.");
            current = current.Parent;
        }
        return path;
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private sealed record AdminAuthAuditArchiveRecord(
        [property: JsonRequired] Guid AuditId,
        [property: JsonRequired] Guid? AdministratorId,
        [property: JsonRequired] string EventType,
        [property: JsonRequired] DateTimeOffset AtUtc,
        [property: JsonRequired] Guid CorrelationId,
        [property: JsonRequired] byte[]? OperatorHash,
        [property: JsonRequired] byte[]? ReasonHash);
}
