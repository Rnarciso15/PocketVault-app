// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using PocketVault.WebBackup.Recovery;

namespace PocketVault.WebBackup.Acquisition;

/// <summary>Lê o cabeçalho de um .bak com <c>RESTORE HEADERONLY</c> na LocalDB descartável (a mesma regra do <c>restore-check</c>); não restaura nada.</summary>
public static class SqlBakHeaderReader
{
    public static async Task<BakHeader> ReadAsync(string connectionString, string bakPath, CancellationToken cancellationToken)
    {
        if (!DisposableSqlTarget.IsAllowedConnectionString(connectionString))
            throw new InvalidOperationException("The backup header can only be read on a local disposable SQL target.");
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master",
            PersistSecurityInfo = false,
            ConnectTimeout = 10,
            ApplicationName = "PocketVault.WebBackup.ImportBak"
        };
        try
        {
            await using var connection = new SqlConnection(builder.ConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand("RESTORE HEADERONLY FROM DISK = @path;", connection) { CommandTimeout = 120 };
            command.Parameters.Add("@path", System.Data.SqlDbType.NVarChar, 512).Value = Path.GetFullPath(bakPath);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var typeOrdinal = reader.GetOrdinal("BackupType");
            var finishOrdinal = reader.GetOrdinal("BackupFinishDate");
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                throw new BackupAcquisitionException("BAK_HEADER_INVALID", "The backup file has no backup set.");
            var header = new BakHeader(Convert.ToInt32(reader.GetValue(typeOrdinal), System.Globalization.CultureInfo.InvariantCulture),
                reader.GetDateTime(finishOrdinal));
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                throw new BackupAcquisitionException("BAK_HEADER_INVALID", "The backup file must hold exactly one backup set.");
            return header;
        }
        catch (SqlException)
        {
            throw new BackupAcquisitionException("BAK_HEADER_INVALID", "The backup header could not be read as a SQL Server backup.");
        }
    }
}
