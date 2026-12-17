// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

public static partial class SqlServerSchemaContract
{
    private const string CloudStorageUsageSql = @"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.cloud_storage_usage'))=2
    AND (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.cloud_storage_usage') AND c.is_computed=0 AND c.is_identity=0 AND (
        (c.name=N'singleton' AND c.system_type_id=104 AND c.is_nullable=0)
        OR (c.name=N'used_bytes' AND c.system_type_id=127 AND c.is_nullable=1)))=2
    AND EXISTS(SELECT 1 FROM sys.key_constraints k JOIN sys.indexes i ON i.object_id=k.parent_object_id AND i.index_id=k.unique_index_id
        WHERE k.parent_object_id=OBJECT_ID(N'dbo.cloud_storage_usage') AND k.type='PK' AND k.name=N'PK_cloud_storage_usage'
        AND i.is_disabled=0 AND i.is_hypothetical=0
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic
             JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'singleton')
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_storage_usage'))=2
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_storage_usage')
        AND name=N'CK_cloud_storage_usage_singleton' AND is_disabled=0 AND is_not_trusted=0
        AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N' ',N''),N'(',N''),N')',N''),NCHAR(9),N''))=N'singleton=1')
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.cloud_storage_usage')
        AND name=N'CK_cloud_storage_usage_bytes' AND is_disabled=0 AND is_not_trusted=0
        AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(definition,N'[',N''),N']',N''),N' ',N''),N'(',N''),N')',N''),NCHAR(9),N''))=N'used_bytesisnullorused_bytes>=0')
    AND (SELECT COUNT(*) FROM dbo.cloud_storage_usage)=1
    AND EXISTS(SELECT 1 FROM dbo.cloud_storage_usage WHERE singleton=1 AND used_bytes IS NOT NULL AND used_bytes>=0)
THEN 1 ELSE 0 END;";

    private static async Task EnsureCloudStorageUsageContractAsync(SqlConnection connection, CancellationToken cancellationToken,
        SqlTransaction? transaction)
    {
        await using var command = new SqlCommand(CloudStorageUsageSql, connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server cloud storage usage schema is incompatible or its counter is not initialized.");
    }
}
