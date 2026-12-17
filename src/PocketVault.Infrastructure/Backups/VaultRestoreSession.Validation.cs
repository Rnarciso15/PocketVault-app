// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;
using PocketVault.Core.Backups;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.Infrastructure.Backups;

public sealed partial class VaultRestoreSession
{
    private static async Task RequireHealthyDatabaseAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            using var integrity = connection.CreateCommand();
            integrity.CommandText = "PRAGMA integrity_check;";
            if (!string.Equals(Convert.ToString(await integrity.ExecuteScalarAsync(cancellationToken)), "ok", StringComparison.OrdinalIgnoreCase))
                throw new FullBackupFormatException("A base de dados do backup não passa na verificação de integridade.");
            using var header = connection.CreateCommand();
            header.CommandText = "SELECT COUNT(*) FROM vault_header WHERE singleton = 1;";
            if (Convert.ToInt64(await header.ExecuteScalarAsync(cancellationToken)) != 1)
                throw new FullBackupFormatException("O backup não contém um cabeçalho de cofre válido.");
        }
        catch (SqliteException exception)
        {
            throw new FullBackupFormatException("O backup não é uma base de dados do PocketVault.", exception);
        }
    }
}
