// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerMigrationCatalogTests
{
    [Fact]
    public void Durable_email_proof_migration_has_one_canonical_id()
    {
        var ids = SqlServerAuthSchemaMigrator.GetMigrationIds();

        Assert.Equal(1, ids.Count(id => id == "20261105_account_email_verification_proofs"));
        Assert.Equal(1, ids.Count(id => id == "20261105_authentication_revocation_epoch"));
        Assert.Equal(1, ids.Count(id => id == "20261102_document_content_lifecycle"));
        Assert.Contains("20261102_account_email_tokens", ids);
        Assert.Contains("20261102_transactional_email_outbox", ids);
        Assert.Contains("20261103_desktop_account_auth", ids);
        Assert.Contains("20261104_account_email_verification_contract", ids);
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Proof_schema_is_in_the_canonical_contract()
    {
        Assert.Contains("account_email_proofs", SqlServerSchemaContract.RequiredTableNames);
        Assert.Contains("account_email_proofs.account_id", SqlServerSchemaContract.RequiredColumnNames);
        Assert.Contains("account_email_proofs.email_normalized", SqlServerSchemaContract.RequiredColumnNames);
        Assert.Contains("account_email_proofs.verification_event_id", SqlServerSchemaContract.RequiredColumnNames);
        Assert.Contains("account_email_proofs.method", SqlServerSchemaContract.RequiredColumnNames);
        Assert.Contains("account_email_proofs.confirmed_utc", SqlServerSchemaContract.RequiredColumnNames);
        Assert.Contains("accounts.auth_revoked_utc", SqlServerSchemaContract.RequiredColumnNames);
        Assert.Contains("webauthn_challenges.created_utc", SqlServerSchemaContract.RequiredColumnNames);
    }

    [Fact]
    public void Email_migrations_keep_their_declared_order_and_the_quota_lock_migration_comes_last()
    {
        var ids = SqlServerAuthSchemaMigrator.GetMigrationIds().ToList();
        string[] expectedTail =
        [
            "20261102_account_email_tokens", "20261102_transactional_email_outbox", "20261103_desktop_account_auth",
            "20261104_account_email_verification_contract", "20261105_account_email_verification_proofs",
            "20261105_authentication_revocation_epoch", "20261102_document_content_lifecycle", "20261110_account_quota_locks"
        ];
        Assert.Equal(expectedTail, ids.Skip(ids.Count - expectedTail.Length));
        Assert.Equal("20261024_document_upload_activity", ids[ids.Count - expectedTail.Length - 1]);
        Assert.Contains("account_quota_locks", SqlServerSchemaContract.RequiredTableNames);
        foreach (var table in new[] { "desktop_account_devices", "desktop_account_authorization_codes", "account_email_tokens", "transactional_email_outbox", "account_email_proofs" })
            Assert.Contains(table, SqlServerSchemaContract.RequiredTableNames);
    }
}
