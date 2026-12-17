// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>Migration aditiva para persistência de Checkout, inbox e direitos comerciais.</summary>
internal static class SqlServerBillingSchema
{
    internal const string MigrationId = "20261019_sqlserver_billing";

    internal const string Script = """
        CREATE TABLE dbo.billing_checkout_attempts (
            attempt_id uniqueidentifier NOT NULL CONSTRAINT PK_billing_checkout_attempts PRIMARY KEY,
            account_id uniqueidentifier NOT NULL,
            idempotency_key_hash binary(32) NOT NULL,
            request_hash binary(32) NOT NULL,
            commercial_plan nvarchar(32) NOT NULL,
            billing_period nvarchar(16) NOT NULL,
            addon_ids_json nvarchar(4000) NOT NULL,
            catalog_version bigint NOT NULL,
            currency char(3) NOT NULL,
            amount_minor bigint NOT NULL,
            base_price_id nvarchar(255) NOT NULL,
            addon_price_ids_json nvarchar(4000) NOT NULL,
            status nvarchar(16) NOT NULL,
            provider_session_id nvarchar(255) NULL,
            created_utc datetimeoffset(7) NOT NULL,
            session_bound_utc datetimeoffset(7) NULL,
            CONSTRAINT fk_billing_checkout_attempts_account FOREIGN KEY (account_id) REFERENCES dbo.accounts(account_id),
            CONSTRAINT CK_billing_checkout_attempts_plan CHECK (commercial_plan IN (N'LifetimeLocal',N'ProCloud')),
            CONSTRAINT CK_billing_checkout_attempts_period CHECK ((commercial_plan=N'LifetimeLocal' AND billing_period=N'OneTime') OR (commercial_plan=N'ProCloud' AND billing_period IN (N'Monthly',N'Annual'))),
            CONSTRAINT CK_billing_checkout_attempts_catalog_version CHECK (catalog_version > 0),
            CONSTRAINT CK_billing_checkout_attempts_amount CHECK (amount_minor >= 0),
            CONSTRAINT CK_billing_checkout_attempts_status CHECK (status IN (N'Pending',N'Completed',N'Expired',N'Failed')),
            CONSTRAINT CK_billing_checkout_attempts_addons_json CHECK (ISJSON(addon_ids_json)=1 AND ISJSON(addon_price_ids_json)=1),
            CONSTRAINT CK_billing_checkout_attempts_session_pair CHECK ((provider_session_id IS NULL AND session_bound_utc IS NULL) OR (provider_session_id IS NOT NULL AND session_bound_utc IS NOT NULL)));
        CREATE UNIQUE INDEX ux_billing_checkout_attempts_account_idempotency ON dbo.billing_checkout_attempts(account_id,idempotency_key_hash);
        CREATE UNIQUE INDEX ux_billing_checkout_attempts_provider_session ON dbo.billing_checkout_attempts(provider_session_id) WHERE provider_session_id IS NOT NULL;
        CREATE UNIQUE INDEX ux_billing_checkout_attempts_attempt_account ON dbo.billing_checkout_attempts(attempt_id,account_id);
        GO
        CREATE TABLE dbo.billing_webhook_inbox (
            event_id nvarchar(255) NOT NULL CONSTRAINT PK_billing_webhook_inbox PRIMARY KEY,
            attempt_id uniqueidentifier NULL,
            account_id uniqueidentifier NULL,
            event_type nvarchar(128) NOT NULL,
            event_created_utc datetimeoffset(7) NOT NULL,
            received_utc datetimeoffset(7) NOT NULL,
            status nvarchar(24) NOT NULL,
            review_required bit NOT NULL,
            processed_utc datetimeoffset(7) NULL,
            CONSTRAINT CK_billing_webhook_inbox_event_id CHECK (LEN(event_id) BETWEEN 1 AND 255),
            CONSTRAINT CK_billing_webhook_inbox_event_type CHECK (LEN(event_type) BETWEEN 1 AND 128),
            CONSTRAINT CK_billing_webhook_inbox_status CHECK (status IN (N'Received',N'Applied',N'Ignored',N'ManualReview',N'Failed')),
            CONSTRAINT CK_billing_webhook_inbox_processed CHECK ((status IN (N'Applied',N'Ignored',N'ManualReview') AND processed_utc IS NOT NULL) OR (status IN (N'Received',N'Failed') AND processed_utc IS NULL)),
            CONSTRAINT CK_billing_webhook_inbox_attempt_account CHECK ((attempt_id IS NULL AND account_id IS NULL) OR (attempt_id IS NOT NULL AND account_id IS NOT NULL)),
            CONSTRAINT fk_billing_webhook_inbox_attempt_account FOREIGN KEY (attempt_id,account_id) REFERENCES dbo.billing_checkout_attempts(attempt_id,account_id));
        CREATE INDEX ix_billing_webhook_inbox_pending ON dbo.billing_webhook_inbox(status,received_utc) INCLUDE(event_type,event_created_utc) WHERE status IN (N'Received',N'Failed');
        GO
        CREATE TABLE dbo.billing_entitlements (
            account_id uniqueidentifier NOT NULL CONSTRAINT PK_billing_entitlements PRIMARY KEY,
            provider_customer_id nvarchar(255) NULL,
            provider_subscription_id nvarchar(255) NULL,
            starts_utc datetimeoffset(7) NOT NULL,
            ends_utc datetimeoffset(7) NOT NULL,
            last_event_created_utc datetimeoffset(7) NOT NULL,
            updated_utc datetimeoffset(7) NOT NULL,
            CONSTRAINT fk_billing_entitlements_account FOREIGN KEY (account_id) REFERENCES dbo.accounts(account_id),
            CONSTRAINT CK_billing_entitlements_period CHECK (ends_utc > starts_utc));
        CREATE UNIQUE INDEX ux_billing_entitlements_provider_subscription ON dbo.billing_entitlements(provider_subscription_id) WHERE provider_subscription_id IS NOT NULL;
        """;
}
