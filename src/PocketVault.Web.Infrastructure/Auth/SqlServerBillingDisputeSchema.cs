// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>
/// Passo aditivo do schema de billing (ADR-0083): suspensões reversíveis por disputa e o tipo de operação
/// <c>EndProCloud</c>/<c>EndLifetime</c> no trilho de revisão. Depende de <see cref="SqlServerBillingReviewSchema"/>.
/// Âmbito Sandbox, fora do contrato de produção e do baseline EF (ADR-0076 #8): por isso não é uma migration EF.
/// </summary>
internal static class SqlServerBillingDisputeSchema
{
    internal const string MigrationId = "20261111b_sqlserver_billing_disputes";

    internal const string Script = """
        CREATE TABLE dbo.billing_dispute_holds (
            dispute_id nvarchar(255) NOT NULL CONSTRAINT PK_billing_dispute_holds PRIMARY KEY,
            account_id uniqueidentifier NOT NULL,
            right_kind nvarchar(16) NOT NULL,
            status nvarchar(8) NOT NULL,
            charge_id nvarchar(255) NULL,
            last_event_id nvarchar(255) NOT NULL,
            opened_utc datetimeoffset(7) NOT NULL,
            updated_utc datetimeoffset(7) NOT NULL,
            CONSTRAINT fk_billing_dispute_holds_account FOREIGN KEY (account_id) REFERENCES dbo.accounts(account_id),
            CONSTRAINT CK_billing_dispute_holds_kind CHECK (right_kind IN (N'ProCloud',N'LifetimeLocal')),
            CONSTRAINT CK_billing_dispute_holds_status CHECK (status IN (N'Open',N'Won',N'Lost',N'Ended')));
        CREATE INDEX ix_billing_dispute_holds_account ON dbo.billing_dispute_holds(account_id,right_kind) INCLUDE (status) WHERE status IN (N'Open',N'Lost');
        CREATE INDEX ix_billing_subscription_state_customer ON dbo.billing_subscription_state(provider_customer_id);
        GO
        ALTER TABLE dbo.billing_review_case_audit DROP CONSTRAINT CK_billing_review_case_audit_operation;
        ALTER TABLE dbo.billing_review_case_audit ADD CONSTRAINT CK_billing_review_case_audit_operation
            CHECK (operation IN (N'Opened',N'StartReview',N'Resolve',N'Dismiss',N'Reopen',N'EndProCloud',N'EndLifetime'));
        """;
}
