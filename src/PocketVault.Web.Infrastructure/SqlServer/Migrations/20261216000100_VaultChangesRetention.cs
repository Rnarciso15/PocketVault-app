using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// Retenção do feed de alterações (R4-A1, aprovada em 2026-12-16): índice por registo para a compactação em linha e
/// <c>vault_state.min_cursor</c>, o horizonte abaixo do qual o histórico já não existe (clientes com cursor mais antigo
/// ressincronizam). Aditiva: não apaga nem altera dados; as linhas antigas só desaparecem pelo backfill explícito.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration("20261216000100_VaultChangesRetention")]
public sealed class VaultChangesRetention : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex("ix_vault_changes_record", "vault_changes", ["vault_id", "record_type", "record_id", "store_version"], schema: "dbo");
        migrationBuilder.AddColumn<long>("min_cursor", "vault_state", "bigint", schema: "dbo", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("min_cursor", "vault_state", "dbo");
        migrationBuilder.DropIndex("ix_vault_changes_record", "vault_changes", "dbo");
    }
}
