// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.WebDevelopmentReplica;

if (args.Length != 2 || !string.Equals(args[0], "--output", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: PocketVault.WebDevelopmentReplica --output <path>");
    return 2;
}

try
{
    await DevelopmentReplicaGenerator.WriteAsync(args[1]);
    Console.WriteLine("Synthetic encrypted development replica created.");
    return 0;
}
catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("The synthetic encrypted development replica could not be created.");
    return 1;
}
