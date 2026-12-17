// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso

namespace PocketVault.WebReplicaImport;

internal static class ImporterProgram
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--verify")
        {
            try
            {
                var verified = await WebReplicaImporter.VerifyAsync(args[1]);
                Console.WriteLine($"Encrypted replica verified. Vault: {verified.VaultId:D}; entries: {verified.Entries}; notes: {verified.Notes}.");
                return 0;
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException
                                               or PocketVault.Web.Application.Replica.EncryptedVaultReplicaUnavailableException)
            {
                Console.Error.WriteLine("The replica file is not one the site would serve.");
                return 1;
            }
        }

        if (args.Length != 4 || args[0] != "--backup" || args[2] != "--output")
        {
            Console.Error.WriteLine("Usage: PocketVault.WebReplicaImport --backup <backup.pvbak|backup.pvbak-full> --output <relative-replica-path>");
            Console.Error.WriteLine("       PocketVault.WebReplicaImport --verify <replica-file>");
            return 2;
        }

        try
        {
            var result = await WebReplicaImporter.ImportAsync(args[1], args[3]);
            Console.WriteLine($"Encrypted replica published. Vault: {result.VaultId:D}; entries: {result.Entries}; notes: {result.Notes}.");
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine("The encrypted replica could not be imported. The existing replica was not changed.");
            return 1;
        }
    }

}
