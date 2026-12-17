// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PocketVault.Core.Cryptography;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Infrastructure.SqlServer;

namespace PocketVault.Web.IntegrationTests;

public sealed class CloudHomologationKestrelFixture : IAsyncDisposable
{
    private readonly SqlServerDisposableFixture _sql = new();
    public IServiceProvider Services => (_factory ?? throw new InvalidOperationException("The fixture has not been initialized.")).Services;
    public string ConnectionString => _sql.ConnectionString;
    private readonly string _documentsPath = Path.Combine(Path.GetTempPath(), "PocketVaultCloudHomologation", Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? _factory;
    private X509Certificate2? _certificate;
    private CustomerAccountPair? _accounts;
    private string? _sessionToken;

    public Uri HttpsAddress { get; private set; } = null!;
    public Guid AccountId => _accounts?.AccountA ?? throw new InvalidOperationException("The fixture has not been initialized.");
    public Guid VaultId => _accounts?.VaultA ?? throw new InvalidOperationException("The fixture has not been initialized.");
    public string TotpSecretForSyntheticAccount { get; private set; } = string.Empty;
    /// <summary>Credenciais sintéticas da conta semeada (password usada só pelo fluxo Web; o Desktop liga-se por token de dispositivo).</summary>
    public const string SyntheticEmail = "account-a@example.invalid";
    public const string SyntheticPassword = "Synthetic homologation password 2026!";
    public Guid OtherAccountId => _accounts?.AccountB ?? throw new InvalidOperationException("The fixture has not been initialized.");
    public Guid OtherVaultId => _accounts?.VaultB ?? throw new InvalidOperationException("The fixture has not been initialized.");
    public string DatabaseName => _sql.DatabaseName;
    public bool UsesSyntheticEntitlement => (_factory?.Services ?? throw new InvalidOperationException("The fixture has not been initialized."))
        .GetRequiredService<ICloudEntitlementSource>() is SyntheticActiveCloudEntitlementSource;
    public ICloudEntitlementSource EntitlementSource => (_factory?.Services ?? throw new InvalidOperationException("The fixture has not been initialized."))
        .GetRequiredService<ICloudEntitlementSource>();

    public HttpClient CreateHttpClient() => new() { BaseAddress = HttpsAddress };

    /// <summary>Token da sessão Web sintética da conta A (para pedidos com cookie).</summary>
    public string SessionToken => _sessionToken ?? throw new InvalidOperationException("The fixture session has not been created.");

    /// <summary>Cliente HTTP com contentor de cookies, para o fluxo de cookie de sessão e anti-forgery do browser.</summary>
    public HttpClient CreateCookieHttpClient(out System.Net.CookieContainer cookies)
    {
        cookies = new System.Net.CookieContainer();
        return new HttpClient(new HttpClientHandler { CookieContainer = cookies, UseCookies = true }) { BaseAddress = HttpsAddress };
    }

    public async Task InitializeAsync()
    {
        await _sql.InitializeAsync();
        _accounts = await CustomerAccountTestData.SeedAsync(_sql);
        var secret = RandomNumberGenerator.GetBytes(20);
        TotpSecretForSyntheticAccount = Base32.Encode(secret);
        Directory.CreateDirectory(Path.GetDirectoryName(_documentsPath)!);
        Directory.CreateDirectory(_documentsPath);
        if (new DirectoryInfo(_documentsPath).LinkTarget is not null)
            throw new InvalidOperationException("The homologation content directory cannot be a reparse point.");

        _certificate = FindTrustedLocalhostCertificate();
        try
        {
            _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                {
                    IsolatedWebTestHost.Configure(builder);
                    builder.UseSetting("PocketVault:WebAuthn:InitialVaultId", VaultId.ToString("D"));
                    builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:PocketVaultAuth"] = _sql.ConnectionString,
                        ["PocketVault:WebAuthn:InitialVaultId"] = VaultId.ToString("D"),
                        ["Vault:WritesEnabled"] = "true",
                        ["Vault:DocumentsPath"] = _documentsPath,
                        ["Vault:ReplicaSource"] = "Store"
                    }));
                    builder.ConfigureTestServices(services =>
                    {
                        // O registo Desktop prova a conta por email + password: precisa da loja de identidade real (não do stub isolado).
                        services.RemoveAll<PocketVault.Web.Application.Auth.IAccountIdentityStore>();
                        services.AddSingleton<PocketVault.Web.Application.Auth.IAccountIdentityStore>(new SqlServerAuthStore(_sql.ConnectionString));
                        services.RemoveAll<SqlServerConnectionProvider>();
                        services.AddSingleton(new SqlServerConnectionProvider(_sql.ConnectionString));
                    });
                });
            _factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(_certificate)));
            _factory.StartServer();

            var address = _factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses
                .Select(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null)
                .SingleOrDefault(uri => uri is not null && uri.Scheme == Uri.UriSchemeHttps);
            if (address is null || !IPAddress.TryParse(address.Host, out var host) || !IPAddress.IsLoopback(host))
                throw new InvalidOperationException("The homologation host did not expose a loopback HTTPS listener.");
            HttpsAddress = address;

            var protector = _factory.Services.GetRequiredService<ITotpSecretProtector>();
            var protectedSecret = protector.Protect(secret);
            try
            {
                await using var connection = await SqlServerTestConnection.OpenAsync(_sql);
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE totp_credentials SET secret_protected=@secret WHERE account_id=@account; UPDATE accounts SET password_hash=@hash WHERE account_id=@account;";
                command.Parameters.Add("@hash", System.Data.SqlDbType.NVarChar, 512).Value =
                    new Microsoft.AspNetCore.Identity.PasswordHasher<PocketVault.Web.Application.Auth.AccountIdentity>()
                        .HashPassword(new PocketVault.Web.Application.Auth.AccountIdentity(AccountId, null, null, false), SyntheticPassword);
                command.Parameters.Add("@secret", System.Data.SqlDbType.VarBinary, 256).Value = protectedSecret;
                command.Parameters.Add("@account", System.Data.SqlDbType.UniqueIdentifier).Value = AccountId;
                if (await command.ExecuteNonQueryAsync() != 2)
                    throw new InvalidOperationException("The synthetic TOTP account was not seeded.");
            }
            finally { CryptographicOperations.ZeroMemory(protectedSecret); }

            _sessionToken = (await new SqlServerAuthStore(_sql.ConnectionString).CreateSessionAsync(AccountId, CancellationToken.None))?.Token
                ?? throw new InvalidOperationException("The synthetic account session could not be created.");
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    /// <summary>Código TOTP válido da conta semeada; <paramref name="stepOffset"/> usa um passo vizinho (janela de ±1 do servidor).</summary>
    public string TotpCode(int stepOffset = 0)
    {
        Assert.True(Base32.TryDecode(TotpSecretForSyntheticAccount, out var secret));
        try { return Totp.Compute(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + stepOffset * 30L); }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    /// <summary>
    /// Emite um token de dispositivo (ligação da conta do Desktop) pelo fluxo real: código de autorização com sessão Web
    /// viva e troca PKCE, exatamente como o browser e o Desktop o fazem.
    /// </summary>
    public async Task<(string Token, Guid DeviceId)> IssueDeviceTokenAsync(Guid? accountId = null,
        string scope = PocketVault.Core.Accounts.DesktopAccountProtocol.Scope)
    {
        var account = accountId ?? AccountId;
        var store = new SqlServerAuthStore(_sql.ConnectionString);
        var web = account == AccountId && _sessionToken is not null ? _sessionToken
            : (await store.CreateSessionAsync(account, CancellationToken.None))?.Token
                ?? throw new InvalidOperationException("The synthetic web session could not be created.");
        var service = _factory!.Services.GetRequiredService<DesktopAccountAuthService>();
        var deviceId = Guid.NewGuid();
        var state = new string('s', 43);
        var verifier = new string('v', 64);
        var redirect = "http://127.0.0.1:49152/oauth/callback";
        var request = new DesktopAccountAuthorizationRequest(PocketVault.Core.Accounts.DesktopAccountProtocol.ClientId, redirect, state,
            PocketVault.Core.Accounts.DesktopAccountProtocol.CreateChallenge(verifier), deviceId, "Synthetic Desktop", scope);
        var code = await service.IssueCodeAsync(account, web, request, CancellationToken.None)
            ?? throw new InvalidOperationException("The synthetic device authorization code was not issued.");
        var token = await service.ExchangeCodeAsync(code, request.ClientId, redirect, state, verifier, deviceId, CancellationToken.None, scope)
            ?? throw new InvalidOperationException("The synthetic device token was not issued.");
        return (token.Value, deviceId);
    }

    public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId) =>
        _factory!.Services.GetRequiredService<DesktopAccountAuthService>().RevokeDeviceAsync(accountId, deviceId, CancellationToken.None);

    public async Task<(int Failed, long LastStep)> ReadTotpCounterAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_sql);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT failed_attempts, last_step FROM totp_credentials WHERE account_id=@a;";
        command.Parameters.Add("@a", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt32(0), reader.GetInt64(1));
    }

    public async Task<(Guid AccountId, Guid VaultId, Guid? AccountDeviceId, bool Revoked)?> ReadDesktopClientAsync(Guid clientId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_sql);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT account_id, vault_id, account_device_id, revoked_utc FROM desktop_clients WHERE client_id=@c;";
        command.Parameters.Add("@c", System.Data.SqlDbType.UniqueIdentifier).Value = clientId;
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return (reader.GetGuid(0), reader.GetGuid(1), reader.IsDBNull(2) ? null : reader.GetGuid(2), !reader.IsDBNull(3));
    }

    /// <summary>Clientes Desktop criados depois do arranque da fixture (os semeados com a conta não contam).</summary>
    public async Task<int> CountDesktopClientsAsync()
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_sql);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM desktop_clients WHERE display_name NOT IN (N'Synthetic Desktop A', N'Synthetic Desktop B');";
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task RemoveEmailProofAsync(Guid accountId)
    {
        await using var connection = await SqlServerTestConnection.OpenAsync(_sql);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM account_email_proofs WHERE account_id=@a;";
        command.Parameters.Add("@a", System.Data.SqlDbType.UniqueIdentifier).Value = accountId;
        await command.ExecuteNonQueryAsync();
    }

    public Task RevokeSessionAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_sessionToken))
            throw new InvalidOperationException("The fixture session has not been created.");
        return new SqlServerAuthStore(_sql.ConnectionString).RevokeSessionAsync(_sessionToken, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        return DisposeCoreAsync();
    }

    private async ValueTask DisposeCoreAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
            _factory = null;
        }
        _certificate?.Dispose();
        _certificate = null;
        await _sql.DisposeAsync();
        var expectedParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "PocketVaultCloudHomologation"));
        if (Directory.Exists(_documentsPath)
            && string.Equals(Path.GetFullPath(Path.GetDirectoryName(_documentsPath)!), expectedParent, StringComparison.OrdinalIgnoreCase)
            && new DirectoryInfo(_documentsPath).LinkTarget is null)
            Directory.Delete(_documentsPath, recursive: true);
    }

    private static X509Certificate2 FindTrustedLocalhostCertificate()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificate = store.Certificates
            .OfType<X509Certificate2>()
            .Where(value => value.HasPrivateKey && value.NotBefore <= DateTime.UtcNow && value.NotAfter > DateTime.UtcNow)
            .Where(value => value.GetNameInfo(X509NameType.DnsName, forIssuer: false) == "localhost")
            .OrderByDescending(value => value.NotAfter)
            .FirstOrDefault();
        return certificate is null
            ? throw new InvalidOperationException("A trusted, private-key localhost test certificate is required.")
            : new X509Certificate2(certificate);
    }
}
