// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using PocketVault.WebBackup.Acquisition;

namespace PocketVault.WebBackup.Commands;

public enum BackupCommand
{
    Status,
    Acquire,
    Package,
    Verify,
    RestoreCheck,
    Retention,
    AuditExport,
    ImportBak
}

public sealed record BackupCommandParseResult(
    BackupCommand? Command,
    string? ConfigurationPath,
    bool Apply,
    int ExitCode,
    string Code,
    string Message,
    string? BundlePath = null,
    ManualBakImportRequest? Import = null);

public static partial class BackupCommandParser
{
    public static BackupCommandParseResult Parse(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length == 0 || arguments is ["--help"] or ["-h"] or ["help"])
            return new(null, null, false, 0, "HELP", Usage);

        var command = arguments[0] switch
        {
            "status" => BackupCommand.Status,
            "acquire" => BackupCommand.Acquire,
            "package" => BackupCommand.Package,
            "verify" => BackupCommand.Verify,
            "restore-check" => BackupCommand.RestoreCheck,
            "retention" => BackupCommand.Retention,
            "audit-export" => BackupCommand.AuditExport,
            "import-bak" => BackupCommand.ImportBak,
            _ => (BackupCommand?)null
        };
        if (command is null) return UsageError("COMMAND_UNKNOWN", "The command is not supported.");

        string? configurationPath = null;
        string? bundlePath = null;
        string? bakPath = null, expectedSha256 = null, documentsDirectory = null;
        DateTimeOffset? exportedUtc = null;
        var apply = false;
        for (var index = 1; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--config" when index + 1 < arguments.Length && configurationPath is null:
                    configurationPath = arguments[++index];
                    break;
                case "--bundle" when command == BackupCommand.Verify && index + 1 < arguments.Length
                    && bundlePath is null && !string.IsNullOrWhiteSpace(arguments[index + 1]):
                    bundlePath = arguments[++index];
                    break;
                case "--bak" when command == BackupCommand.ImportBak && index + 1 < arguments.Length
                    && bakPath is null && !string.IsNullOrWhiteSpace(arguments[index + 1]):
                    bakPath = arguments[++index];
                    break;
                case "--exported-utc" when command == BackupCommand.ImportBak && index + 1 < arguments.Length && exportedUtc is null:
                    if (!TryParseExplicitUtcOffset(arguments[++index], out var parsedExport))
                        return UsageError("EXPORTED_UTC_INVALID", "--exported-utc must be an ISO 8601 instant with Z or an explicit offset.");
                    exportedUtc = parsedExport;
                    break;
                case "--sha256" when command == BackupCommand.ImportBak && index + 1 < arguments.Length && expectedSha256 is null:
                    expectedSha256 = arguments[++index];
                    break;
                case "--documents-dir" when command == BackupCommand.ImportBak && index + 1 < arguments.Length
                    && documentsDirectory is null && !string.IsNullOrWhiteSpace(arguments[index + 1]):
                    documentsDirectory = arguments[++index];
                    break;
                case "--apply" when command == BackupCommand.Retention && !apply:
                    apply = true;
                    break;
                case "--dry-run" when command == BackupCommand.Retention && !apply:
                    apply = false;
                    break;
                default:
                    return UsageError("ARGUMENT_INVALID", "The command arguments are invalid.");
            }
        }

        if (string.IsNullOrWhiteSpace(configurationPath))
            return UsageError("CONFIG_PATH_REQUIRED", "A configuration file must be specified.");

        if (command == BackupCommand.ImportBak)
        {
            if (bakPath is null || exportedUtc is null)
                return UsageError("IMPORT_ARGUMENTS_REQUIRED", "import-bak requires --bak and --exported-utc.");
            return new(command, configurationPath, apply, 0, "OK", string.Empty, null,
                new ManualBakImportRequest(bakPath, exportedUtc.Value, expectedSha256, documentsDirectory));
        }

        return new(command, configurationPath, apply, 0, "OK", string.Empty, bundlePath);
    }

    private static bool TryParseExplicitUtcOffset(string value, out DateTimeOffset result)
    {
        result = default;
        return OffsetSuffix().IsMatch(value) && DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out result);
    }

    [GeneratedRegex(@"(Z|[+-][0-9]{2}:[0-9]{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex OffsetSuffix();

    private static BackupCommandParseResult UsageError(string code, string message) =>
        new(null, null, false, 2, code, message + Environment.NewLine + Usage);

    private const string Usage = "Usage: PocketVault.WebBackup <status|acquire|package|verify|restore-check|retention|audit-export|import-bak> --config <path> [--apply] [--bundle <path for verify>] [import-bak: --bak <file.bak> --exported-utc <ISO-8601 with Z> [--sha256 <hex>] [--documents-dir <dir>]]";
}
