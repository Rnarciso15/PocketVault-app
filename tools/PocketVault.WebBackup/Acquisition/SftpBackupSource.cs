// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Sockets;
using System.Security.Cryptography;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using PocketVault.WebBackup.Bundles;
using PocketVault.WebBackup.Configuration;

namespace PocketVault.WebBackup.Acquisition;

public sealed class SftpBackupSource(SftpSourceOptions options) : IBackupSource
{
    private const int MaximumEntryCount = 10_000;
    private const long MaximumExpandedBytes = 1_099_511_627_776;
    private readonly string _remoteRoot = NormalizeRemoteRoot(options.RemoteRoot);

    public async Task<IReadOnlyList<BackupSourceItem>> ListAsync(CancellationToken cancellationToken)
    {
        ValidateOptions();
        try
        {
            return await BoundedRetry.ExecuteAsync(async (_, token) =>
            {
                var connection = CreateClient();
                using var keyFile = connection.KeyFile;
                using var client = connection.Client;
                await ConnectPinnedAsync(connection, token).ConfigureAwait(false);
                var result = new List<BackupSourceItem>();
                var directoryCount = 0;
                long totalLength = 0;
                await ListRecursiveAsync(client, _remoteRoot, string.Empty, result, 0, () => ++directoryCount, token).ConfigureAwait(false);
                foreach (var item in result)
                {
                    totalLength = checked(totalLength + item.Length);
                    if (totalLength > MaximumExpandedBytes) throw new InvalidDataException("The remote backup source exceeds supported size limits.");
                }
                return (IReadOnlyList<BackupSourceItem>)result.OrderBy(item => item.RelativePath, StringComparer.Ordinal).ToArray();
            }, options.MaxRetries, TimeSpan.FromMilliseconds(options.RetryDelayMilliseconds), IsTransient, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (BackupAcquisitionException) { throw; }
        catch (Exception) { throw new BackupAcquisitionException("SFTP_LIST_FAILED", "The SFTP source could not be listed safely."); }
    }

    public async Task<AcquiredBackupFile> DownloadAsync(BackupSourceItem item, string destinationPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ValidateOptions();
        var relative = BundlePathPolicy.Validate(item.RelativePath);
        var remotePath = ValidateRemoteReference(item.SourceReference, relative);
        if (item.Length is < 0 || item.Length > options.MaxFileBytes)
            throw new BackupAcquisitionException("REMOTE_SIZE_INVALID", "The remote file size is outside supported limits.");

        var destination = Path.GetFullPath(destinationPath);
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        EnsureNoReparsePoints(parent);
        if (await IsDuplicateAsync(destination, item, cancellationToken).ConfigureAwait(false))
        {
            var existingHash = await HashFileAsync(destination, cancellationToken).ConfigureAwait(false);
            return new AcquiredBackupFile(relative, destination, item.Length, existingHash, item.SourceTimestampUtc, true);
        }

        var partial = destination + ".part." + Guid.NewGuid().ToString("N");
        try
        {
            return await BoundedRetry.ExecuteAsync(async (_, token) =>
            {
                TryDelete(partial);
                try
                {
                    var connection = CreateClient();
                    using var keyFile = connection.KeyFile;
                    using var client = connection.Client;
                    await ConnectPinnedAsync(connection, token).ConfigureAwait(false);
                    await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                        FileOptions.Asynchronous | FileOptions.SequentialScan))
                    await using (var bounded = new BoundedWriteStream(file, item.Length))
                        await client.DownloadFileAsync(remotePath, bounded, token).ConfigureAwait(false);

                    var partialInfo = new FileInfo(partial);
                    if (!partialInfo.Exists || partialInfo.Length != item.Length)
                        throw new BackupAcquisitionException("TRANSFER_INCOMPLETE", "The remote transfer was incomplete.");
                    var sha256 = await HashFileAsync(partial, token).ConfigureAwait(false);
                    if (item.Sha256 is not null && (!IsSha256(item.Sha256)
                        || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(sha256), Convert.FromHexString(item.Sha256))))
                        throw new BackupAcquisitionException("HASH_MISMATCH", "The remote transfer failed its SHA-256 check.");
                    File.SetLastWriteTimeUtc(partial, item.SourceTimestampUtc.UtcDateTime);
                    File.Move(partial, destination, overwrite: true);
                    return new AcquiredBackupFile(relative, destination, item.Length, sha256, item.SourceTimestampUtc, false);
                }
                catch
                {
                    TryDelete(partial);
                    throw;
                }
            }, options.MaxRetries, TimeSpan.FromMilliseconds(options.RetryDelayMilliseconds), IsTransient, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (BackupAcquisitionException) { throw; }
        catch (Exception) { throw new BackupAcquisitionException("SFTP_DOWNLOAD_FAILED", "The remote file could not be acquired safely."); }
        finally { TryDelete(partial); }
    }

    private async Task ListRecursiveAsync(SftpClient client, string remoteDirectory, string relativeDirectory,
        List<BackupSourceItem> result, int depth, Func<int> countDirectory, CancellationToken cancellationToken)
    {
        if (depth > 32 || countDirectory() > MaximumEntryCount)
            throw new InvalidDataException("The SFTP source directory tree exceeds supported limits.");
        await foreach (var item in client.ListDirectoryAsync(remoteDirectory, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Name is "." or "..") continue;
            if (!IsSafeRemoteSegment(item.Name)) throw new InvalidDataException("The SFTP source contains an unsafe path segment.");
            if (item.IsSymbolicLink) continue;
            var relativePath = relativeDirectory.Length == 0 ? item.Name : relativeDirectory + "/" + item.Name;
            if (item.IsDirectory)
            {
                await ListRecursiveAsync(client, JoinRemote(remoteDirectory, item.Name), relativePath, result, depth + 1,
                    countDirectory, cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (!item.IsRegularFile) continue;
            var safeRelativePath = BundlePathPolicy.Validate(relativePath);
            if (item.Length < 0 || item.Length > options.MaxFileBytes) throw new InvalidDataException("The SFTP source contains an oversized file.");
            if (result.Count >= MaximumEntryCount) throw new InvalidDataException("The SFTP source contains too many files.");
            var remotePath = JoinRemote(remoteDirectory, item.Name);
            result.Add(new BackupSourceItem(safeRelativePath, remotePath, item.Length,
                new DateTimeOffset(DateTime.SpecifyKind(item.LastWriteTimeUtc, DateTimeKind.Utc))));
        }
    }

    private (SftpClient Client, PrivateKeyFile KeyFile, Func<bool> HostKeyRejected) CreateClient()
    {
        var keyFile = new PrivateKeyFile(options.PrivateKeyFile);
        var authentication = new PrivateKeyAuthenticationMethod(options.Username, keyFile);
        var connectionInfo = new ConnectionInfo(options.Host, options.Port, options.Username, authentication)
        {
            Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
        };
        var client = new SftpClient(connectionInfo)
        {
            OperationTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds)
        };
        var rejected = false;
        client.HostKeyReceived += (_, eventArgs) =>
        {
            eventArgs.CanTrust = SftpHostKeyPin.Matches(eventArgs.HostKey, options.HostKeySha256);
            if (!eventArgs.CanTrust) Interlocked.Exchange(ref rejected, true);
        };
        return (client, keyFile, () => Volatile.Read(ref rejected));
    }

    private static async Task ConnectPinnedAsync((SftpClient Client, PrivateKeyFile KeyFile, Func<bool> HostKeyRejected) connection,
        CancellationToken cancellationToken)
    {
        try { await connection.Client.ConnectAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception) when (connection.HostKeyRejected())
        {
            throw new BackupAcquisitionException("SFTP_HOST_KEY_REJECTED", "The SFTP server host key did not match the configured pin.");
        }
    }

    private string ValidateRemoteReference(string sourceReference, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(sourceReference) || !sourceReference.StartsWith("/", StringComparison.Ordinal)
            || sourceReference.Contains('\\') || sourceReference.Contains('\0'))
            throw new BackupAcquisitionException("REMOTE_PATH_INVALID", "The remote file path is invalid.");
        var normalized = NormalizeRemotePath(sourceReference);
        if (!string.Equals(normalized, JoinRemote(_remoteRoot, relativePath), StringComparison.Ordinal))
            throw new BackupAcquisitionException("REMOTE_PATH_INVALID", "The remote file path is outside the configured root.");
        return normalized;
    }

    private void ValidateOptions()
    {
        if (string.IsNullOrWhiteSpace(options.Host) || string.IsNullOrWhiteSpace(options.Username)
            || string.IsNullOrWhiteSpace(options.PrivateKeyFile) || !File.Exists(options.PrivateKeyFile)
            || options.Port is < 1 or > 65535 || options.TimeoutSeconds is < 1 or > 300
            || options.MaxRetries is < 0 or > 5 || options.RetryDelayMilliseconds is < 0 or > 10_000
            || options.MaxFileBytes is < 1 or > MaximumExpandedBytes
            || !SftpHostKeyPin.IsValid(options.HostKeySha256))
            throw new BackupAcquisitionException("SFTP_CONFIG_INVALID", "The SFTP source configuration is invalid.");
    }

    private static bool IsTransient(Exception exception) => exception is SshConnectionException or SshOperationTimeoutException
        or SocketException or TimeoutException or IOException;

    private static async Task<bool> IsDuplicateAsync(string destination, BackupSourceItem item, CancellationToken cancellationToken)
    {
        // O SFTP standard não fornece hash remoto aqui; tamanho/mtime não autenticam conteúdo.
        if (item.Sha256 is null || !IsSha256(item.Sha256)) return false;
        if (!File.Exists(destination)) return false;
        var info = new FileInfo(destination);
        if (info.Length != item.Length || Math.Abs((info.LastWriteTimeUtc - item.SourceTimestampUtc.UtcDateTime).TotalSeconds) > 1)
            return false;
        var hash = await HashFileAsync(destination, cancellationToken).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(item.Sha256));
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);
    private static bool IsSafeRemoteSegment(string value) => !string.IsNullOrWhiteSpace(value) && value is not ("." or "..")
        && !value.Contains('/') && !value.Contains('\\') && !value.Contains(':') && !value.Contains('\0');

