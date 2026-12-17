// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Infrastructure.Auth;

/// <summary>
/// Passo aditivo: fila persistente e auditável das revisões manuais de billing. Depende de <see cref="SqlServerBillingSchema"/>.
/// Fora do contrato de produção (gate G-SQL); só corre em bases descartáveis de teste ou por operação aprovada.
/// Nada aqui altera direitos; resolver um caso só regista a decisão.
/// </summary>
internal static class SqlServerBillingReviewSchema
{
    internal const string MigrationId = "20261105b_sqlserver_billing_review";

    internal const string Script = """
        CREATE TABLE dbo.billing_review_cases (
            case_id uniqueidentifier NOT NULL CONSTRAINT PK_billing_review_cases PRIMARY KEY,
            event_id nvarchar(255) NOT NULL,
            event_type nvarchar(128) NOT NULL,
            reason_code nvarchar(48) NOT NULL,
            account_id uniqueidentifier NULL,
            attempt_id uniqueidentifier NULL,
            status nvarchar(16) NOT NULL,
            resolution_code nvarchar(24) NULL,
            opened_utc datetimeoffset(7) NOT NULL,
            updated_utc datetimeoffset(7) NOT NULL,
            closed_utc datetimeoffset(7) NULL,
            CONSTRAINT fk_billing_review_cases_event FOREIGN KEY (event_id) REFERENCES dbo.billing_webhook_inbox(event_id),
            CONSTRAINT CK_billing_review_cases_status CHECK (status IN (N'Open',N'InReview',N'Resolved',N'Dismissed')),
            CONSTRAINT CK_billing_review_cases_resolution CHECK (resolution_code IS NULL OR resolution_code IN (N'NoActionNeeded',N'HandledExternally',N'EscalatedToOwner')),
            CONSTRAINT CK_billing_review_cases_closed CHECK (
                (status IN (N'Open',N'InReview') AND closed_utc IS NULL AND resolution_code IS NULL)
                OR (status = N'Resolved' AND closed_utc IS NOT NULL AND resolution_code IS NOT NULL)
                OR (status = N'Dismissed' AND closed_utc IS NOT NULL AND resolution_code IS NULL)),
            CONSTRAINT CK_billing_review_cases_reason CHECK (LEN(reason_code) BETWEEN 1 AND 48));
        CREATE UNIQUE INDEX ux_billing_review_cases_event ON dbo.billing_review_cases(event_id);
        CREATE INDEX ix_billing_review_cases_status ON dbo.billing_review_cases(status,opened_utc);
        GO
        CREATE TABLE dbo.billing_review_case_audit (
            audit_seq bigint IDENTITY(1,1) NOT NULL,
            audit_id uniqueidentifier NOT NULL CONSTRAINT PK_billing_review_case_audit PRIMARY KEY NONCLUSTERED,
            case_id uniqueidentifier NOT NULL,
            at_utc datetimeoffset(7) NOT NULL,
            operation nvarchar(16) NOT NULL,
            from_status nvarchar(16) NULL,
            to_status nvarchar(16) NOT NULL,
            actor_kind nvarchar(16) NOT NULL,
            actor_ref nvarchar(64) NULL,
            resolution_code nvarchar(24) NULL,
            CONSTRAINT fk_billing_review_case_audit_case FOREIGN KEY (case_id) REFERENCES dbo.billing_review_cases(case_id),
            CONSTRAINT CK_billing_review_case_audit_operation CHECK (operation IN (N'Opened',N'StartReview',N'Resolve',N'Dismiss',N'Reopen')),
            CONSTRAINT CK_billing_review_case_audit_actor CHECK (actor_kind IN (N'System',N'Administrator')));
        CREATE UNIQUE CLUSTERED INDEX ux_billing_review_case_audit_seq ON dbo.billing_review_case_audit(audit_seq);
        CREATE INDEX ix_billing_review_case_audit_case ON dbo.billing_review_case_audit(case_id,audit_seq);
        GO
        CREATE TRIGGER dbo.tr_billing_review_case_audit_immutable ON dbo.billing_review_case_audit
        INSTEAD OF UPDATE, DELETE AS
        BEGIN
            THROW 51010, 'billing_review_case_audit is append-only.', 1;
        END;
        """;
}
