/*
  PocketVault Web - privilegios minimos do runtime nas tabelas billing_* (SO Sandbox; ADR-0076 #8, ADR-0083).

  Fora do contrato de producao: so se aplica a uma base onde o comando de Sandbox criou o schema de billing. Sem DELETE,
  sem DDL, UPDATE por coluna. Complementa (nao substitui) Grant-RuntimePermissions.sql.

  Uso: sqlcmd -b -d <base> -i Grant-BillingSandboxRuntimePermissions.sql -v RuntimeRole="<papel>"
  Fonte: BillingRuntimeGrantMatrix; RuntimeGrantScriptDriftTests impede deriva.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF LEN(N'$(RuntimeRole)') NOT BETWEEN 1 AND 128 OR N'$(RuntimeRole)' LIKE N'%[^A-Za-z0-9_]%'
    THROW 50000, N'O nome do papel de runtime e invalido (so letras, digitos e sublinhado); nada foi concedido.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name=N'$(RuntimeRole)' AND type='R' AND is_fixed_role=0 AND name<>N'public')
    THROW 50000, N'O papel de runtime indicado nao existe nesta base de dados como papel nao fixo; nada foi concedido.', 1;

BEGIN TRANSACTION;

GRANT SELECT ON OBJECT::dbo.[billing_checkout_attempts] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_checkout_attempts] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_webhook_inbox] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_webhook_inbox] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_entitlements] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_entitlements] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_subscription_state] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_subscription_state] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_family_subscription_state] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_family_subscription_state] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_lifetime_grants] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_lifetime_grants] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_review_cases] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_review_cases] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_review_case_audit] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_review_case_audit] TO [$(RuntimeRole)];
GRANT SELECT ON OBJECT::dbo.[billing_dispute_holds] TO [$(RuntimeRole)];
GRANT INSERT ON OBJECT::dbo.[billing_dispute_holds] TO [$(RuntimeRole)];
GRANT UPDATE ([status],[provider_session_id],[session_bound_utc]) ON OBJECT::dbo.[billing_checkout_attempts] TO [$(RuntimeRole)];
GRANT UPDATE ([provider_customer_id],[provider_subscription_id],[starts_utc],[ends_utc],[last_event_created_utc],[updated_utc]) ON OBJECT::dbo.[billing_entitlements] TO [$(RuntimeRole)];
GRANT UPDATE ([provider_subscription_id],[provider_customer_id],[access_state],[paid_from_utc],[paid_through_utc],[cancel_at_period_end],[access_suspended],[review_required],[concurrent_subscription],[reconciled_utc],[updated_utc],[extra_quota_bytes]) ON OBJECT::dbo.[billing_subscription_state] TO [$(RuntimeRole)];
GRANT UPDATE ([provider_subscription_id],[provider_customer_id],[access_state],[paid_from_utc],[paid_through_utc],[cancel_at_period_end],[access_suspended],[review_required],[concurrent_subscription],[reconciled_utc],[updated_utc],[extra_quota_bytes],[group_id]) ON OBJECT::dbo.[billing_family_subscription_state] TO [$(RuntimeRole)];
GRANT UPDATE ([status],[resolution_code],[updated_utc],[closed_utc]) ON OBJECT::dbo.[billing_review_cases] TO [$(RuntimeRole)];
GRANT UPDATE ([status],[charge_id],[last_event_id],[updated_utc]) ON OBJECT::dbo.[billing_dispute_holds] TO [$(RuntimeRole)];
GRANT UPDATE ([status],[revoked_utc]) ON OBJECT::dbo.[billing_lifetime_grants] TO [$(RuntimeRole)];

COMMIT TRANSACTION;
