// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Web.Application.Feedback;
using PocketVault.Web.Feedback;

namespace PocketVault.Web.IntegrationTests;

public sealed class FeedbackRetentionWorkerTests
{
    [Fact]
    public async Task A_round_applies_the_365_day_default_with_the_system_actor_and_stops_when_a_batch_is_not_full()
    {
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var store = new Store([1000, 400, 999]);
        var worker = Create(store, now, null);

        var removed = await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1400, removed);
        Assert.Equal(2, store.Calls);
        Assert.Equal(now.AddDays(-365), store.Before);
        Assert.Equal(Guid.Empty, store.Mutation!.AdministratorId);
        Assert.Equal("retention-auto", store.Mutation.Action);
    }

    [Fact]
    public async Task The_configured_retention_is_clamped_to_at_least_30_days()
    {
        var now = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var store = new Store([0]);
        var worker = Create(store, now, "5");

        await worker.RunOnceAsync(CancellationToken.None);

        Assert.Equal(now.AddDays(-30), store.Before);
    }

    private static FeedbackRetentionWorker Create(Store store, DateTimeOffset now, string? days)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IFeedbackStore>(store);
        services.AddSingleton(new FeedbackAdminService(store, new Clock(now)));
        var values = new Dictionary<string, string?>();
        if (days is not null) values["Feedback:RetentionDays"] = days;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new FeedbackRetentionWorker(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), configuration,
            new Clock(now), NullLogger<FeedbackRetentionWorker>.Instance);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Store(int[] batches) : IFeedbackStore
    {
        public int Calls { get; private set; }
        public DateTimeOffset? Before { get; private set; }
        public FeedbackMutation? Mutation { get; private set; }

        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct)
        {
            Before = before; Mutation = mutation;
            return Task.FromResult(batches[Calls++]);
        }

        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct) => throw new NotSupportedException();
        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
