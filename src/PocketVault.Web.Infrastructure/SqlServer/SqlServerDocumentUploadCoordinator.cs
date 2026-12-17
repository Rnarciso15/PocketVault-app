// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using PocketVault.Web.Application.Vault;

namespace PocketVault.Web.Infrastructure.SqlServer;

/// <summary>
/// Lease distribuída por upload numa tabela própria (<c>document_upload_leases</c>, ADR-0068 #6 / ADR-0076), em
/// substituição do application lock de sessão. Aquisição, renovação e libertação são comandos LINQ com CAS sobre
/// <c>lease_id</c>, e a janela temporal usa sempre o relógio do servidor SQL (<c>DateTimeOffset.UtcNow</c> traduzido
/// pelo provider), pelo que instâncias com relógios diferentes não discordam sobre a expiração.
/// <para>
/// A garantia é limitada no tempo: a lease renova-se em segundo plano e, se uma renovação falhar ou não for confirmada
/// dentro da janela local, <see cref="IDocumentUploadLease.LeaseLost"/> é cancelado e
/// <see cref="IDocumentUploadLease.EnsureHeldAsync"/> recusa os passos irreversíveis seguintes. Uma lease expirada pode
/// ser tomada por outra instância; a anterior nunca apaga nem renova a lease nova (o CAS exige o seu <c>lease_id</c>).
/// </para>
/// </summary>
public sealed class SqlServerDocumentUploadCoordinator : IDocumentUploadCoordinator
{
    public static readonly TimeSpan DefaultLeaseDuration = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultAcquireTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StaleRowRetention = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromMinutes(1);

    // Linha «livre» criada antes da primeira reclamação: já expirada, para que reclamar seja sempre o mesmo UPDATE CAS.
    private static readonly DateTimeOffset PlaceholderTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly DbContextOptions<DocumentUploadLeaseDbContext> _options;
    private readonly TimeSpan _leaseDuration;
    private readonly TimeSpan _acquireTimeout;
    private readonly TimeSpan _renewInterval;
    // Identificador aleatório desta instância (diagnóstico); não expõe nome de máquina nem processo.
    private readonly Guid _ownerId = Guid.NewGuid();
    private long _nextPurgeTicks;

    public SqlServerDocumentUploadCoordinator(SqlServerConnectionProvider provider)
        : this(provider, DefaultLeaseDuration, DefaultAcquireTimeout)
    {
    }

