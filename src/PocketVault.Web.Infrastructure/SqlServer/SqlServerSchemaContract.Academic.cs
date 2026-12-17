// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
namespace PocketVault.Web.Infrastructure.SqlServer;

public static partial class SqlServerSchemaContract
{
    private static async Task EnsureAcademicContractAsync(SqlConnection connection, CancellationToken ct, SqlTransaction? transaction)
    {
        const string sql = """
SELECT CASE WHEN
    EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.pending_account_registrations') AND name=N'academic_plan' AND system_type_id=56 AND is_nullable=1)
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.pending_account_registrations') AND name=N'CK_pending_academic_plan' AND is_disabled=0 AND is_not_trusted=0)
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.academic_account_onboarding'))=10
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.academic_account_onboarding') AND is_disabled=0 AND is_not_trusted=0
        AND name IN(N'CK_academic_onboarding_plan',N'CK_academic_onboarding_revision',N'CK_academic_onboarding_checkout',N'CK_academic_onboarding_payment',N'CK_academic_onboarding_activation'))=5
    AND EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.academic_account_onboarding') AND referenced_object_id=OBJECT_ID(N'dbo.accounts') AND is_disabled=0 AND is_not_trusted=0)
    AND EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.family_memberships') AND name=N'ux_family_memberships_active_account' AND is_unique=1 AND has_filter=1 AND is_disabled=0)
    AND EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.family_memberships') AND name=N'ux_family_memberships_active_holder' AND is_unique=1 AND has_filter=1 AND is_disabled=0)
    AND EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.family_groups') AND name=N'dissolved_reason' AND system_type_id=56 AND is_nullable=1)
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.family_groups') AND name=N'CK_family_groups_dissolution_reason' AND is_disabled=0 AND is_not_trusted=0)
    AND EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.family_invites') AND name=N'ux_family_invites_hash' AND is_unique=1 AND is_disabled=0)
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.family_invites') AND is_disabled=0 AND is_not_trusted=0
        AND name IN(N'CK_family_invites_hash',N'CK_family_invites_window',N'CK_family_invites_terminal'))=3
    AND EXISTS(SELECT 1 FROM sys.triggers t WHERE t.name=N'trg_family_audit_immutable' AND t.parent_id=OBJECT_ID(N'dbo.family_audit') AND t.is_disabled=0 AND t.is_instead_of_trigger=0
        AND (SELECT COUNT(*) FROM sys.trigger_events e WHERE e.object_id=t.object_id AND e.type_desc IN(N'UPDATE',N'DELETE'))=2
        AND OBJECT_DEFINITION(t.object_id) LIKE N'%ROLLBACK TRANSACTION%')
    AND (SELECT COUNT(*) FROM (VALUES
        (N'extension_grants',N'CK_extension_grants_scope'),
        (N'extension_auth_transactions',N'CK_extension_auth_transactions_scope'),
        (N'extension_authorization_codes',N'CK_extension_authorization_codes_scope')) e(table_name,constraint_name)
        JOIN sys.check_constraints c ON c.parent_object_id=OBJECT_ID(N'dbo.'+e.table_name) AND c.name=e.constraint_name
        WHERE c.is_disabled=0 AND c.is_not_trusted=0
        AND LOWER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(c.definition,N'[',N''),N']',N''),N'(',N''),N')',N''),N' ',N''),NCHAR(9),N''),NCHAR(10),N''),NCHAR(13),N''))
            =N'scopecollatelatin1_general_100_bin2=n''vault.read''anddatalengthscope=datalengthn''vault.read''orscopecollatelatin1_general_100_bin2=n''vault.readvault.entries.write''anddatalengthscope=datalengthn''vault.readvault.entries.write''')=3
THEN 1 ELSE 0 END;
""";
        await using var command = new SqlCommand(sql, connection, transaction);
        if (Convert.ToInt32(await command.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server academic onboarding or Family schema is incompatible with this Server version.");
    }
}
