// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using PocketVault.Web.Application.Auth.Onboarding;
using PocketVault.Web.Infrastructure.SqlServer;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Application.Email;

namespace PocketVault.Web.Infrastructure.Auth.Onboarding;

/// <summary>Snapshot durável do onboarding. Não cria schema nem ativa contas; a revisão protege atualizações concorrentes.</summary>
public sealed class SqlServerAcademicOnboardingStore : IAcademicOnboardingStore
{
    private readonly PooledDbContextFactory<AuthDbContext> _contexts;

    private readonly SqlServerEmailOutbox? _outbox;

    public SqlServerAcademicOnboardingStore(string connectionString, SqlServerEmailOutbox? outbox = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _outbox = outbox;
        _contexts = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options);
    }

    public async Task<StoredAcademicOnboarding?> ReadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty) return null;
        await using var db = await _contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var row = await db.AcademicOnboardings.SingleOrDefaultAsync(x => x.AccountId == accountId, cancellationToken).ConfigureAwait(false);
        if (row is null) return null;
        var state = AcademicOnboarding.Restore(new(row.AccountId, row.MfaConfirmed, row.EmailConfirmed, row.ActivatedUtc));
        if (row.Revision < 0) throw new InvalidOperationException("A revisão do onboarding é inválida.");
        return new(state, row.Revision);
    }

    public async Task<bool> CreateAsync(AcademicOnboarding state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        var s = state.Snapshot();
        if (s.MfaConfirmed || s.EmailConfirmed || s.ActivatedUtc.HasValue)
            throw new ArgumentException("O onboarding inicial não pode conter provas.", nameof(state));
        await using var db = await _contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.AcademicOnboardings.Add(new AcademicOnboardingRow { AccountId = s.AccountId });
        try { return await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false) == 1; }
        catch (DbUpdateException error) when (error.InnerException is SqlException sql && sql.Number is 2601 or 2627) { return false; }
    }

    public async Task<bool> TryUpdateAsync(AcademicOnboarding state, long expectedRevision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (expectedRevision < 0 || expectedRevision == long.MaxValue) return false;
        var s = state.Snapshot();
        await using var db = await _contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var activation = s.ActivatedUtc.HasValue && await db.AcademicOnboardings.AnyAsync(x => x.AccountId == s.AccountId
            && x.Revision == expectedRevision && x.ActivatedUtc == null, cancellationToken).ConfigureAwait(false);
        var updated = await db.AcademicOnboardings.Where(x => x.AccountId == s.AccountId && x.Revision == expectedRevision
                && (!x.MfaConfirmed || s.MfaConfirmed) && (!x.EmailConfirmed || s.EmailConfirmed)
                && (x.ActivatedUtc == null || x.ActivatedUtc == s.ActivatedUtc))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.MfaConfirmed, s.MfaConfirmed)
                .SetProperty(x => x.EmailConfirmed, s.EmailConfirmed)


                .SetProperty(x => x.ActivatedUtc, s.ActivatedUtc)
                .SetProperty(x => x.Revision, expectedRevision + 1), cancellationToken).ConfigureAwait(false) == 1;
        if (updated && activation && _outbox is not null)
        {
            var email = await db.Accounts.Where(x => x.AccountId == s.AccountId).Select(x => x.EmailNormalized)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
            if (email is null) return false;
            var template = PocketVaultEmailCopy.Render(AccountEmailKind.Activated, EmailLanguages.Fallback);
            await _outbox.InsertAsync(db, s.AccountId, new TransactionalEmail(email, template.Subject, template.TextBody,
                template.HtmlBody, template.IncludeBrandLogo), s.ActivatedUtc!.Value, s.ActivatedUtc.Value.AddHours(24), cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return updated;
    }
}

internal sealed class AcademicOnboardingDbContext(DbContextOptions<AcademicOnboardingDbContext> options) : DbContext(options)
{
    internal DbSet<AcademicOnboardingRow> Onboardings => Set<AcademicOnboardingRow>();
    protected override void OnModelCreating(ModelBuilder model) => Configure(model);
    internal static void Configure(ModelBuilder model)
    {
        var row = model.Entity<AcademicOnboardingRow>();
        row.ToTable("academic_account_onboarding", "dbo");
        row.HasKey(x => x.AccountId);
        row.Property(x => x.AccountId).HasColumnName("account_id").ValueGeneratedNever();
        row.Property(x => x.Plan).HasColumnName("plan").HasConversion<int>();
        row.Property(x => x.MfaConfirmed).HasColumnName("mfa_confirmed");
        row.Property(x => x.EmailConfirmed).HasColumnName("email_confirmed");
        row.Property(x => x.CheckoutAttemptId).HasColumnName("checkout_attempt_id");
        row.Property(x => x.ProviderSessionId).HasColumnName("provider_session_id").HasMaxLength(255);
        row.Property(x => x.PaymentConfirmed).HasColumnName("payment_confirmed");
        row.Property(x => x.ActivatedUtc).HasColumnName("activated_utc");
        row.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        row.Property(x => x.CheckoutGeneration).HasColumnName("checkout_generation");
    }
}

internal sealed class AcademicOnboardingRow
{
    public Guid AccountId { get; set; }
    /// <summary>Coluna histórica mantida por migração aditiva; o plano deixou de existir (2026-12-02) e escreve-se sempre 0.</summary>
    public int Plan { get; set; }
    public bool MfaConfirmed { get; set; }
    public bool EmailConfirmed { get; set; }
    public Guid? CheckoutAttemptId { get; set; }
    public string? ProviderSessionId { get; set; }
    public bool PaymentConfirmed { get; set; }
    public DateTimeOffset? ActivatedUtc { get; set; }
    public long Revision { get; set; }
    public long CheckoutGeneration { get; set; }
}
