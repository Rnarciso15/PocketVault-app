// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Recovery;

namespace PocketVault.Web.IntegrationTests.Rehearsal;

public sealed record RehearsalBackupResult(string ProofPath, string BakPath, long BakBytes, TimeSpan Backup, TimeSpan Verify, TimeSpan Restore,
    string Fingerprint, int Tables, long Rows);

/// <summary>
/// Backup e restauro REAIS (<c>BACKUP DATABASE</c>/<c>RESTORE DATABASE</c> do motor LocalDB) de uma base do ensaio, com a prova
/// v2 escrita pelo <see cref="RestoreProofWriter"/> e <see cref="DatabaseFingerprint"/> da ferramenta de backup, sobre a base
/// RESTAURADA do .bak (como o restore-check faz). O «bundle» é um ZIP do .bak com o nome <c>web-backup-&lt;UTC&gt;.pvb.age</c>:
/// não se usa SFTP, age nem assinatura (exigem credenciais reais). Só toca em bases criadas pela fixture do chamador.
/// </summary>
public static class RehearsalBackup
{
    public static async Task<RehearsalBackupResult> CreateProofAsync(SqlServerDisposableFixture source, string directory, CancellationToken cancellationToken = default)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var bak = Path.Combine(directory, "pre-migration.bak");
        var restored = source.DatabaseName + "_restorecheck";
        await using var master = new SqlConnection(source.MasterConnectionString);
        await master.OpenAsync(cancellationToken).ConfigureAwait(false);

        var clock = Stopwatch.StartNew();
        await ExecAsync(master, $"BACKUP DATABASE [{source.DatabaseName}] TO DISK = N'{bak}' WITH FORMAT, INIT, CHECKSUM, STATS = 100;", cancellationToken).ConfigureAwait(false);
        var backupTime = clock.Elapsed;
        var exportedAt = DateTimeOffset.UtcNow;

        clock.Restart();
        await ExecAsync(master, $"RESTORE VERIFYONLY FROM DISK = N'{bak}' WITH CHECKSUM;", cancellationToken).ConfigureAwait(false);
        var verifyTime = clock.Elapsed;

        var logical = new List<(string Name, string Type)>();
        await using (var list = new SqlCommand($"RESTORE FILELISTONLY FROM DISK = N'{bak}';", master))
        await using (var reader = await list.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) logical.Add((reader.GetString(0), reader.GetString(2)));
        var moves = string.Join(", ", logical.Select(f => $"MOVE N'{f.Name}' TO N'{Path.Combine(directory, "rc" + (f.Type == "L" ? ".ldf" : ".mdf"))}'"));
        clock.Restart();
        await ExecAsync(master, $"RESTORE DATABASE [{restored}] FROM DISK = N'{bak}' WITH CHECKSUM, {moves};", cancellationToken).ConfigureAwait(false);
        var restoreTime = clock.Elapsed;

        string fingerprint;
        int tables;
        long rows;
        try
        {
            var restoredConnection = new SqlConnectionStringBuilder(source.ConnectionString) { InitialCatalog = restored, Pooling = false }.ConnectionString;
            await using (var connection = new SqlConnection(restoredConnection))
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                fingerprint = await DatabaseFingerprint.ReadAsync(connection, cancellationToken).ConfigureAwait(false);
                await ExecAsync(connection, "DBCC CHECKDB WITH NO_INFOMSGS, ALL_ERRORMSGS;", cancellationToken).ConfigureAwait(false);
            }
            var original = await DataSnapshot.CaptureAsync(source.ConnectionString, null, cancellationToken).ConfigureAwait(false);
            var copy = await DataSnapshot.CaptureAsync(restoredConnection, original, cancellationToken).ConfigureAwait(false);
            var differences = DataSnapshot.Differences(original, copy);
            if (differences.Count != 0) throw new InvalidOperationException("A base restaurada difere da original: " + string.Join("; ", differences));
            tables = original.Count;
            rows = original.Sum(p => p.Value.Rows);
        }
        finally
        {
            await ExecAsync(master, $"IF DB_ID(N'{restored}') IS NOT NULL BEGIN ALTER DATABASE [{restored}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{restored}]; END", CancellationToken.None).ConfigureAwait(false);
        }

        var packaged = DateTimeOffset.UtcNow;
        var bundle = Path.Combine(directory, "web-backup-" + packaged.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + ".pvb.age");
        using (var zip = ZipFile.Open(bundle, ZipArchiveMode.Create)) zip.CreateEntryFromFile(bak, "database.bak", CompressionLevel.Fastest);
        var hash = await RestoreProofWriter.HashBundleAsync(bundle, cancellationToken).ConfigureAwait(false);
        var proof = await RestoreProofWriter.WriteAsync(bundle, DateTimeOffset.UtcNow, new RestoreProofEvidence(exportedAt, exportedAt, fingerprint), hash, cancellationToken).ConfigureAwait(false);
        return new RehearsalBackupResult(proof, bak, new FileInfo(bak).Length, backupTime, verifyTime, restoreTime, fingerprint, tables, rows);
    }

    /// <summary>Reversão suportada: restaura o .bak por cima da base (<c>WITH REPLACE</c>), com a base em modo de utilizador único.</summary>
    public static async Task RestoreOverAsync(SqlServerDisposableFixture target, string bakPath, CancellationToken cancellationToken = default)
    {
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(target.MasterConnectionString);
        await master.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecAsync(master, $"ALTER DATABASE [{target.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;", cancellationToken).ConfigureAwait(false);
        try { await ExecAsync(master, $"RESTORE DATABASE [{target.DatabaseName}] FROM DISK = N'{bakPath}' WITH REPLACE, CHECKSUM;", cancellationToken).ConfigureAwait(false); }
        finally { await ExecAsync(master, $"ALTER DATABASE [{target.DatabaseName}] SET MULTI_USER;", CancellationToken.None).ConfigureAwait(false); }
    }

    private static async Task ExecAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