    /// <param name="renewInterval">Intervalo da renovação automática; por omissão um terço da duração.
    /// <see cref="Timeout.InfiniteTimeSpan"/> desativa-a (só testes).</param>
    public SqlServerDocumentUploadCoordinator(SqlServerConnectionProvider provider, TimeSpan leaseDuration, TimeSpan acquireTimeout,
        TimeSpan? renewInterval = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (leaseDuration < TimeSpan.FromSeconds(1) || leaseDuration > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        if (acquireTimeout < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(acquireTimeout));
        _options = new DbContextOptionsBuilder<DocumentUploadLeaseDbContext>().UseSqlServer(provider.ConnectionString).Options;
        _leaseDuration = leaseDuration;
        _acquireTimeout = acquireTimeout;
        _renewInterval = renewInterval ?? TimeSpan.FromTicks(leaseDuration.Ticks / 3);
    }

    public async Task<IDocumentUploadLease> AcquireAsync(Guid vaultId, Guid contentId, CancellationToken cancellationToken)
    {
        if (vaultId == Guid.Empty || contentId == Guid.Empty) throw new ArgumentException("Upload identifiers are required.");

        var started = Stopwatch.StartNew();
        var delay = TimeSpan.FromMilliseconds(25);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var leaseId = Guid.NewGuid();
            if (await TryClaimAsync(vaultId, contentId, leaseId, cancellationToken).ConfigureAwait(false))
            {
                await PurgeStaleRowsAsync().ConfigureAwait(false);
                return new Lease(this, vaultId, contentId, leaseId);
            }

            if (started.Elapsed >= _acquireTimeout)
                throw new InvalidOperationException("The document upload is busy; retry the operation.");
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 250));
        }
    }

    private DocumentUploadLeaseDbContext CreateContext() => new(_options);

    private async Task<bool> TryClaimAsync(Guid vaultId, Guid contentId, Guid leaseId, CancellationToken cancellationToken)
    {
        if (await TryClaimExpiredAsync(vaultId, contentId, leaseId, cancellationToken).ConfigureAwait(false)) return true;

        await using (var db = CreateContext())
        {
            if (await db.Leases.AsNoTracking().AnyAsync(lease => lease.VaultId == vaultId && lease.ContentId == contentId, cancellationToken).ConfigureAwait(false))
                return false;

            db.Leases.Add(new DocumentUploadLeaseRow
            {
                VaultId = vaultId,
                ContentId = contentId,
                LeaseId = Guid.Empty,
                OwnerId = Guid.Empty,
                AcquiredUtc = PlaceholderTime,
                RenewedUtc = PlaceholderTime,
                ExpiresUtc = PlaceholderTime.AddSeconds(1),
                Version = 0
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException error) when (IsDuplicateKey(error))
            {
                // Outra instância criou a linha entretanto; a reclamação abaixo decide.
            }
        }
        return await TryClaimExpiredAsync(vaultId, contentId, leaseId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> TryClaimExpiredAsync(Guid vaultId, Guid contentId, Guid leaseId, CancellationToken cancellationToken)
    {
        await using var db = CreateContext();
        var durationMs = _leaseDuration.TotalMilliseconds;
        var owner = _ownerId;
        return await db.Leases
            .Where(lease => lease.VaultId == vaultId && lease.ContentId == contentId && lease.ExpiresUtc <= DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set
                .SetProperty(lease => lease.LeaseId, leaseId)
                .SetProperty(lease => lease.OwnerId, owner)
                .SetProperty(lease => lease.AcquiredUtc, lease => DateTimeOffset.UtcNow)
                .SetProperty(lease => lease.RenewedUtc, lease => DateTimeOffset.UtcNow)
                .SetProperty(lease => lease.ExpiresUtc, lease => DateTimeOffset.UtcNow.AddMilliseconds(durationMs))
                .SetProperty(lease => lease.Version, lease => lease.Version + 1), cancellationToken).ConfigureAwait(false) == 1;
    }

    private async Task<bool> TryRenewAsync(Guid vaultId, Guid contentId, Guid leaseId, CancellationToken cancellationToken)
    {
        await using var db = CreateContext();
        var durationMs = _leaseDuration.TotalMilliseconds;
        return await db.Leases
            .Where(lease => lease.VaultId == vaultId && lease.ContentId == contentId && lease.LeaseId == leaseId
                && lease.ExpiresUtc > DateTimeOffset.UtcNow)
            .ExecuteUpdateAsync(set => set
                .SetProperty(lease => lease.RenewedUtc, lease => DateTimeOffset.UtcNow)
                .SetProperty(lease => lease.ExpiresUtc, lease => DateTimeOffset.UtcNow.AddMilliseconds(durationMs))
                .SetProperty(lease => lease.Version, lease => lease.Version + 1), cancellationToken).ConfigureAwait(false) == 1;
    }

    private async Task ReleaseAsync(Guid vaultId, Guid contentId, Guid leaseId)
    {
        await using var db = CreateContext();
        await db.Leases
            .Where(lease => lease.VaultId == vaultId && lease.ContentId == contentId && lease.LeaseId == leaseId)
            .ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Limpeza best-effort, no máximo uma vez por minuto por instância.</summary>
    private async Task PurgeStaleRowsAsync()
    {
        var now = Environment.TickCount64;
        var due = Interlocked.Read(ref _nextPurgeTicks);
        if (now < due || Interlocked.CompareExchange(ref _nextPurgeTicks, now + (long)PurgeInterval.TotalMilliseconds, due) != due) return;
        try
        {
            await PurgeExpiredAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A limpeza nunca falha a aquisição; repete-se no intervalo seguinte.
        }
    }

    /// <summary>Apaga leases expiradas há mais de 5 min (instâncias que terminaram sem libertar); devolve as linhas removidas.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken)
    {
        await using var db = CreateContext();
        var retentionMs = StaleRowRetention.TotalMilliseconds;
        return await db.Leases
            .Where(lease => lease.ExpiresUtc < DateTimeOffset.UtcNow.AddMilliseconds(-retentionMs))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsDuplicateKey(DbUpdateException error) =>
        error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };

    private sealed class Lease : IDocumentUploadLease
    {
        private readonly SqlServerDocumentUploadCoordinator _owner;
        private readonly Guid _vaultId;
        private readonly Guid _contentId;
        private readonly Guid _leaseId;
        private readonly CancellationTokenSource _lost = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly TimeSpan _localValidity;
        private readonly Task _renewal;
        private int _disposed;

        public Lease(SqlServerDocumentUploadCoordinator owner, Guid vaultId, Guid contentId, Guid leaseId)
        {
            _owner = owner;
            _vaultId = vaultId;
            _contentId = contentId;
            _leaseId = leaseId;
            // Margem local de um sexto da duração para latência; o servidor continua a ser a autoridade da expiração.
            _localValidity = owner._leaseDuration - TimeSpan.FromTicks(owner._leaseDuration.Ticks / 6);
            _lost.CancelAfter(_localValidity);
            _renewal = owner._renewInterval == Timeout.InfiniteTimeSpan ? Task.CompletedTask : RenewLoopAsync();
        }

        public CancellationToken LeaseLost => _lost.Token;

        public async Task EnsureHeldAsync(CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref _disposed) != 0 || _lost.IsCancellationRequested) throw new DocumentUploadLeaseLostException();
            if (!await _owner.TryRenewAsync(_vaultId, _contentId, _leaseId, cancellationToken).ConfigureAwait(false))
            {
                MarkLost();
                throw new DocumentUploadLeaseLostException();
            }
            ExtendLocalValidity();
        }

        private async Task RenewLoopAsync()
        {
            try
            {
                using var timer = new PeriodicTimer(_owner._renewInterval);
                while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
                {
                    if (_lost.IsCancellationRequested) return;
                    try
                    {
                        if (!await _owner.TryRenewAsync(_vaultId, _contentId, _leaseId, _stop.Token).ConfigureAwait(false))
                        {
                            MarkLost();
                            return;
                        }
                        ExtendLocalValidity();
                    }
                    catch (OperationCanceledException) when (_stop.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception)
                    {
                        // Falha transitória: a validade local continua a contar; se terminar, LeaseLost é cancelado.
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void ExtendLocalValidity()
        {
            try { if (!_lost.IsCancellationRequested) _lost.CancelAfter(_localValidity); } catch (ObjectDisposedException) { }
        }

        private void MarkLost()
        {
            try { _lost.Cancel(); } catch (ObjectDisposedException) { }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _stop.Cancel();
            try { await _renewal.ConfigureAwait(false); } catch (Exception) { }
            try
            {
                // CAS por lease_id: uma lease já tomada por outra instância não é tocada.
                await _owner.ReleaseAsync(_vaultId, _contentId, _leaseId).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Sem libertação a linha expira sozinha e é reclamada ou limpa mais tarde.
            }
            finally
            {
                _stop.Dispose();
                _lost.Dispose();
            }
        }
    }
}

internal sealed class DocumentUploadLeaseRow
{
    public Guid VaultId { get; set; }
    public Guid ContentId { get; set; }
    public Guid LeaseId { get; set; }
    public Guid OwnerId { get; set; }
    public DateTimeOffset AcquiredUtc { get; set; }
    public DateTimeOffset RenewedUtc { get; set; }
    public DateTimeOffset ExpiresUtc { get; set; }
    public long Version { get; set; }
}

/// <summary>Contexto de dados da tabela de leases (schema criado pela migration EF <c>DocumentUploadLeases</c>).</summary>
internal sealed class DocumentUploadLeaseDbContext(DbContextOptions<DocumentUploadLeaseDbContext> options) : DbContext(options)
{
    public DbSet<DocumentUploadLeaseRow> Leases => Set<DocumentUploadLeaseRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DocumentUploadLeaseRow>(entity =>
        {
            entity.ToTable("document_upload_leases", "dbo");
            entity.HasKey(lease => new { lease.VaultId, lease.ContentId });
            entity.Property(lease => lease.VaultId).HasColumnName("vault_id");
            entity.Property(lease => lease.ContentId).HasColumnName("content_id");
            entity.Property(lease => lease.LeaseId).HasColumnName("lease_id");
            entity.Property(lease => lease.OwnerId).HasColumnName("owner_id");
            entity.Property(lease => lease.AcquiredUtc).HasColumnName("acquired_utc");
            entity.Property(lease => lease.RenewedUtc).HasColumnName("renewed_utc");
            entity.Property(lease => lease.ExpiresUtc).HasColumnName("expires_utc");
            entity.Property(lease => lease.Version).HasColumnName("version");
        });
    }
}
