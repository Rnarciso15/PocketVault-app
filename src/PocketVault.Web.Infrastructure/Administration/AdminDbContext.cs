// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;

namespace PocketVault.Web.Infrastructure.Administration;

// Identidade administrativa: apenas hashes, segredo TOTP já protegido e metadados. Nunca contém password em claro nem token.
internal sealed class AdminDbContext(DbContextOptions<AdminDbContext> options) : DbContext(options)
{
    internal DbSet<AdminPrincipalRow> Principals => Set<AdminPrincipalRow>();
    internal DbSet<AdminSessionRow> Sessions => Set<AdminSessionRow>();
    internal DbSet<AdminAuditRow> Audit => Set<AdminAuditRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var principal = model.Entity<AdminPrincipalRow>();
        principal.ToTable("admin_principals");
        principal.HasKey(x => x.AdministratorId);
        principal.Property(x => x.AdministratorId).HasColumnName("administrator_id").ValueGeneratedNever();
        principal.Property(x => x.LoginNormalized).HasColumnName("login_normalized").HasMaxLength(128);
        principal.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(2048);
        principal.Property(x => x.TotpSecretProtected).HasColumnName("totp_secret_protected");
        principal.Property(x => x.Permissions).HasColumnName("permissions");
        principal.Property(x => x.LastTotpStep).HasColumnName("last_totp_step");
        principal.Property(x => x.FailedAttempts).HasColumnName("failed_attempts");
        principal.Property(x => x.LockedUntilUtc).HasColumnName("locked_until_utc");
        principal.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        principal.Property(x => x.UpdatedUtc).HasColumnName("updated_utc");

        var session = model.Entity<AdminSessionRow>();
        session.ToTable("admin_sessions");
        session.HasKey(x => x.TokenHash);
        session.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(32).ValueGeneratedNever();
        session.Property(x => x.AdministratorId).HasColumnName("administrator_id");
        session.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        session.Property(x => x.LastSeenUtc).HasColumnName("last_seen_utc");
        session.Property(x => x.ExpiresUtc).HasColumnName("expires_utc");
        session.Property(x => x.MfaUtc).HasColumnName("mfa_utc");
        session.Property(x => x.RevokedUtc).HasColumnName("revoked_utc");
        session.HasOne<AdminPrincipalRow>().WithMany().HasForeignKey(x => x.AdministratorId).OnDelete(DeleteBehavior.Restrict);

        // Tabela append-only protegida por trigger: o EF não pode usar OUTPUT nos INSERT.
        var audit = model.Entity<AdminAuditRow>();
        audit.ToTable("admin_auth_audit", table => table.HasTrigger("trg_admin_auth_audit_immutable"));
        audit.HasKey(x => x.AuditId);
        audit.Property(x => x.AuditId).HasColumnName("audit_id").ValueGeneratedNever();
        audit.Property(x => x.AdministratorId).HasColumnName("administrator_id");
        audit.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(200);
        audit.Property(x => x.AtUtc).HasColumnName("at_utc");
        audit.Property(x => x.CorrelationId).HasColumnName("correlation_id");
        audit.Property(x => x.OperatorHash).HasColumnName("operator_hash").HasMaxLength(32);
        audit.Property(x => x.ReasonHash).HasColumnName("reason_hash").HasMaxLength(32);
        audit.HasOne<AdminPrincipalRow>().WithMany().HasForeignKey(x => x.AdministratorId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdminPrincipalRow
{
    public Guid AdministratorId { get; set; }
    public string LoginNormalized { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public byte[]? TotpSecretProtected { get; set; }
    public int Permissions { get; set; }
    public long LastTotpStep { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntilUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
}

internal sealed class AdminSessionRow
{
    public byte[] TokenHash { get; set; } = [];
    public Guid AdministratorId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public DateTimeOffset MfaUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
}

internal sealed class AdminAuditRow
{
    public Guid AuditId { get; set; }
    public Guid? AdministratorId { get; set; }
    public string EventType { get; set; } = "";
    public DateTimeOffset AtUtc { get; set; }
    public Guid CorrelationId { get; set; }
    public byte[]? OperatorHash { get; set; }
    public byte[]? ReasonHash { get; set; }
}
