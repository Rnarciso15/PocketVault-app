// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.IntegrationTests.Rehearsal;

/// <summary>
/// Dados exclusivamente sintéticos e representativos para uma base no esquema de produção anterior às migrations de
/// 2026-11-17/24: contas com e sem email verificado, nomes iguais ao email, famílias, subscrições Sandbox, registos cifrados
/// (bytes aleatórios), documentos, feedback antigo e outbox. Nenhum valor é real; os emails usam o domínio reservado
/// <c>example.invalid</c>. O nome vazio não existe no esquema base (CHECK <c>len(display_name) &gt;= 1</c>): o «sem nome» das
/// contas antigas é o nome igual ao email. Executar com <c>QUOTED_IDENTIFIER ON</c> (SqlClient e <c>sqlcmd -I</c>).
/// </summary>
public static class SyntheticBaselineSeed
{
    /// <summary>Identificadores fixos usados pelos testes e pelo plano de migração.</summary>
    public static readonly Guid AccountVerifiedNamed = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    public static readonly Guid AccountNameIsEmail = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    public static readonly Guid AccountUnverified = Guid.Parse("00000000-0000-0000-0000-0000000000a3");
    public static readonly Guid FamilyHolder = Guid.Parse("00000000-0000-0000-0000-0000000000a5");
    public static readonly Guid FamilyMemberNameIsEmail = Guid.Parse("00000000-0000-0000-0000-0000000000a6");
    public static readonly Guid FamilyMembership = Guid.Parse("00000000-0000-0000-0000-00000000e0a6");
    public static readonly Guid DeletedTombstone = Guid.Parse("00000000-0000-0000-0000-0000000000a9");

    public static async Task SeedAsync(string connectionString, bool withBillingSandbox, CancellationToken cancellationToken = default)
    {
        await RunAsync(connectionString, CoreSql, cancellationToken).ConfigureAwait(false);
        if (!withBillingSandbox) return;
    }

