// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Contrato estrutural das migrations de 2026-11-24 (<c>FamilyAvatarsAndRegistrationNames</c> e
/// <c>FeedbackEvaluationAndInvitations</c>): tipos, anulabilidade, CHECKs ativos e confiáveis, chave estrangeira e índices.
/// Antes só os nomes das colunas eram exigidos, pelo que a remoção do CHECK de 16 384 bytes do avatar (ou dos CHECKs/índices
/// únicos do feedback) passava na prontidão. Leituras de catálogo apenas.
/// </summary>
public static partial class SqlServerSchemaContract
{
    private const string FamilyAvatarsSql = @"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.family_member_avatars'))=5
    AND (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.family_member_avatars') AND c.is_nullable=0 AND c.is_computed=0 AND (
        (c.name IN (N'membership_id',N'avatar_id') AND c.system_type_id=36)
        OR (c.name=N'image' AND c.system_type_id=165 AND c.max_length=-1)
        OR (c.name=N'image_sha256' AND c.system_type_id=173 AND c.max_length=32)
        OR (c.name=N'updated_utc' AND c.system_type_id=43)))=5
    AND EXISTS(SELECT 1 FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.family_member_avatars') AND k.type='PK'
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'membership_id')
    AND EXISTS(SELECT 1 FROM sys.foreign_keys f WHERE f.parent_object_id=OBJECT_ID(N'dbo.family_member_avatars') AND f.name=N'FK_family_member_avatars_membership'
        AND f.referenced_object_id=OBJECT_ID(N'dbo.family_memberships') AND f.is_disabled=0 AND f.is_not_trusted=0)
    AND EXISTS(SELECT 1 FROM sys.check_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.family_member_avatars') AND k.name=N'CK_family_member_avatars_size'
        AND k.is_disabled=0 AND k.is_not_trusted=0 AND k.definition LIKE N'%16384%' AND k.definition LIKE N'%datalength%')
    AND EXISTS(SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.pending_account_registrations') AND c.name=N'display_name'
        AND c.system_type_id=231 AND c.max_length=256 AND c.is_nullable=1)
THEN 1 ELSE 0 END;";

    private const string FeedbackEvaluationSql = @"
SELECT CASE WHEN
    (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.feedback_submissions') AND (
        (c.name IN (N'answer_twofactor',N'answer_language') AND c.system_type_id=167 AND c.max_length=8 AND c.is_nullable=1)
        OR (c.name IN (N'answer_insecure',N'answer_twofactor_why',N'answer_language_why') AND c.system_type_id=231 AND c.max_length=1000 AND c.is_nullable=1)
        OR (c.name=N'submission_key_hash' AND c.system_type_id=173 AND c.max_length=32 AND c.is_nullable=1)
        OR (c.name=N'forward_state' AND c.system_type_id=167 AND c.max_length=8 AND c.is_nullable=0)))=7
    AND EXISTS(SELECT 1 FROM sys.default_constraints d JOIN sys.columns c ON c.object_id=d.parent_object_id AND c.column_id=d.parent_column_id
        WHERE d.parent_object_id=OBJECT_ID(N'dbo.feedback_submissions') AND c.name=N'forward_state' AND d.definition LIKE N'%none%')
    AND (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.feedback_submissions') AND is_disabled=0 AND is_not_trusted=0
        AND name IN (N'CK_feedback_submissions_twofactor',N'CK_feedback_submissions_language',N'CK_feedback_submissions_forward'))=3
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.feedback_submissions') AND i.name=N'UX_feedback_submissions_key'
        AND i.is_unique=1 AND i.is_disabled=0 AND i.has_filter=1
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=N'submission_key_hash')
    AND (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.feedback_invitations'))=5
    AND (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.feedback_invitations') AND (
        (c.name=N'account_id' AND c.system_type_id=36 AND c.is_nullable=0)
        OR (c.name=N'token_hash' AND c.system_type_id=173 AND c.max_length=32 AND c.is_nullable=0)
        OR (c.name=N'state' AND c.system_type_id=167 AND c.max_length=8 AND c.is_nullable=0)
        OR (c.name=N'created_utc' AND c.system_type_id=43 AND c.is_nullable=0)
        OR (c.name=N'declined_utc' AND c.system_type_id=43 AND c.is_nullable=1)))=5
    AND EXISTS(SELECT 1 FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.feedback_invitations') AND k.type='PK'
        AND (SELECT STRING_AGG(c.name,N',') WITHIN GROUP(ORDER BY ic.key_ordinal) FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
             WHERE ic.object_id=k.parent_object_id AND ic.index_id=k.unique_index_id AND ic.key_ordinal>0)=N'account_id')
    AND EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.feedback_invitations') AND name=N'CK_feedback_invitations_state' AND is_disabled=0 AND is_not_trusted=0)
    AND EXISTS(SELECT 1 FROM sys.indexes i WHERE i.object_id=OBJECT_ID(N'dbo.feedback_invitations') AND i.name=N'UX_feedback_invitations_token' AND i.is_unique=1 AND i.is_disabled=0)
THEN 1 ELSE 0 END;";

    private static async Task EnsureFamilyFeedbackContractAsync(SqlConnection connection, CancellationToken cancellationToken, SqlTransaction? transaction)
    {
        await using var avatars = new SqlCommand(FamilyAvatarsSql, connection, transaction);
        if (Convert.ToInt32(await avatars.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server family avatar schema is incompatible with this Server version.");
        await using var feedback = new SqlCommand(FeedbackEvaluationSql, connection, transaction);
        if (Convert.ToInt32(await feedback.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) != 1)
            throw new InvalidOperationException("The SQL Server feedback evaluation schema is incompatible with this Server version.");
    }
}
