// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.IntegrationTests;

public sealed class SqlServerMigrationCredentialTests
{
    [Fact]
    public async Task Migration_command_does_not_fall_back_to_the_runtime_connection_string()
    {
        var webAssembly = typeof(Program).Assembly.Location;
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add(webAssembly);
        process.StartInfo.ArgumentList.Add("--migrate-schema");
        process.StartInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        process.StartInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        process.StartInfo.Environment.Remove("ConnectionStrings__PocketVaultAuthMigration");
        process.StartInfo.Environment["ConnectionStrings__PocketVaultAuth"] =
            "Server=127.0.0.1,1;Database=synthetic;User ID=synthetic;Password=synthetic;Encrypt=true;TrustServerCertificate=true;Connection Timeout=1";

        Assert.True(process.Start());
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        var output = (await stdout) + (await stderr);

        Assert.NotEqual(0, process.ExitCode);
        Assert.Contains("ligação SQL Server de migração explicitamente configurada é obrigatória", output,
            StringComparison.OrdinalIgnoreCase);
    }
}
