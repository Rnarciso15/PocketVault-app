// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Retention;

namespace PocketVault.WebBackup.Tests.Retention;

public sealed class RetentionExecutorTests
{
    [Fact]
    public async Task Dry_run_is_default_and_apply_keeps_verified_survivors()
    {
        var root = Path.Combine(Path.GetTempPath(), "pv-retention-exec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var now = new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero);
            for (var day = 0; day < 30; day++)
            {
                var path = Path.Combine(root, $"bundle-{day}.pvb.age");
                await File.WriteAllTextAsync(path, "synthetic");
                File.SetLastWriteTimeUtc(path, now.AddDays(-day).UtcDateTime);
            }
            var planner = new RetentionPlanner((_, _) => Task.FromResult(new RecoveryVerificationEvidence(true, true)));
            var executor = new RetentionExecutor(planner);
            var dryRun = await executor.ExecuteAsync(root, RetentionPolicy.Default, false, now, CancellationToken.None);
            Assert.False(dryRun.Applied);
            Assert.DoesNotContain(dryRun.Plan.DeleteCandidates, item => !File.Exists(item.Path));

            var applied = await executor.ExecuteAsync(root, RetentionPolicy.Default, true, now, CancellationToken.None);
            Assert.True(applied.Applied);
            Assert.True(applied.DeletedCount > 0);
            Assert.NotEmpty(applied.Plan.Kept);
            Assert.All(applied.Plan.Kept, item => Assert.True(File.Exists(item.Path)));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Retention_refuses_deletion_when_no_bundle_verifies()
    {
        var root = Path.Combine(Path.GetTempPath(), "pv-retention-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "invalid.pvb.age"), "synthetic");
            var executor = new RetentionExecutor(new RetentionPlanner((_, _) => Task.FromResult(new RecoveryVerificationEvidence(false, false))));
            await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(root, RetentionPolicy.Default, true,
                DateTimeOffset.UtcNow, CancellationToken.None));
            Assert.True(File.Exists(Path.Combine(root, "invalid.pvb.age")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact(Skip = "Requires Windows symbolic-link privilege, unavailable in the current validation environment.")]
    public void Retention_lock_rejects_a_reparse_point_without_touching_its_target()
    {
        var root = Path.Combine(Path.GetTempPath(), "pv-retention-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var target = Path.Combine(root, "keep.txt");
        var link = Path.Combine(root, ".pv-retention.lock");
        File.WriteAllText(target, "synthetic target");
        try
        {
            File.CreateSymbolicLink(link, target);

            Assert.Throws<InvalidOperationException>(() => RetentionExecutor.EnsureLockPathIsSafe(link));
            Assert.Equal("synthetic target", File.ReadAllText(target));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
