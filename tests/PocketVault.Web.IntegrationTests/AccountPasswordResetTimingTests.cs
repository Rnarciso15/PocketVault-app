// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Email;
using PocketVault.Web.Infrastructure.SqlServer;
using Xunit.Abstractions;

namespace PocketVault.Web.IntegrationTests;

public sealed class AccountPasswordResetTimingTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int SamplesPerBranch = 120;
    private const int WarmupPerBranch = 10;
    private readonly SqlServerDisposableFixture _fixture = new();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await new SqlServerAuthSchemaMigrator(new SqlServerConnectionProvider(_fixture.ConnectionString)).MigrateAsync();
        await SeedAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    [Trait("Category", "TimingAudit")]
    public async Task Password_reset_request_distributions_are_recorded_for_synthetic_addresses()
    {
        var outbox = new SqlServerEmailOutbox(_fixture.ConnectionString, new EphemeralDataProtectionProvider());
        var store = new SqlServerAuthStore(_fixture.ConnectionString, outbox);
        var service = new AccountEmailService(store, store, outbox, new PasswordHasher<AccountIdentity>(),
            "https://pocketvault.pt", logger: NullLogger<AccountEmailService>.Instance);
        foreach (var index in Enumerable.Range(0, WarmupPerBranch))
        {
            await service.RequestPasswordResetAsync(Email("eligible", index), CancellationToken.None);
            await service.RequestPasswordResetAsync(Email("unproven", index), CancellationToken.None);
            await service.RequestPasswordResetAsync(Email("missing", index), CancellationToken.None);
        }
        var samples = new List<(string Group, string Email)>();
        for (var index = 0; index < SamplesPerBranch; index++)
        {
            samples.Add(("eligible", Email("eligible", index + WarmupPerBranch)));
            samples.Add(("no-current-proof", Email("unproven", index + WarmupPerBranch)));
            samples.Add(("missing", Email("missing", index + WarmupPerBranch)));
        }
        Shuffle(samples);

        var results = new List<(string Group, double Microseconds)>(samples.Count);
        foreach (var sample in samples)
        {
            var started = Stopwatch.GetTimestamp();
            await service.RequestPasswordResetAsync(sample.Email, CancellationToken.None);
            results.Add((sample.Group, Stopwatch.GetElapsedTime(started).TotalMicroseconds));
        }

        var directory = Path.Combine(Path.GetTempPath(), "PocketVaultPasswordResetTiming", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var csvPath = Path.Combine(directory, "samples.csv");
        await File.WriteAllLinesAsync(csvPath, new[] { "branch,microseconds" }
            .Concat(results.Select(item => $"{item.Group},{item.Microseconds:F2}")));

        foreach (var group in new[] { "eligible", "no-current-proof", "missing" })
        {
            var values = results.Where(item => item.Group == group).Select(item => item.Microseconds).Order().ToArray();
            Assert.Equal(SamplesPerBranch, values.Length);
            output.WriteLine($"{group}: n={values.Length}, median={Percentile(values, .50):F2} µs, P95={Percentile(values, .95):F2} µs, min={values[0]:F2} µs, max={values[^1]:F2} µs");
        }
        await using (var connection = await SqlServerTestConnection.OpenAsync(_fixture))
        await using (var count = connection.CreateCommand())
        {
            count.CommandText = "SELECT COUNT(*) FROM dbo.transactional_email_outbox WHERE state='pending';";
            Assert.Equal(3 * (SamplesPerBranch + WarmupPerBranch), Convert.ToInt32(await count.ExecuteScalarAsync()));
        }
        output.WriteLine($"Anonymized synthetic sample file: {csvPath}");
    }

    private async Task SeedAsync()
    {
        var rows = Enumerable.Range(0, SamplesPerBranch + WarmupPerBranch).SelectMany(index => new[]
        {
            new TimingAccount(Guid.NewGuid(), Email("eligible", index), true),
            new TimingAccount(Guid.NewGuid(), Email("unproven", index), false)
        }).ToArray();
        var json = JsonSerializer.Serialize(rows);
        await using var connection = await SqlServerTestConnection.OpenAsync(_fixture);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.accounts(account_id,display_name,status,email_normalized,password_hash,email_verified)
            SELECT account_id,N'Synthetic reset timing account',1,email_normalized,N'SyntheticPasswordHashForTiming',1
            FROM OPENJSON(@rows) WITH(account_id uniqueidentifier '$.AccountId',email_normalized nvarchar(320) '$.EmailNormalized');
            INSERT INTO dbo.account_email_proofs(account_id,email_normalized,verification_event_id,method,confirmed_utc)
            SELECT account_id,email_normalized,NEWID(),'verify',SYSUTCDATETIME()
            FROM OPENJSON(@rows) WITH(account_id uniqueidentifier '$.AccountId',email_normalized nvarchar(320) '$.EmailNormalized',has_proof bit '$.HasProof')
            WHERE has_proof=1;
            """;
        command.Parameters.Add("@rows", System.Data.SqlDbType.NVarChar, -1).Value = json;
        await command.ExecuteNonQueryAsync();
    }

    private static string Email(string prefix, int index) => $"{prefix}-{index:D3}@timing.example.invalid".ToUpperInvariant();

    private static double Percentile(double[] sorted, double percentile) => sorted[(int)Math.Ceiling(percentile * sorted.Length) - 1];

    private static void Shuffle<T>(IList<T> items)
    {
        for (var index = items.Count - 1; index > 0; index--)
        {
            var swap = RandomNumberGenerator.GetInt32(index + 1);
            (items[index], items[swap]) = (items[swap], items[index]);
        }
    }

    private sealed record TimingAccount(Guid AccountId, string EmailNormalized, bool HasProof);
}
