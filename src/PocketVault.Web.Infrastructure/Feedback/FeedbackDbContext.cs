// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.EntityFrameworkCore;

namespace PocketVault.Web.Infrastructure.Feedback;

internal sealed class FeedbackDbContext(DbContextOptions<FeedbackDbContext> options) : DbContext(options)
{
    internal DbSet<FeedbackSubmissionRow> Submissions => Set<FeedbackSubmissionRow>();
    internal DbSet<FeedbackAuditRow> Audit => Set<FeedbackAuditRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var submission = model.Entity<FeedbackSubmissionRow>();
        submission.ToTable("feedback_submissions");
        submission.HasKey(x => x.Id);
        submission.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        submission.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(16);
        submission.Property(x => x.Category).HasColumnName("category").HasMaxLength(16);
        submission.Property(x => x.Status).HasColumnName("status").HasMaxLength(16);
        submission.Property(x => x.CreatedUtc).HasColumnName("created_utc");
        submission.Property(x => x.Comment).HasColumnName("comment").HasMaxLength(4000);
        submission.Property(x => x.Rating).HasColumnName("rating");
        submission.Property(x => x.Name).HasColumnName("display_name").HasMaxLength(80);
        submission.Property(x => x.Email).HasColumnName("email").HasMaxLength(254);
        submission.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(160);
        submission.Property(x => x.ConsentToPublish).HasColumnName("consent_publish");
        submission.Property(x => x.ConsentToPublishName).HasColumnName("consent_name");
        submission.Property(x => x.Published).HasColumnName("published");
        submission.Property(x => x.Usability).HasColumnName("usability");
        submission.Property(x => x.Performance).HasColumnName("performance");
        submission.Property(x => x.Design).HasColumnName("design");
        submission.Property(x => x.Features).HasColumnName("features");
        submission.Property(x => x.Value).HasColumnName("value_rating");
        submission.Property(x => x.Support).HasColumnName("support_rating");
        submission.Property(x => x.Recommendation).HasColumnName("recommendation");
        submission.Property(x => x.UsedSupport).HasColumnName("used_support");
        submission.Property(x => x.ValueContext).HasColumnName("value_context").HasMaxLength(16);
        submission.Property(x => x.Plan).HasColumnName("plan_name").HasMaxLength(20);
        submission.Property(x => x.Version).HasColumnName("app_version").HasMaxLength(40);
        submission.Property(x => x.Platform).HasColumnName("platform").HasMaxLength(16);
        submission.Property(x => x.WithdrawalHash).HasColumnName("withdrawal_hash").HasMaxLength(32);
        submission.Property(x => x.WithdrawnUtc).HasColumnName("withdrawn_utc");
        submission.Property(x => x.PrivacyNoticeVersion).HasColumnName("privacy_notice_version").HasMaxLength(40);
        // ADR-0098: respostas curtas, idempotência pelo hash do token de envio e estado do encaminhamento.
        submission.Property(x => x.UsageContext).HasColumnName("usage_context").HasMaxLength(24).IsUnicode(false);
        submission.Property(x => x.GuidanceNeeded).HasColumnName("guidance_needed").HasMaxLength(24).IsUnicode(false);
        submission.Property(x => x.ImprovementPriority).HasColumnName("improvement_priority").HasMaxLength(24).IsUnicode(false);
        submission.Property(x => x.AreaEase).HasColumnName("area_ease").HasMaxLength(64).IsUnicode(false);
        submission.Property(x => x.PainPoints).HasColumnName("pain_points").HasMaxLength(64).IsUnicode(false);
        submission.Property(x => x.UsageDuration).HasColumnName("usage_duration").HasMaxLength(16).IsUnicode(false);
        submission.Property(x => x.Insecure).HasColumnName("answer_insecure").HasMaxLength(500);
        submission.Property(x => x.TwoFactor).HasColumnName("answer_twofactor").HasMaxLength(8).IsUnicode(false);
        submission.Property(x => x.TwoFactorWhy).HasColumnName("answer_twofactor_why").HasMaxLength(500);
        submission.Property(x => x.Language).HasColumnName("answer_language").HasMaxLength(8).IsUnicode(false);
        submission.Property(x => x.LanguageWhy).HasColumnName("answer_language_why").HasMaxLength(500);
        submission.Property(x => x.SubmissionKeyHash).HasColumnName("submission_key_hash").HasMaxLength(32).IsFixedLength();
        submission.Property(x => x.ForwardState).HasColumnName("forward_state").HasMaxLength(8).IsUnicode(false);

        var audit = model.Entity<FeedbackAuditRow>();
        audit.ToTable("feedback_admin_audit");
        audit.HasKey(x => x.Id);
        audit.Property(x => x.Id).HasColumnName("audit_id").ValueGeneratedNever();
        audit.Property(x => x.SubmissionId).HasColumnName("submission_id");
        audit.Property(x => x.AdministratorId).HasColumnName("administrator_id");
        audit.Property(x => x.Action).HasColumnName("action").HasMaxLength(32);
        audit.Property(x => x.AtUtc).HasColumnName("at_utc");
    }
}

internal sealed class FeedbackSubmissionRow
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = "";
    public string Category { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTimeOffset CreatedUtc { get; set; }
    public string Comment { get; set; } = "";
    public int? Rating { get; set; }
    public string? Name { get; set; }
    public string? Email { get; set; }
    public string? Subject { get; set; }
    public bool ConsentToPublish { get; set; }
    public bool ConsentToPublishName { get; set; }
    public bool Published { get; set; }
    public int? Usability { get; set; }
    public int? Performance { get; set; }
    public int? Design { get; set; }
    public int? Features { get; set; }
    public int? Value { get; set; }
    public int? Support { get; set; }
    public int? Recommendation { get; set; }
    public bool UsedSupport { get; set; }
    public string ValueContext { get; set; } = "";
    public string? Plan { get; set; }
    public string? Version { get; set; }
    public string? Platform { get; set; }
    public byte[]? WithdrawalHash { get; set; }
    public DateTimeOffset? WithdrawnUtc { get; set; }
    public string PrivacyNoticeVersion { get; set; } = "";
    public string? UsageContext { get; set; }
    public string? GuidanceNeeded { get; set; }
    public string? ImprovementPriority { get; set; }
    public string? AreaEase { get; set; }
    public string? PainPoints { get; set; }
    public string? UsageDuration { get; set; }
    public string? Insecure { get; set; }
    public string? TwoFactor { get; set; }
    public string? TwoFactorWhy { get; set; }
    public string? Language { get; set; }
    public string? LanguageWhy { get; set; }
    public byte[]? SubmissionKeyHash { get; set; }
    public string ForwardState { get; set; } = "none";
}

internal sealed class FeedbackAuditRow
{
    public Guid Id { get; set; }
    public Guid SubmissionId { get; set; }
    public Guid AdministratorId { get; set; }
    public string Action { get; set; } = "";
    public DateTimeOffset AtUtc { get; set; }
}
