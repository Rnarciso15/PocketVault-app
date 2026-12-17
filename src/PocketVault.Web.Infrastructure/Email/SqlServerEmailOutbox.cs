// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Data;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Email;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.Infrastructure.Email;

public sealed record OutboxDelivery(Guid MessageId, Guid LeaseId, byte[] Payload, int Attempts, DateTimeOffset CreatedUtc,
    bool IsPasswordResetRequest = false);

/// <summary>
/// Payload protegido fora do SQL; leases abandonadas são ambíguas, nunca reenviadas automaticamente. Dados em EF/LINQ.
/// Exceção documentada (ADR-0066, adenda e): a capacidade global e a exclusão do despacho usam <c>sp_getapplock</c>
/// transacional (único comando SQL deste ficheiro), sem equivalente em LINQ sobre uma linha existente que não acople o
/// email a outro fluxo (a única linha singleton, <c>bootstrap_state</c>, serializaria o registo de contas).
/// </summary>
public sealed class SqlServerEmailOutbox(string connectionString, IDataProtectionProvider protection, bool deliveryEnabled = true) : IAccountPasswordResetRequestQueue
{
    private const string PasswordResetRequestWorkType = "account-password-reset-request";
    private const int PendingCapacity = 1000;
    // Quotas lógicas sobre a mesma tabela (sem coluna nova): o pedido anónimo de reposição (failure_code = tipo de trabalho)
    // nunca ocupa mais de metade; as outras 500 posições são reserva dos emails de segurança autenticada.
    private const int AnonymousResetCapacity = 500;

    private readonly DbContextOptions<AuthDbContext> _options = new DbContextOptionsBuilder<AuthDbContext>()
        .UseSqlServer(connectionString ?? throw new ArgumentNullException(nameof(connectionString)))
        .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options;
    private readonly IDataProtector _protector = protection.CreateProtector("PocketVault.Web/TransactionalEmail/v1");
    private static readonly Meter Meter = new("PocketVault.Email.Outbox", "1.0");
    private static readonly Counter<long> Transitions = Meter.CreateCounter<long>("email.outbox.transitions");
    private static readonly Histogram<double> QueueAge = Meter.CreateHistogram<double>("email.outbox.age", "s");
    private static readonly Counter<long> Dropped = Meter.CreateCounter<long>("email.outbox.dropped");

    private AuthDbContext Context() => new(_options);

    /// <summary>
    /// Insere na transação do chamador (a mesma que altera a conta), com a capacidade verificada sob lock. Email principal da
    /// operação (ligação de verificação/reposição/alteração): sem capacidade lança e a operação inteira é revertida, porque
    /// um token sem email entregável não serve.
    /// </summary>
    internal async Task InsertAsync(AuthDbContext db, Guid? accountId, TransactionalEmail message, DateTimeOffset now,
        DateTimeOffset expires, CancellationToken ct, Guid? messageId = null)
    {
        if (!await InsertPayloadAsync(db, accountId, JsonSerializer.SerializeToUtf8Bytes(message), now, expires, null,
                anonymous: false, bestEffort: false, ct, messageId).ConfigureAwait(false))
            throw new InvalidOperationException("Email outbox capacity exceeded.");
    }

    /// <summary>
    /// Aviso de segurança best-effort na transação que revoga o acesso: sem capacidade (ou sem lock a tempo) devolve
    /// <c>false</c> e a revogação segue; nunca lança por causa da fila. Cheia a fila, o utilizador perde apenas o aviso.
    /// </summary>
    internal Task<bool> TryInsertNoticeAsync(AuthDbContext db, Guid? accountId, TransactionalEmail message, DateTimeOffset now,
        DateTimeOffset expires, CancellationToken ct) =>
        InsertPayloadAsync(db, accountId, JsonSerializer.SerializeToUtf8Bytes(message), now, expires, null,
            anonymous: false, bestEffort: true, ct);

