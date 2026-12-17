// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Configuration;

namespace PocketVault.WebBackup.Retention;

public sealed record RetentionItem(string Path, long Length, DateTime LastWriteUtc, IReadOnlyList<string> Reasons);
public sealed record RetentionPlan(IReadOnlyList<RetentionItem> Kept, IReadOnlyList<RetentionItem> DeleteCandidates,
    IReadOnlyList<string> UnverifiedFiles, DateTimeOffset PlannedAtUtc);
public sealed record RecoveryVerificationEvidence(bool CryptographicIntegrityValid, bool IsRecoveryValidated);

public sealed class RetentionPlanner(Func<string, CancellationToken, Task<RecoveryVerificationEvidence>> verifyRecoverySet)
{
    private readonly Func<string, CancellationToken, Task<RecoveryVerificationEvidence>> _verifyRecoverySet = verifyRecoverySet
        ?? throw new ArgumentNullException(nameof(verifyRecoverySet));

    public Task<RecoveryVerificationEvidence> VerifyRecoverySetAsync(string path, CancellationToken cancellationToken) =>
        _verifyRecoverySet(path, cancellationToken);

    public async Task<RetentionPlan> PlanAsync(string directory, RetentionPolicy policy, DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.Daily < 1 || policy.Weekly < 1 || policy.Monthly < 1)
            throw new ArgumentOutOfRangeException(nameof(policy));
        var root = Path.GetFullPath(directory);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("The backup directory does not exist.");
        EnsureNoReparsePoints(root);
        var files = Directory.EnumerateFiles(root, "*.pvb.age", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path))
            .Where(file => file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0)
            .Select(file => new RetentionItem(file.FullName, file.Length, file.LastWriteTimeUtc, []))
            .OrderByDescending(item => item.LastWriteUtc)
            .ToArray();
        var verified = new List<RetentionItem>();
        var unverified = new List<string>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.LastWriteUtc > nowUtc.UtcDateTime.AddMinutes(5))
            {
                unverified.Add(file.Path);
                continue;
            }
            try
            {
                var evidence = await _verifyRecoverySet(file.Path, cancellationToken).ConfigureAwait(false);
                if (evidence.CryptographicIntegrityValid && evidence.IsRecoveryValidated) verified.Add(file);
                else unverified.Add(file.Path);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { unverified.Add(file.Path); }
        }
        if (verified.Count == 0)
            throw new InvalidOperationException("No verified recovery bundle exists; retention cannot produce a safe plan.");

        var reasons = verified.ToDictionary(item => item.Path, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
        var anchor = nowUtc.UtcDateTime.Date;
        AddBuckets(verified, reasons, "daily", item => item.LastWriteUtc.Date,
            item => item.LastWriteUtc.Date >= anchor.AddDays(-(policy.Daily - 1)) && item.LastWriteUtc.Date <= anchor, policy.Daily);
        var monday = anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
        AddBuckets(verified, reasons, "weekly", item => item.LastWriteUtc.Date.AddDays(-(((int)item.LastWriteUtc.DayOfWeek + 6) % 7)),
            item => item.LastWriteUtc.Date >= monday.AddDays(-7 * (policy.Weekly - 1)) && item.LastWriteUtc.Date <= anchor, policy.Weekly);
        var monthStart = new DateTime(anchor.Year, anchor.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        AddBuckets(verified, reasons, "monthly", item => new DateTime(item.LastWriteUtc.Year, item.LastWriteUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc),
            item => item.LastWriteUtc < monthStart.AddMonths(1) && item.LastWriteUtc >= monthStart.AddMonths(-(policy.Monthly - 1)), policy.Monthly);

        var kept = verified.Where(item => reasons[item.Path].Count != 0)
            .Select(item => item with { Reasons = reasons[item.Path].Order(StringComparer.Ordinal).ToArray() })
            .OrderByDescending(item => item.LastWriteUtc).ToArray();
        var deletion = verified.Where(item => reasons[item.Path].Count == 0).OrderBy(item => item.LastWriteUtc).ToArray();
        if (kept.Length == 0) throw new InvalidOperationException("Retention selected no verified recovery bundle.");
        return new RetentionPlan(kept, deletion, unverified.AsReadOnly(), nowUtc.ToUniversalTime());
    }

    private static void AddBuckets(IReadOnlyList<RetentionItem> files,
        IReadOnlyDictionary<string, HashSet<string>> reasons, string label, Func<RetentionItem, DateTime> bucket,
        Func<RetentionItem, bool> inWindow, int count)
    {
        foreach (var selected in files.Where(inWindow).GroupBy(bucket).OrderByDescending(group => group.Key).Take(count)
            .Select(group => group.OrderByDescending(item => item.LastWriteUtc).First()))
            reasons[selected.Path].Add(label);
    }

    internal static void EnsureNoReparsePoints(string path)
    {
        var current = new DirectoryInfo(Path.GetFullPath(path));
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("The retention directory contains a reparse point.");
            current = current.Parent;
        }
    }
}
