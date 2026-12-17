// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Retention;

namespace PocketVault.WebBackup.Reporting;

public sealed record BackupStatusSnapshot(string State, DateTimeOffset? LastBundleUtc, bool LastRecoveryValidated,
    int VerifiedBundles, IReadOnlyList<string> Findings, long LatestBundleBytes = 0,
    double? AgeHours = null, long? FreeSpaceBytes = null);

public sealed class BackupStatusReporter
{
    public string Format(BackupStatusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var last = snapshot.LastBundleUtc?.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "none";
        var findings = snapshot.Findings.Count == 0 ? "none" : string.Join(",", snapshot.Findings.Select(SafeCode));
        var age = snapshot.AgeHours is null ? "unknown" : Math.Max(0, snapshot.AgeHours.Value).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        var free = snapshot.FreeSpaceBytes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
        return $"state={SafeCode(snapshot.State)} last_bundle_utc={last} age_hours={age} latest_bytes={Math.Max(0, snapshot.LatestBundleBytes)} free_bytes={free} recovery_validated={snapshot.LastRecoveryValidated.ToString().ToLowerInvariant()} verified_bundles={Math.Max(0, snapshot.VerifiedBundles)} findings={findings}";
    }

    public string Format(RetentionPlan plan) =>
        $"retention planned_utc={plan.PlannedAtUtc:O} kept={plan.Kept.Count} delete_candidates={plan.DeleteCandidates.Count} unverified={plan.UnverifiedFiles.Count}";

    private static string SafeCode(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 64 || value.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '-')
            ? "invalid" : value;
}