    private async Task<bool> InsertPayloadAsync(AuthDbContext db, Guid? accountId, byte[] clear, DateTimeOffset now,
        DateTimeOffset expires, string? failureCode, bool anonymous, bool bestEffort, CancellationToken ct, Guid? messageId = null)
    {
        byte[]? payload = null;
        try
        {
            if (clear.Length > 48_000) throw new InvalidOperationException("Email payload exceeds the bounded size.");
            payload = _protector.Protect(clear);
            var locked = await TryAcquireApplicationLockAsync(db, "PocketVault.Email.Outbox.Capacity", ct).ConfigureAwait(false);
            if (!locked)
            {
                if (anonymous || bestEffort) { RecordDrop(anonymous, "lock"); return false; }
                throw new InvalidOperationException("Email outbox unavailable.");
            }
            // Idempotência (ADR-0098): com chave explícita, a mesma chave nunca cria uma segunda linha. A verificação corre sob o
            // lock de capacidade, pelo que dois pedidos iguais em simultâneo não a ultrapassam; a chave primária é a última barreira.
            if (messageId is { } key && await db.EmailOutbox.AnyAsync(x => x.MessageId == key, ct).ConfigureAwait(false)) return true;
            var pending = db.EmailOutbox.Where(x => x.State == "pending" || x.State == "processing");
            var full = await pending.CountAsync(ct).ConfigureAwait(false) >= PendingCapacity
                || anonymous && await pending.CountAsync(x => x.FailureCode == PasswordResetRequestWorkType, ct).ConfigureAwait(false) >= AnonymousResetCapacity;
            if (full)
            {
                // Pedidos anónimos e avisos são descartados em silêncio (o HTTP responde 202 igual); só o principal falha.
                if (anonymous || bestEffort) RecordDrop(anonymous, "capacity");
                return false;
            }
            db.EmailOutbox.Add(new EmailOutboxRow
            {
                MessageId = messageId ?? Guid.NewGuid(), AccountId = accountId, Payload = payload, State = "pending", Attempts = 0,
                CreatedUtc = now, ExpiresUtc = expires, NextAttemptUtc = now, FailureCode = failureCode
            });
            // Falha do servidor chega como SqlException (contrato dos stores), não embrulhada em DbUpdateException.
            await SqlServerStoreFailures.SaveChangesAsync(db, ct).ConfigureAwait(false);
            db.ChangeTracker.Clear();
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            if (payload is not null) CryptographicOperations.ZeroMemory(payload);
        }
    }

    private static void RecordDrop(bool anonymous, string reason) =>
        Dropped.Add(1, new KeyValuePair<string, object?>("lane", anonymous ? "anonymous-reset" : "security-notice"), new("reason", reason));

