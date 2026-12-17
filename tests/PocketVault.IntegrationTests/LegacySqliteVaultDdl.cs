// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.IntegrationTests;

// DDL do código anterior à migração para EF Core (commit 4cd6d365), copiado literalmente de
// SqliteVaultRepository*.cs. É a referência de compatibilidade do formato em disco (ADR-0068).
internal static class LegacySqliteVaultDdl
{
    public const string Core = """
        CREATE TABLE IF NOT EXISTS vault_header (
            singleton INTEGER PRIMARY KEY CHECK (singleton = 1), format_version INTEGER NOT NULL,
            schema_version INTEGER NOT NULL, vault_id BLOB NOT NULL CHECK (length(vault_id) = 16),
            kdf_algorithm INTEGER NOT NULL, kdf_memory_kib INTEGER NOT NULL, kdf_iterations INTEGER NOT NULL,
            kdf_parallelism INTEGER NOT NULL, salt BLOB NOT NULL CHECK (length(salt) = 16),
            vault_key_id BLOB NOT NULL CHECK (length(vault_key_id) = 16), wrapped_vault_key BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS entries (
            entry_id BLOB PRIMARY KEY NOT NULL CHECK (length(entry_id) = 16), revision INTEGER NOT NULL CHECK (revision > 0), envelope BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS vault_security (
            singleton INTEGER PRIMARY KEY CHECK (singleton = 1), vault_id BLOB NOT NULL CHECK (length(vault_id) = 16),
            generation INTEGER NOT NULL CHECK (generation > 0), metadata BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS migrations (schema_version INTEGER PRIMARY KEY, applied_utc TEXT NOT NULL);
        """;

    public const string Notes = "CREATE TABLE IF NOT EXISTS notes (note_id BLOB PRIMARY KEY NOT NULL CHECK (length(note_id) = 16), revision INTEGER NOT NULL CHECK (revision > 0), envelope BLOB NOT NULL);";

    public const string Documents = """
        CREATE TABLE IF NOT EXISTS documents (
            document_id BLOB PRIMARY KEY NOT NULL CHECK (length(document_id) = 16),
            revision INTEGER NOT NULL CHECK (revision > 0),
            envelope BLOB NOT NULL);
        """;

    public const string RecoveryKit = """
        CREATE TABLE IF NOT EXISTS vault_recovery_kit (
            singleton INTEGER PRIMARY KEY CHECK (singleton = 1), vault_id BLOB NOT NULL CHECK (length(vault_id)=16),
            recovery_id BLOB NOT NULL CHECK (length(recovery_id)=16), generation INTEGER NOT NULL CHECK (generation > 0),
            descriptor BLOB NOT NULL CHECK (length(descriptor)=191));
        """;

    public const string Sync = """
        CREATE TABLE IF NOT EXISTS sync_outbox (
            operation_id BLOB PRIMARY KEY NOT NULL CHECK (length(operation_id) = 16),
            record_type INTEGER NOT NULL CHECK (record_type BETWEEN 1 AND 3),
            operation_kind INTEGER NOT NULL CHECK (operation_kind BETWEEN 1 AND 3),
            record_id BLOB NOT NULL CHECK (length(record_id) = 16),
            expected_revision INTEGER NULL CHECK (expected_revision IS NULL OR expected_revision > 0),
            revision INTEGER NOT NULL CHECK (revision > 0),
            envelope BLOB NULL,
            idempotency_key BLOB NOT NULL UNIQUE CHECK (length(idempotency_key) = 16),
            created_utc TEXT NOT NULL,
            state INTEGER NOT NULL CHECK (state BETWEEN 1 AND 3),
            CHECK ((operation_kind = 3 AND envelope IS NULL) OR
                   (operation_kind IN (1, 2) AND envelope IS NOT NULL)),
            CHECK ((operation_kind = 1 AND expected_revision IS NULL) OR
                   (operation_kind IN (2, 3) AND expected_revision IS NOT NULL)));
        CREATE TABLE IF NOT EXISTS sync_cursor (
            singleton INTEGER PRIMARY KEY CHECK (singleton = 1),
            store_version INTEGER NOT NULL CHECK (store_version >= 0));
        CREATE TABLE IF NOT EXISTS sync_tombstones (
            record_type INTEGER NOT NULL CHECK (record_type BETWEEN 1 AND 3),
            record_id BLOB NOT NULL CHECK (length(record_id) = 16),
            revision INTEGER NOT NULL CHECK (revision > 0),
            PRIMARY KEY (record_type, record_id));
        """;

    public const string All = Core + Notes + Documents + RecoveryKit + Sync;
}
