// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

public static partial class SqlServerSchemaContract
{
    // ADR-0091 adenda (iii): accounts.created_utc datetimeoffset NOT NULL com o valor por omissão da base.
    private const string AccountCreatedSql = @"
SELECT CASE WHEN
    EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'created_utc'
        AND c.system_type_id=43 AND c.is_nullable=0 AND c.is_computed=0 AND c.is_identity=0)
    AND EXISTS(SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
        WHERE d.parent_object_id=OBJECT_ID(N'dbo.accounts') AND c.name=N'created_utc' AND d.name=N'DF_accounts_created_utc')
THEN 1 ELSE 0 END;";

    private static async Task EnsureAccountCreatedContractAsync(SqlConnection connection, CancellationToken cancellationToken,
        SqlTransaction? transaction)
    {
        await using var command = new SqlCommand(AccountCreatedSql, connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server account creation date schema is incompatible with this Server version.");
    }
}
