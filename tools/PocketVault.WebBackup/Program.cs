// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebBackup.Acquisition;
using PocketVault.WebBackup.Commands;
using PocketVault.WebBackup.Configuration;
using PocketVault.WebBackup.Operations;

namespace PocketVault.WebBackup;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var parsed = BackupCommandParser.Parse(args);
        if (parsed.ExitCode != 0 || parsed.Command is null)
        {
            Console.WriteLine(parsed.Message);
            return parsed.ExitCode;
        }

        try
        {
            var options = BackupToolOptionsLoader.Load(parsed.ConfigurationPath!, ReadEnvironment());
            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
            Console.CancelKeyPress += handler;
            try { return await new BackupToolRunner().RunAsync(parsed.Command.Value, parsed.Apply, options, cancellation.Token, parsed.BundlePath, parsed.Import).ConfigureAwait(false); }
            finally { Console.CancelKeyPress -= handler; }
        }
        catch (BackupToolConfigurationException exception)
        {
            await Console.Error.WriteLineAsync($"[{exception.Code}] {exception.Message}");
            return 3;
        }
        catch (BackupAcquisitionException exception)
        {
            // Mensagens constantes e não sensíveis (sem caminhos, hashes nem nomes).
            await Console.Error.WriteLineAsync($"[{exception.Code}] {exception.Message}");
            return 1;
        }
        catch (OperationCanceledException)
        {
            await Console.Error.WriteLineAsync("[CANCELLED] The operation was cancelled safely.");
            return 130;
        }
        catch (Exception)
        {
            await Console.Error.WriteLineAsync("[OPERATION_FAILED] The backup operation failed; sensitive diagnostics were suppressed.");
            return 1;
        }
    }

    private static IReadOnlyDictionary<string, string?> ReadEnvironment() =>
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["POCKETVAULT_BACKUP_SFTP_HOST_KEY_SHA256"] = Environment.GetEnvironmentVariable("POCKETVAULT_BACKUP_SFTP_HOST_KEY_SHA256"),
            ["POCKETVAULT_BACKUP_SFTP_PRIVATE_KEY_FILE"] = Environment.GetEnvironmentVariable("POCKETVAULT_BACKUP_SFTP_PRIVATE_KEY_FILE"),
            ["POCKETVAULT_BACKUP_AGE_EXECUTABLE"] = Environment.GetEnvironmentVariable("POCKETVAULT_BACKUP_AGE_EXECUTABLE"),
            ["POCKETVAULT_BACKUP_AGE_IDENTITY_FILE"] = Environment.GetEnvironmentVariable("POCKETVAULT_BACKUP_AGE_IDENTITY_FILE"),
            ["POCKETVAULT_BACKUP_SQL_CONNECTION_STRING"] = Environment.GetEnvironmentVariable("POCKETVAULT_BACKUP_SQL_CONNECTION_STRING"),
            ["POCKETVAULT_ADMIN_AUDIT_SOURCE_SQL_CONNECTION_STRING"] = Environment.GetEnvironmentVariable("POCKETVAULT_ADMIN_AUDIT_SOURCE_SQL_CONNECTION_STRING")
        };
}
