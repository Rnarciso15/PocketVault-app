// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.IntegrationTests;

public sealed class FeedbackAdminServiceTests
{
    private static readonly CancellationToken CancellationToken = CancellationToken.None;

    [Fact]
    public async Task Export_reads_multiple_pages_and_neutralizes_formula_cells()
    {
        var store = new Store();
        for (var index = 0; index < 101; index++)
            store.Entries.Add(Entry(index == 0 ? "=1+1" : $"Synthetic {index}"));
        var service = new FeedbackAdminService(store, new FixedTimeProvider(DateTimeOffset.UnixEpoch));

        var csv = await service.TryExportCsvAsync(new FeedbackQuery(), CancellationToken);

        Assert.NotNull(csv);
        Assert.Contains("\"'=1+1\"", csv);
        Assert.Equal([0, 100], store.ReadOffsets);
    }

    [Fact]
    public async Task Export_rejects_more_than_5000_rows_before_reading_another_page()
    {
        var store = new Store { TotalOverride = 5001 };
        var service = new FeedbackAdminService(store, new FixedTimeProvider(DateTimeOffset.UnixEpoch));

        var csv = await service.TryExportCsvAsync(new FeedbackQuery(), CancellationToken);

        Assert.Null(csv);
        Assert.Equal([0], store.ReadOffsets);
    }

    [Fact]
    public async Task Export_allows_exactly_5000_rows()
    {
        var store = new Store { TotalOverride = 5000 };
        for (var index = 0; index < 5000; index++)
            store.Entries.Add(Entry($"Synthetic {index}"));
        var service = new FeedbackAdminService(store, new FixedTimeProvider(DateTimeOffset.UnixEpoch));

        var csv = await service.TryExportCsvAsync(new FeedbackQuery(), CancellationToken);

        Assert.NotNull(csv);
        Assert.Equal(Enumerable.Range(0, 50).Select(page => page * 100), store.ReadOffsets);
    }

    [Theory]
    [InlineData(5, 30)]
    [InlineData(5000, 3650)]
    public async Task Retention_clamps_configured_days_and_uses_the_injected_clock(int configuredDays, int expectedDays)
    {
        var now = new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);
        var store = new Store();
        var service = new FeedbackAdminService(store, new FixedTimeProvider(now));

        var result = await service.DeleteExpiredAsync(configuredDays, new(Guid.NewGuid(), "retention-delete", now), CancellationToken);

        Assert.Equal(expectedDays, result.RetentionDays);
        Assert.Equal(3, result.Deleted);
        Assert.Equal(now.AddDays(-expectedDays), store.DeleteBefore);
    }

    [Fact]
    public async Task Statistics_passes_the_requested_scope_and_current_utc_time_to_the_store()
    {
        var now = new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);
        var store = new Store();
        var service = new FeedbackAdminService(store, new FixedTimeProvider(now));

        await service.GetStatisticsAsync(30, "pro-cloud", "0.5.3", CancellationToken);

        Assert.Equal((30, now, "pro-cloud", "0.5.3"), store.StatisticsArguments);
    }

    private static FeedbackEntry Entry(string comment) => new(Guid.NewGuid(), "feedback", "experience", "new",
        DateTimeOffset.UnixEpoch, comment, null, null, null, null, false, false, false, new(), null, false,
        "not-applicable", null, null, null);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Store : IFeedbackStore
    {
        public List<FeedbackEntry> Entries { get; } = [];
        public List<int> ReadOffsets { get; } = [];
        public int? TotalOverride { get; init; }
        public DateTimeOffset? DeleteBefore { get; private set; }
        public (int Days, DateTimeOffset Now, string? Plan, string? Version) StatisticsArguments { get; private set; }

        public Task<FeedbackPage> ReadAsync(FeedbackQuery query, CancellationToken ct)
        {
            ReadOffsets.Add(query.Offset);
            return Task.FromResult(new FeedbackPage(Entries.Skip(query.Offset).Take(query.Limit).ToArray(), TotalOverride ?? Entries.Count));
        }

        public Task<int> DeleteExpiredAsync(DateTimeOffset before, FeedbackMutation mutation, CancellationToken ct)
        {
            DeleteBefore = before;
            return Task.FromResult(3);
        }

        public Task<FeedbackStatistics> StatisticsAsync(int days, DateTimeOffset now, string? plan, string? version, CancellationToken ct)
        {
            StatisticsArguments = (days, now, plan, version);
            return Task.FromResult(new FeedbackStatistics(days, 0, 0, null, 0, 0, 0, 0, [], [], [], [], [], [], 0, null, []));
        }

        public Task AddAsync(NewFeedbackEntry entry, CancellationToken ct) => throw new NotSupportedException();
        public Task<FeedbackEntry?> FindAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetStatusAsync(Guid id, string status, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> SetPublishedAsync(Guid id, bool published, FeedbackMutation mutation, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> WithdrawAsync(Guid id, byte[] tokenHash, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PublicTestimonial>> ReadTestimonialsAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
