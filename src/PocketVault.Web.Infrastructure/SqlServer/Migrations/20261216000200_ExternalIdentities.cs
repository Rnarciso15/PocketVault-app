using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace PocketVault.Web.Infrastructure.SqlServer.Migrations;

/// <summary>
/// ADR-0111: identidades externas (Google) ligadas a uma conta. Só fornecedor + <c>sub</c>; sem email, nome nem tokens.
/// Aditiva (tabela nova); <c>Down</c> apenas remove essa tabela.
/// </summary>
[DbContext(typeof(WebSchemaMigrationsDbContext))]
[Migration("20261216000200_ExternalIdentities")]
public sealed class ExternalIdentities : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_external_identities",
            schema: "dbo",
            columns: table => new
            {
                provider = table.Column<short>(type: "smallint", nullable: false),
                subject = table.Column<string>(type: "varchar(255)", unicode: false, maxLength: 255, nullable: false, collation: "Latin1_General_100_BIN2"),
                account_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                created_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_external_identities", x => new { x.provider, x.subject });
                table.CheckConstraint("CK_account_external_identities_provider", "provider = 1");
                table.ForeignKey("FK_account_external_identities_accounts", x => x.account_id, "accounts", "account_id", principalSchema: "dbo", onDelete: ReferentialAction.Restrict);
            });
        migrationBuilder.CreateIndex("UX_account_external_identities_account_provider", "account_external_identities", ["account_id", "provider"], schema: "dbo", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "account_external_identities", schema: "dbo");
}
