// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Hosting;
using PocketVault.Web.Infrastructure.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class DataProtectionRestartTests
{
    [Fact]
    public async Task Web_host_uses_a_stable_data_protection_application_name()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => IsolatedWebTestHost.Configure(builder));

        var options = factory.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value;

        Assert.Equal("PocketVault.Web", options.ApplicationDiscriminator);
    }

    [Fact]
    public void Cookie_and_totp_protected_values_survive_recreating_the_file_key_ring_provider()
    {
        var root = Directory.CreateTempSubdirectory("pocketvault-dpkeys-");
        var secret = RandomNumberGenerator.GetBytes(20);
        try
        {
            string protectedCookie;
            byte[] protectedTotp;
            using (var firstProcess = CreateProvider(root.FullName))
            {
                DataProtectionKeyRing.VerifyProvider(firstProcess.GetRequiredService<IDataProtectionProvider>());
                var cookie = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, "synthetic-account")], CookieAuthenticationDefaults.AuthenticationScheme)),
                    new AuthenticationProperties(), CookieAuthenticationDefaults.AuthenticationScheme);
                protectedCookie = firstProcess.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                    .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat.Protect(cookie);
                protectedTotp = CreateTotpProtector(firstProcess).Protect(secret);
            }

            using var restartedProcess = CreateProvider(root.FullName);
            DataProtectionKeyRing.VerifyProvider(restartedProcess.GetRequiredService<IDataProtectionProvider>());
            var cookieAfterRestart = restartedProcess.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat.Unprotect(protectedCookie);
            var secretAfterRestart = CreateTotpProtector(restartedProcess).Unprotect(protectedTotp);

            Assert.NotNull(cookieAfterRestart);
            Assert.Equal("synthetic-account", cookieAfterRestart.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
            Assert.Equal(secret, secretAfterRestart);
            Assert.NotEmpty(Directory.GetFiles(root.FullName, "*.xml"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            root.Delete(recursive: true);
        }
    }

    internal static ServiceProvider CreateProvider(string keyPath)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection()
            .SetApplicationName("PocketVault.Web")
            .PersistKeysToFileSystem(new DirectoryInfo(keyPath));
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ITotpSecretProtector CreateTotpProtector(IServiceProvider provider) =>
        new DataProtectionTotpSecretProtector(provider.GetRequiredService<IDataProtectionProvider>(), new NoLegacyProtector());

    private sealed class NoLegacyProtector : IAdminTotpSecretProtector
    {
        public byte[] Protect(ReadOnlySpan<byte> secret) => throw new NotSupportedException();
        public byte[]? Unprotect(byte[] protectedSecret) => null;
    }
}