    private static async Task RunAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
    public const string CoreSql = """
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
DECLARE @h nvarchar(2048) = N'$argon2id$synthetic$0123456789abcdef0123456789abcdef';

-- Contas: com e sem email verificado, nome igual ao email, nome com acentos/CJK, tombstone.
INSERT dbo.accounts(account_id,display_name,status,email_normalized,password_hash,email_verified,auth_revoked_utc,deleted_utc) VALUES
 ('00000000-0000-0000-0000-0000000000a1',N'Ana Silva',1,N'ana@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a2',N'bruno@example.invalid',1,N'bruno@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a3',N'carla@example.invalid',1,N'carla@example.invalid',@h,0,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a4',N'Diogo',1,N'diogo@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a5',N'Elisa Costa',1,N'elisa@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a6',N'filipe@example.invalid',1,N'filipe@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a7',N'Graça Lopes',1,N'graca@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a8',N'Hugo',1,N'hugo@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000a9',N'conta eliminada',2,NULL,NULL,0,@now,@now),
 ('00000000-0000-0000-0000-0000000000aa',N'Inês Ünïcode 日本',1,N'ines@example.invalid',@h,1,NULL,NULL),
 ('00000000-0000-0000-0000-0000000000ab',N'I',1,N'ivo@example.invalid',@h,0,NULL,NULL);

-- Cofres: cabeçalho, pertença, estado e registos cifrados sintéticos (bytes aleatórios; o servidor nunca vê claro).
INSERT dbo.vaults(vault_id) VALUES ('00000000-0000-0000-0000-0000000000b1'),('00000000-0000-0000-0000-0000000000b2'),('00000000-0000-0000-0000-0000000000b4'),('00000000-0000-0000-0000-0000000000b5'),('00000000-0000-0000-0000-0000000000ba');
INSERT dbo.vault_headers(vault_id,format_version,schema_version,kdf_algorithm,kdf_memory_kib,kdf_iterations,kdf_parallelism,salt,vault_key_id,wrapped_vault_key,created_utc)
SELECT v,1,1,1,19456,2,1,CRYPT_GEN_RANDOM(16),NEWID(),CRYPT_GEN_RANDOM(60),@now FROM (VALUES
 (CAST('00000000-0000-0000-0000-0000000000b1' AS uniqueidentifier)),('00000000-0000-0000-0000-0000000000b2'),('00000000-0000-0000-0000-0000000000b4'),('00000000-0000-0000-0000-0000000000b5'),('00000000-0000-0000-0000-0000000000ba')) x(v);
INSERT dbo.vault_memberships(account_id,vault_id,role) VALUES
 ('00000000-0000-0000-0000-0000000000a1','00000000-0000-0000-0000-0000000000b1',1),
 ('00000000-0000-0000-0000-0000000000a2','00000000-0000-0000-0000-0000000000b2',1),
 ('00000000-0000-0000-0000-0000000000a4','00000000-0000-0000-0000-0000000000b4',1),
 ('00000000-0000-0000-0000-0000000000a5','00000000-0000-0000-0000-0000000000b5',1),
 ('00000000-0000-0000-0000-0000000000aa','00000000-0000-0000-0000-0000000000ba',1);
INSERT dbo.vault_state(vault_id,store_version) VALUES ('00000000-0000-0000-0000-0000000000b1',12),('00000000-0000-0000-0000-0000000000b2',3),('00000000-0000-0000-0000-0000000000b4',0),('00000000-0000-0000-0000-0000000000b5',40),('00000000-0000-0000-0000-0000000000ba',7);
;WITH n AS (SELECT TOP (60) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) i FROM sys.all_objects),
 v AS (SELECT * FROM (VALUES (CAST('00000000-0000-0000-0000-0000000000b1' AS uniqueidentifier)),('00000000-0000-0000-0000-0000000000b2'),('00000000-0000-0000-0000-0000000000b5'),('00000000-0000-0000-0000-0000000000ba')) q(vault_id))
INSERT dbo.encrypted_vault_records(vault_id,record_type,record_id,revision,envelope,is_deleted,updated_utc)
SELECT v.vault_id,(n.i % 3)+1,NEWID(),(n.i % 5)+1,CASE WHEN n.i % 7=0 THEN NULL ELSE CRYPT_GEN_RANDOM(CAST(64+(n.i*13) AS int)) END,CASE WHEN n.i % 7=0 THEN 1 ELSE 0 END,DATEADD(minute,-n.i,@now) FROM v CROSS JOIN n;
-- Documentos: um confirmado (estado 2) e um em envio (estado 1) por cofre com documentos.
INSERT dbo.document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,ciphertext_bytes,header,created_utc,committed_utc,last_activity_utc,document_record_id,lifecycle_managed) VALUES
 ('00000000-0000-0000-0000-0000000000b1','00000000-0000-0000-0000-0000000000d1',2,1,1000,1100,CRYPT_GEN_RANDOM(32),@now,@now,@now,NEWID(),1),
 ('00000000-0000-0000-0000-0000000000b1','00000000-0000-0000-0000-0000000000d2',2,3,300000,300500,CRYPT_GEN_RANDOM(32),@now,@now,@now,NEWID(),1),
 ('00000000-0000-0000-0000-0000000000b5','00000000-0000-0000-0000-0000000000d3',2,1,2048,2200,CRYPT_GEN_RANDOM(32),@now,@now,@now,NEWID(),1);
INSERT dbo.document_contents(vault_id,content_id,state,total_chunks,total_plaintext_bytes,created_utc,last_activity_utc,lifecycle_managed) VALUES
 ('00000000-0000-0000-0000-0000000000b1','00000000-0000-0000-0000-0000000000d4',1,2,5000,@now,@now,1);
UPDATE dbo.cloud_storage_usage SET used_bytes =
   ISNULL((SELECT SUM(CAST(DATALENGTH(envelope) AS bigint)) FROM dbo.encrypted_vault_records WHERE is_deleted=0),0)
 + ISNULL((SELECT SUM(ciphertext_bytes) FROM dbo.document_contents WHERE state=2),0) WHERE singleton=1;

-- Fotografia de perfil, demonstração Pro Cloud e convite do beta.
IF OBJECT_ID(N'dbo.account_profile_photos') IS NOT NULL
    EXEC(N'INSERT dbo.account_profile_photos(account_id,photo_data) VALUES (''00000000-0000-0000-0000-0000000000a1'',CRYPT_GEN_RANDOM(2000));');
INSERT dbo.pro_cloud_demo_terms(account_id,started_utc,expires_utc,renewals,updated_utc) VALUES ('00000000-0000-0000-0000-0000000000a1',DATEADD(day,-3,@now),DATEADD(day,27,@now),0,@now);

-- Onboarding académico: Pro Cloud pago (Sandbox), Família paga, Grátis sem checkout.
INSERT dbo.academic_account_onboarding(account_id,[plan],mfa_confirmed,email_confirmed,checkout_attempt_id,provider_session_id,payment_confirmed,activated_utc,revision,checkout_generation) VALUES
 ('00000000-0000-0000-0000-0000000000a1',2,1,1,'00000000-0000-0000-0000-0000000000c1',N'cs_test_synthetic_1',1,@now,3,1),
 ('00000000-0000-0000-0000-0000000000a5',3,1,1,'00000000-0000-0000-0000-0000000000c5',N'cs_test_synthetic_5',1,@now,3,1),
 ('00000000-0000-0000-0000-0000000000a4',0,1,1,NULL,NULL,0,@now,1,0);

-- Família: titular a5 com cinco lugares; membros a6 (ativo), a7 (ativo), a8 (saiu); convite pendente e auditoria.
INSERT dbo.family_groups(group_id,holder_account_id,seats,pool_quota_bytes,dissolved,dissolved_reason,revision) VALUES ('00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-0000000000a5',5,10000000000,0,NULL,4);
INSERT dbo.family_memberships(membership_id,group_id,account_id,role,is_active,ended_utc,ended_reason) VALUES
 ('00000000-0000-0000-0000-00000000e0a5','00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-0000000000a5',2,1,NULL,NULL),
 ('00000000-0000-0000-0000-00000000e0a6','00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-0000000000a6',1,1,NULL,NULL),
 ('00000000-0000-0000-0000-00000000e0a7','00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-0000000000a7',1,1,NULL,NULL),
 ('00000000-0000-0000-0000-00000000e0a8','00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-0000000000a8',1,0,@now,1);
INSERT dbo.family_member_caps(group_id,account_id,cap_bytes) VALUES ('00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-0000000000a6',1000000000);
INSERT dbo.family_invites(invite_id,group_id,code_hash,created_utc,expires_utc,accepted_utc,revoked_utc) VALUES
 (NEWID(),'00000000-0000-0000-0000-0000000000f1',CRYPT_GEN_RANDOM(32),@now,DATEADD(day,7,@now),NULL,NULL);
INSERT dbo.family_audit(audit_id,group_id,action,actor_account_id,created_utc) VALUES
 (NEWID(),'00000000-0000-0000-0000-0000000000f1',N'cap-set','00000000-0000-0000-0000-0000000000a5',@now);

-- Feedback antigo (sem as colunas de avaliação nem encaminhamento).
INSERT dbo.feedback_submissions(id,kind,category,status,created_utc,comment,rating,display_name,email,subject,consent_publish,consent_name,published,usability,performance,design,features,value_rating,support_rating,recommendation,used_support,value_context,plan_name,app_version,platform,withdrawal_hash,withdrawn_utc,privacy_notice_version) VALUES
 (NEWID(),N'feedback',N'experience',N'new',@now,N'Gostei muito da interface (texto sintético).',5,NULL,NULL,NULL,0,0,0,5,4,5,4,4,NULL,9,0,N'free',N'free',N'1.0.0',N'web',NULL,NULL,N'2026-11'),
 (NEWID(),N'feedback',N'suggestion',N'reviewing',@now,N'Falta importar de outro gestor (sintético).',3,N'Ana S.',NULL,NULL,1,1,1,3,3,3,3,3,NULL,6,0,N'paid',N'pro-cloud',N'1.0.0',N'desktop',CRYPT_GEN_RANDOM(32),NULL,N'2026-11'),
 (NEWID(),N'support',N'problem',N'new',@now,N'Não consigo sincronizar (sintético).',NULL,NULL,N'suporte@example.invalid',N'Sincronização',0,0,0,NULL,NULL,NULL,NULL,NULL,NULL,NULL,1,N'not-applicable',NULL,NULL,N'web',NULL,NULL,N'2026-11'),
 (NEWID(),N'feedback',N'other',N'resolved',DATEADD(day,-40,@now),N'Retirado pelo autor (sintético).',4,NULL,NULL,NULL,0,0,0,4,4,4,4,4,NULL,8,0,N'free',N'free',N'0.9.0',N'web',CRYPT_GEN_RANDOM(32),DATEADD(day,-39,@now),N'2026-11');

-- Outbox de email (payload só em pending/processing), registos pendentes antigos (sem nome) e convite do beta.
INSERT dbo.transactional_email_outbox(message_id,account_id,payload,state,attempts,created_utc,expires_utc,next_attempt_utc,completed_utc) VALUES
 (NEWID(),'00000000-0000-0000-0000-0000000000a3',CRYPT_GEN_RANDOM(300),N'pending',0,@now,DATEADD(hour,1,@now),@now,NULL),
 (NEWID(),'00000000-0000-0000-0000-0000000000a1',NULL,N'sent',1,DATEADD(day,-2,@now),DATEADD(day,-1,@now),DATEADD(day,-2,@now),DATEADD(day,-2,@now)),
 (NEWID(),NULL,NULL,N'failed',4,DATEADD(day,-2,@now),DATEADD(day,-1,@now),DATEADD(day,-2,@now),DATEADD(day,-2,@now));
INSERT dbo.pending_account_registrations(registration_id,account_id,email_normalized,password_hash,created_utc,expires_utc,consumed_utc,invite_id,academic_plan) VALUES
 (NEWID(),NEWID(),N'pendente@example.invalid',@h,DATEADD(minute,-30,@now),DATEADD(minute,-20,@now),NULL,NULL,1),
 (NEWID(),'00000000-0000-0000-0000-0000000000a1',N'ana@example.invalid',@h,DATEADD(day,-9,@now),DATEADD(day,-9,DATEADD(minute,10,@now)),DATEADD(day,-9,DATEADD(minute,2,@now)),NULL,2);
COMMIT TRANSACTION;
""";

