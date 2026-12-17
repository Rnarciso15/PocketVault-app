// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.E2EFixture;

internal static class Program
{
    public static Task<int> Main(string[] args) => FixtureCommands.RunAsync(args, Console.In, Console.Out, Console.Error);
}
