// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.E2EFixture;

namespace PocketVault.IntegrationTests;

public sealed class E2EFixtureCliTests
{
    [Fact]
    public async Task GenerateCommandRejectsArbitraryBackupInputsBeforePromptingForPassword()
    {
        using var input = new StringReader("synthetic-cli-password\n");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await FixtureCommands.RunAsync(
            ["generate", "--output", Path.Combine(Path.GetTempPath(), "PocketVault-untrusted"), "--backup", "production.pvbak"],
            input, output, error);

        Assert.NotEqual(0, exitCode);
        Assert.Equal('s', (char)input.Read());
        Assert.False(output.ToString().Contains("synthetic-cli-password", StringComparison.Ordinal));
        Assert.False(error.ToString().Contains("synthetic-cli-password", StringComparison.Ordinal));
    }

    [Fact]
    public async Task VerifyCommandRequiresExplicitExpectedIdentityAndIndependentCertificatePin()
    {
        using var input = new StringReader("synthetic-cli-password\n");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await FixtureCommands.RunAsync(["verify", "--backup", "fixture.pvbak"], input, output, error);

        Assert.NotEqual(0, exitCode);
        Assert.Equal('s', (char)input.Read());
        Assert.False(output.ToString().Contains("synthetic-cli-password", StringComparison.Ordinal));
        Assert.False(error.ToString().Contains("synthetic-cli-password", StringComparison.Ordinal));
    }
}