    public const string BillingSandboxSql = """
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
-- Subscricoes Sandbox (Stripe em modo de teste, ids sinteticos): Pro Cloud mensal e Familia anual.
INSERT dbo.billing_checkout_attempts(attempt_id,account_id,idempotency_key_hash,request_hash,commercial_plan,billing_period,addon_ids_json,catalog_version,currency,amount_minor,base_price_id,addon_price_ids_json,status,provider_session_id,created_utc,session_bound_utc) VALUES
 ('00000000-0000-0000-0000-0000000000c1','00000000-0000-0000-0000-0000000000a1',CRYPT_GEN_RANDOM(32),CRYPT_GEN_RANDOM(32),N'ProCloud',N'Monthly',N'[]',1,'EUR',299,N'price_test_pro_monthly',N'[]',N'Completed',N'cs_test_synthetic_1',@now,@now),
 ('00000000-0000-0000-0000-0000000000c5','00000000-0000-0000-0000-0000000000a5',CRYPT_GEN_RANDOM(32),CRYPT_GEN_RANDOM(32),N'FamilyCloud',N'Annual',N'[]',1,'EUR',4990,N'price_test_family_annual',N'[]',N'Completed',N'cs_test_synthetic_5',@now,@now);
INSERT dbo.billing_webhook_inbox(event_id,attempt_id,account_id,event_type,event_created_utc,received_utc,status,review_required,processed_utc) VALUES
 (N'evt_test_synthetic_1','00000000-0000-0000-0000-0000000000c1','00000000-0000-0000-0000-0000000000a1',N'checkout.session.completed',@now,@now,N'Applied',0,@now),
 (N'evt_test_synthetic_2',NULL,NULL,N'invoice.paid',@now,@now,N'Received',0,NULL);
INSERT dbo.billing_entitlements(account_id,provider_customer_id,provider_subscription_id,starts_utc,ends_utc,last_event_created_utc,updated_utc) VALUES
 ('00000000-0000-0000-0000-0000000000a1',N'cus_test_synthetic_1',N'sub_test_synthetic_1',DATEADD(day,-3,@now),DATEADD(day,27,@now),@now,@now);
INSERT dbo.billing_subscription_state(account_id,provider_subscription_id,provider_customer_id,access_state,paid_from_utc,paid_through_utc,cancel_at_period_end,access_suspended,review_required,concurrent_subscription,reconciled_utc,updated_utc,extra_quota_bytes) VALUES
 ('00000000-0000-0000-0000-0000000000a1',N'sub_test_synthetic_1',N'cus_test_synthetic_1',N'Active',DATEADD(day,-3,@now),DATEADD(day,27,@now),0,0,0,0,@now,@now,0);
INSERT dbo.billing_family_subscription_state(account_id,group_id,provider_subscription_id,provider_customer_id,access_state,paid_from_utc,paid_through_utc,cancel_at_period_end,access_suspended,review_required,concurrent_subscription,reconciled_utc,updated_utc,extra_quota_bytes) VALUES
 ('00000000-0000-0000-0000-0000000000a5','00000000-0000-0000-0000-0000000000f1',N'sub_test_synthetic_5',N'cus_test_synthetic_5',N'Active',DATEADD(day,-10,@now),DATEADD(day,355,@now),0,0,0,0,@now,@now,0);
COMMIT TRANSACTION;
""";
}