    /// <summary>Lock de aplicação exclusivo até ao fim da transação corrente do contexto (5 s de espera); <c>false</c> se não obtido.</summary>
    private static async Task<bool> TryAcquireApplicationLockAsync(AuthDbContext db, string resource, CancellationToken ct)
    {
        var connection = (SqlConnection)db.Database.GetDbConnection();
        var transaction = (SqlTransaction)(db.Database.CurrentTransaction ?? throw new InvalidOperationException("A transaction is required.")).GetDbTransaction();
        await using var command = new SqlCommand("DECLARE @lock int; EXEC @lock=sys.sp_getapplock @Resource=@resource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000; SELECT @lock;", connection, transaction);
        command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = resource;
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) >= 0;
    }

    private static async Task AcquireApplicationLockAsync(AuthDbContext db, string resource, string failure, CancellationToken ct)
    {
        if (!await TryAcquireApplicationLockAsync(db, resource, ct).ConfigureAwait(false))
            throw new InvalidOperationException(failure);
    }

    public Task EnqueueAsync(TransactionalEmail message, CancellationToken ct) => EnqueueAsync(message, null, ct);

    /// <summary>Com <paramref name="messageId"/>, repetir o mesmo identificador é um no-op bem-sucedido (a mensagem já está na fila ou foi tratada).</summary>
    public async Task EnqueueAsync(TransactionalEmail message, Guid? messageId, CancellationToken ct)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        await InsertAsync(db, null, message, now, now.AddHours(24), ct, messageId).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task EnqueueAsync(AccountPasswordResetWorkItem request, DateTimeOffset now, CancellationToken ct)
    {
        if (request is null || AccountEmail.Normalize(request.EmailNormalized) != request.EmailNormalized
            || request.Language is not (EmailLanguage.PortuguesePortugal or EmailLanguage.English))
            throw new ArgumentException("The password reset request is invalid.", nameof(request));
        if (!deliveryEnabled) return;
        var clear = JsonSerializer.SerializeToUtf8Bytes(new PasswordResetRequestPayload(
            PasswordResetRequestWorkType, request.EmailNormalized, request.Language));
        try
        {
            await using var db = Context();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
            // Pedido anónimo: quota própria (teto de 500) e descarte silencioso quando cheia; nunca consome a reserva de segurança.
            await InsertPayloadAsync(db, null, clear, now, now.AddHours(24), PasswordResetRequestWorkType,
                anonymous: true, bestEffort: true, ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    public async Task MaintainAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
        await MaintainCoreAsync(db, now, ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    // Classifica as linhas por estado e motivo; as quatro atualizações são disjuntas e aplicam-se por esta ordem.
    private static async Task MaintainCoreAsync(AuthDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        // Pedido de reposição com lease expirada e tentativas por gastar: volta à fila, payload intacto.
        await db.EmailOutbox.Where(x => x.State == "processing" && x.LeaseUntilUtc <= now && x.FailureCode == PasswordResetRequestWorkType
                && x.Attempts < 4 && x.ExpiresUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "pending").SetProperty(x => x.NextAttemptUtc, now.AddSeconds(30))
                .SetProperty(x => x.CompletedUtc, (DateTimeOffset?)null), ct).ConfigureAwait(false);
        // Pedido de reposição esgotado.
        await db.EmailOutbox.Where(x => x.State == "processing" && x.LeaseUntilUtc <= now && x.FailureCode == PasswordResetRequestWorkType
                && (x.Attempts >= 4 || x.ExpiresUtc <= now))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "failed").SetProperty(x => x.Payload, (byte[]?)null)
                .SetProperty(x => x.CompletedUtc, (DateTimeOffset?)now).SetProperty(x => x.FailureCode, "exhausted"), ct).ConfigureAwait(false);
        // Email cujo envio ficou a meio (lease expirada; motivo ausente ou outro): resultado ambíguo, nunca reenviado automaticamente.
        await db.EmailOutbox.Where(x => x.State == "processing" && x.LeaseUntilUtc <= now && x.FailureCode != PasswordResetRequestWorkType)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "failed").SetProperty(x => x.Payload, (byte[]?)null)
                .SetProperty(x => x.CompletedUtc, (DateTimeOffset?)now).SetProperty(x => x.FailureCode, "ambiguous"), ct).ConfigureAwait(false);
        // Pendente expirado.
        await db.EmailOutbox.Where(x => x.State == "pending" && x.ExpiresUtc <= now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "failed").SetProperty(x => x.Payload, (byte[]?)null)
                .SetProperty(x => x.CompletedUtc, (DateTimeOffset?)now).SetProperty(x => x.FailureCode, "expired"), ct).ConfigureAwait(false);

        // Retenção (lotes de 500): tokens usados/expirados há mais de 7 dias e mensagens terminadas há mais de 7 dias.
        var tokenCutoff = now.AddDays(-7);
        var staleTokens = await db.EmailTokens.Where(x => x.ExpiresUtc <= tokenCutoff && (x.ConsumedUtc == null || x.ConsumedUtc <= tokenCutoff))
            .OrderBy(x => x.ExpiresUtc).Select(x => x.TokenHash).Take(500).ToListAsync(ct).ConfigureAwait(false);
        if (staleTokens.Count > 0)
            await db.EmailTokens.Where(x => staleTokens.Contains(x.TokenHash)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        var staleMessages = await db.EmailOutbox.Where(x => (x.State == "sent" || x.State == "failed") && x.CompletedUtc < tokenCutoff)
            .OrderBy(x => x.CompletedUtc).Select(x => x.MessageId).Take(500).ToListAsync(ct).ConfigureAwait(false);
        if (staleMessages.Count > 0)
            await db.EmailOutbox.Where(x => staleMessages.Contains(x.MessageId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    public async Task<OutboxDelivery?> ClaimAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var db = Context();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);
        // Um único despachante de cada vez entre instâncias.
        await AcquireApplicationLockAsync(db, "PocketVault.Email.Outbox.Dispatch", "Email dispatch unavailable.", ct).ConfigureAwait(false);
        await MaintainCoreAsync(db, now, ct).ConfigureAwait(false);
        if (await db.EmailOutbox.AnyAsync(x => x.State == "processing", ct).ConfigureAwait(false)
            || await db.EmailOutbox.AnyAsync(x => x.LeaseUntilUtc > now.AddSeconds(105), ct).ConfigureAwait(false))
        {
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return null;
        }
        var candidate = await db.EmailOutbox.Where(x => x.State == "pending" && x.NextAttemptUtc <= now && x.ExpiresUtc > now && x.Attempts < 4)
            .OrderBy(x => x.FailureCode == PasswordResetRequestWorkType ? 1 : 0) // segurança autenticada antes dos pedidos anónimos
            .ThenBy(x => x.NextAttemptUtc).ThenBy(x => x.CreatedUtc).ThenBy(x => x.MessageId)
            .Select(x => (Guid?)x.MessageId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (candidate is not { } messageId)
        {
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return null;
        }
        var lease = Guid.NewGuid();
        if (await db.EmailOutbox.Where(x => x.MessageId == messageId && x.State == "pending")
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "processing").SetProperty(x => x.Attempts, x => x.Attempts + 1)
                    .SetProperty(x => x.LeaseId, (Guid?)lease).SetProperty(x => x.LeaseUntilUtc, (DateTimeOffset?)now.AddSeconds(120)), ct).ConfigureAwait(false) != 1)
        {
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return null;
        }
        var claimed = await db.EmailOutbox.Where(x => x.MessageId == messageId && x.LeaseId == lease)
            .Select(x => new { x.Payload, x.Attempts, x.CreatedUtc, x.FailureCode }).SingleAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        var result = new OutboxDelivery(messageId, lease, claimed.Payload ?? [], claimed.Attempts, claimed.CreatedUtc,
            string.Equals(claimed.FailureCode, PasswordResetRequestWorkType, StringComparison.Ordinal));
        QueueAge.Record((now - result.CreatedUtc).TotalSeconds);
        return result;
    }

    public EmailOutboxWorkItem ReadWorkItem(OutboxDelivery delivery)
    {
        var clear = _protector.Unprotect(delivery.Payload);
        try
        {
            using var document = JsonDocument.Parse(clear);
            if (document.RootElement.TryGetProperty("WorkType", out var type))
            {
                if (!string.Equals(type.GetString(), PasswordResetRequestWorkType, StringComparison.Ordinal))
                    throw new CryptographicException("Invalid email payload.");
                var request = JsonSerializer.Deserialize<PasswordResetRequestPayload>(clear)
                    ?? throw new CryptographicException("Invalid email payload.");
                return new(null, new AccountPasswordResetWorkItem(request.EmailNormalized, request.Language));
            }
            return new(JsonSerializer.Deserialize<TransactionalEmail>(clear) ?? throw new CryptographicException("Invalid email payload."), null);
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    public TransactionalEmail Read(OutboxDelivery delivery) => ReadWorkItem(delivery).Email
        ?? throw new CryptographicException("Invalid email payload.");

    public async Task FinishAsync(OutboxDelivery delivery, EmailDeliveryOutcome outcome, DateTimeOffset now, CancellationToken ct)
    {
        var retry = outcome == EmailDeliveryOutcome.Retryable && delivery.Attempts < 4;
        var state = outcome == EmailDeliveryOutcome.Sent ? "sent" : retry ? "pending" : "failed";
        var reason = outcome switch
        {
            EmailDeliveryOutcome.Sent => "accepted", EmailDeliveryOutcome.Ambiguous => "ambiguous",
            EmailDeliveryOutcome.Retryable => retry ? "transient" : "exhausted", _ => "permanent"
        };
        if (retry && delivery.IsPasswordResetRequest) reason = PasswordResetRequestWorkType;
        var next = now.AddSeconds(30 * Math.Pow(2, delivery.Attempts - 1));
        await using var db = Context();
        // Só quem ainda detém a lease (válida) fecha a mensagem.
        var leased = db.EmailOutbox.Where(x => x.MessageId == delivery.MessageId && x.LeaseId == delivery.LeaseId
            && x.State == "processing" && x.LeaseUntilUtc > now);
        var changed = state == "pending"
            ? await leased.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, state).SetProperty(x => x.NextAttemptUtc, next)
                .SetProperty(x => x.CompletedUtc, (DateTimeOffset?)null).SetProperty(x => x.FailureCode, reason), ct).ConfigureAwait(false)
            : await leased.ExecuteUpdateAsync(set => set.SetProperty(x => x.State, state).SetProperty(x => x.Payload, (byte[]?)null)
                .SetProperty(x => x.NextAttemptUtc, next).SetProperty(x => x.CompletedUtc, (DateTimeOffset?)now)
                .SetProperty(x => x.FailureCode, reason), ct).ConfigureAwait(false);
        if (changed == 1)
            Transitions.Add(1, new KeyValuePair<string, object?>("state", state), new("reason", reason));
    }

    private sealed record PasswordResetRequestPayload(string WorkType, string EmailNormalized, EmailLanguage Language);
}
