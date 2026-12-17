// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Retention;

namespace PocketVault.WebBackup.Tests.Retention;

public sealed class RetentionPlannerTests
{
    [Fact]
    public async Task Keeps_daily_weekly_and_monthly_generations_and_never_selects_corrupt_or_future_files_for_deletion()
    {
        using var fixture = new RetentionFixture();
        var now = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
        for (var day = 0; day < 120; day++) fixture.Add(now.AddDays(-day), $"valid-{day}");
        fixture.Add(now.AddHours(1), "future");
        fixture.Add(now.AddDays(-121), "corrupt");
        var planner = new RetentionPlanner((path, _) => Task.FromResult(Path.GetFileName(path).Contains("corrupt", StringComparison.Ordinal)
            ? new RecoveryVerificationEvidence(false, false) : new RecoveryVerificationEvidence(true, true)));

        var plan = await planner.PlanAsync(fixture.Root, RetentionPolicy.Default, now, CancellationToken.None);

        Assert.Equal(7, plan.Kept.Count(item => item.Reasons.Contains("daily", StringComparer.Ordinal)));
        Assert.Contains(plan.Kept, item => item.Reasons.Contains("weekly", StringComparer.Ordinal));
        Assert.Contains(plan.Kept, item => item.Reasons.Contains("monthly", StringComparer.Ordinal));
        Assert.DoesNotContain(plan.DeleteCandidates, item => Path.GetFileName(item.Path).Contains("corrupt", StringComparison.Ordinal));
        Assert.DoesNotContain(plan.DeleteCandidates, item => Path.GetFileName(item.Path).Contains("future", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Missing_or_all_corrupt_directory_has_no_deletion_plan()
    {
        using var fixture = new RetentionFixture();
        var planner = new RetentionPlanner((_, _) => Task.FromResult(new RecoveryVerificationEvidence(false, false)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => planner.PlanAsync(fixture.Root, RetentionPolicy.Default, DateTimeOffset.UtcNow, CancellationToken.None));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => planner.PlanAsync(Path.Combine(fixture.Root, "missing"), RetentionPolicy.Default, DateTimeOffset.UtcNow, CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_plans_are_read_only_and_consistent()
    {
        using var fixture = new RetentionFixture();
        for (var day = 0; day < 20; day++) fixture.Add(DateTimeOffset.UtcNow.AddDays(-day), $"bundle-{day}");
        var planner = new RetentionPlanner((_, _) => Task.FromResult(new RecoveryVerificationEvidence(true, true)));
        var plans = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => planner.PlanAsync(fixture.Root, RetentionPolicy.Default, DateTimeOffset.UtcNow, CancellationToken.None)));
        Assert.All(plans, plan => Assert.Equal(plans[0].DeleteCandidates.Select(item => item.Path).Order(), plan.DeleteCandidates.Select(item => item.Path).Order()));
    }

    [Fact]
    public async Task Bundle_with_valid_crypto_but_failed_restore_cannot_make_older_recovery_a_deletion_candidate()
    {
        using var fixture = new RetentionFixture();
        var now = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
        var onlyRestorable = fixture.Add(now.AddDays(-130), "restorable-old");
        var cryptoOnly = fixture.Add(now.AddHours(-1), "crypto-valid-but-inconsistent");
        var planner = new RetentionPlanner((path, _) => Task.FromResult(
            path == onlyRestorable ? new RecoveryVerificationEvidence(true, true) : new RecoveryVerificationEvidence(true, false)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => planner.PlanAsync(fixture.Root, RetentionPolicy.Default, now, CancellationToken.None));

        Assert.True(File.Exists(onlyRestorable));
        Assert.True(File.Exists(cryptoOnly));
    }

    private sealed class RetentionFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "pv-retention-test-" + Guid.NewGuid().ToString("N"));
        public RetentionFixture() => Directory.CreateDirectory(Root);
        public string Add(DateTimeOffset date, string content)
        {
            var path = Path.Combine(Root, date.UtcDateTime.ToString("yyyyMMddHHmmssfff") + "-" + content + ".pvb.age");
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, date.UtcDateTime);
            return path;
        }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }
}
