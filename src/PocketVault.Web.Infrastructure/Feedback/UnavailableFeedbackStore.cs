// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.Infrastructure.Feedback;

/// <summary>Falha fechada quando a ligação não foi configurada, sem tentar destinos implícitos.</summary>
public sealed class UnavailableFeedbackStore : IFeedbackStore
{
    public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) => Task.FromException(new FeedbackUnavailableException());
    public Task<FeedbackAddOutcome> AddFeedbackAsync(NewFeedbackEntry entry, CancellationToken ct) => Unavailable<FeedbackAddOutcome>();
    public Task MarkForwardedAsync(Guid id, CancellationToken ct) => Unavailable<bool>();
    public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => Unavailable<FeedbackPage>();
    public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => Unavailable<FeedbackEntry?>();
    public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => Unavailable<bool>();
    public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => Unavailable<bool>();
    public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => Unavailable<bool>();
    public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct) => Unavailable<bool>();
    public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PublicTestimonial>>([]);
    public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) => Unavailable<FeedbackStatistics>();
    public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct) => Unavailable<int>();
    private static Task<T> Unavailable<T>() => Task.FromException<T>(new FeedbackUnavailableException());
}

/// <summary>Sem ligação à base não há convites; a recusa responde como se não houvesse token.</summary>
public sealed class UnavailableFeedbackInvitationStore : IFeedbackInvitationStore
{
    public Task<int> InviteDueAsync(DateTimeOffset now, FeedbackInvitationOptions settings, string publicOrigin, CancellationToken ct) => Task.FromResult(0);
    public Task<bool> DeclineAsync(string token, CancellationToken ct) => Task.FromResult(false);
    public Task<int> PurgeAsync(DateTimeOffset before, CancellationToken ct) => Task.FromResult(0);
}