    private static string NormalizeRemoteRoot(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("/", StringComparison.Ordinal)
            || value.Contains('\\') || value.Contains('\0'))
            throw new ArgumentException("The configured SFTP root is invalid.", nameof(value));
        var trimmed = value.Trim('/');
        if (trimmed.Length > 0 && trimmed.Split('/').Any(segment => segment is "" or "." or ".." || !IsSafeRemoteSegment(segment)))
            throw new ArgumentException("The configured SFTP root is invalid.", nameof(value));
        return trimmed.Length == 0 ? "/" : "/" + trimmed;
    }

    private static string NormalizeRemotePath(string value)
    {
        var segments = value.Split('/').Skip(1).ToArray();
        if (segments.Length == 0 || segments.Any(segment => segment is "" or "." or ".."))
            throw new InvalidDataException("The remote path contains an invalid segment.");
        return value;
    }

    private static string JoinRemote(string parent, string child) => parent == "/" ? "/" + child : parent + "/" + child;

    private static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The SFTP destination path contains a reparse point.");
            current = current.Parent;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    private sealed class BoundedWriteStream(Stream inner, long expectedLength) : Stream
    {
        private long _written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureCapacity(count);
            inner.Write(buffer, offset, count);
            _written += count;
        }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            EnsureCapacity(buffer.Length);
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            _written += buffer.Length;
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Flush(); base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { await inner.FlushAsync().ConfigureAwait(false); GC.SuppressFinalize(this); }
        private void EnsureCapacity(int writeLength)
        {
            if (_written + writeLength > expectedLength) throw new InvalidDataException("The remote file expanded beyond its listed size.");
        }
    }
}
