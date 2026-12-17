// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>
/// Passo aditivo: estado de subscrição reconciliado com a Stripe. Depende de <see cref="SqlServerBillingSchema"/>.
/// Fora do contrato de produção; só corre em bases descartáveis de teste ou por operação aprovada.
/// </summary>
internal static class SqlServerBillingLifecycleSchema
{
    internal const string MigrationId = "20261105_sqlserver_billing_lifecycle";

    internal const string Script = """
        CREATE TABLE dbo.billing_subscription_state (
            account_id uniqueidentifier NOT NULL CONSTRAINT PK_billing_subscription_state PRIMARY KEY,
            provider_subscription_id nvarchar(255) NOT NULL,
            provider_customer_id nvarchar(255) NOT NULL,
            access_state nvarchar(24) NOT NULL,
            paid_from_utc datetimeoffset(7) NULL,
            paid_through_utc datetimeoffset(7) NULL,
            cancel_at_period_end bit NOT NULL,
            access_suspended bit NOT NULL,
            review_required bit NOT NULL,
            concurrent_subscription bit NOT NULL,
            reconciled_utc datetimeoffset(7) NOT NULL,
            updated_utc datetimeoffset(7) NOT NULL,
            extra_quota_bytes bigint NOT NULL CONSTRAINT DF_billing_subscription_state_extra DEFAULT(0),
            CONSTRAINT CK_billing_subscription_state_extra CHECK (extra_quota_bytes >= 0),
            CONSTRAINT fk_billing_subscription_state_account FOREIGN KEY (account_id) REFERENCES dbo.accounts(account_id),
            CONSTRAINT CK_billing_subscription_state_access CHECK (access_state IN (N'None',N'Active',N'PaymentPastDue',N'CancelScheduled',N'Canceled',N'Unpaid',N'Paused',N'Revoked')),
            CONSTRAINT CK_billing_subscription_state_period CHECK ((paid_from_utc IS NULL AND paid_through_utc IS NULL) OR (paid_from_utc IS NOT NULL AND paid_through_utc IS NOT NULL AND paid_through_utc >= paid_from_utc)));
        CREATE UNIQUE INDEX ux_billing_subscription_state_subscription ON dbo.billing_subscription_state(provider_subscription_id);
        CREATE INDEX ix_billing_subscription_state_review ON dbo.billing_subscription_state(updated_utc) WHERE review_required = 1;
        GO
        CREATE TABLE dbo.billing_lifetime_grants (
            grant_id uniqueidentifier NOT NULL CONSTRAINT PK_billing_lifetime_grants PRIMARY KEY,
            account_id uniqueidentifier NOT NULL,
            license_id uniqueidentifier NOT NULL,
            source_attempt_id uniqueidentifier NOT NULL,
            provider_session_id nvarchar(255) NOT NULL,
            status nvarchar(16) NOT NULL,
            granted_utc datetimeoffset(7) NOT NULL,
            revoked_utc datetimeoffset(7) NULL,
            CONSTRAINT fk_billing_lifetime_grants_attempt FOREIGN KEY (source_attempt_id,account_id) REFERENCES dbo.billing_checkout_attempts(attempt_id,account_id),
            CONSTRAINT CK_billing_lifetime_grants_status CHECK (status IN (N'Active',N'Revoked')),
            CONSTRAINT CK_billing_lifetime_grants_revoked CHECK ((status=N'Active' AND revoked_utc IS NULL) OR (status=N'Revoked' AND revoked_utc IS NOT NULL)));
        CREATE UNIQUE INDEX ux_billing_lifetime_grants_attempt ON dbo.billing_lifetime_grants(source_attempt_id);
        CREATE UNIQUE INDEX ux_billing_lifetime_grants_license ON dbo.billing_lifetime_grants(license_id);
        CREATE UNIQUE INDEX ux_billing_lifetime_grants_session ON dbo.billing_lifetime_grants(provider_session_id);
        CREATE UNIQUE INDEX ux_billing_lifetime_grants_account_active ON dbo.billing_lifetime_grants(account_id) WHERE status = N'Active';
        """;
}
