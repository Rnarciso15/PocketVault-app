// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PocketVault.Web.Application.Auth;
using PocketVault.Web.Infrastructure.Auth;

if (args.Length != 5 || args[0] is not ("protect" or "unprotect")
    || args[1] is not ("cookie" or "totp" or "outbox")) return 2;

try
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddDataProtection()
        .SetApplicationName("PocketVault.Web")
        .PersistKeysToFileSystem(new DirectoryInfo(args[2]));
    if (args[1] == "cookie")
    {
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
    }

    using var provider = services.BuildServiceProvider();
    var dataProtection = provider.GetRequiredService<IDataProtectionProvider>();
    var input = File.ReadAllBytes(args[3]);
    byte[]? output = null;
    try
    {
        output = args[1] switch
        {
            "cookie" => TransformCookie(provider, args[0], input),
            "totp" => TransformTotp(dataProtection, args[0], input),
            "outbox" => TransformOutbox(dataProtection, args[0], input),
            _ => throw new InvalidOperationException()
        };
        File.WriteAllBytes(args[4], output);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(input);
        if (output is not null) CryptographicOperations.ZeroMemory(output);
    }

    return 0;
}
catch
{
    return 1;
}

static byte[] TransformCookie(IServiceProvider provider, string operation, byte[] input)
{
    var format = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
        .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;
    if (operation == "protect")
    {
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "synthetic-account")], scheme)), new AuthenticationProperties(), scheme);
        return Encoding.UTF8.GetBytes(format.Protect(ticket));
    }

    var restored = format.Unprotect(Encoding.UTF8.GetString(input));
    return Encoding.UTF8.GetBytes(restored?.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? throw new CryptographicException());
}

static byte[] TransformTotp(IDataProtectionProvider provider, string operation, byte[] input)
{
    var protector = new DataProtectionTotpSecretProtector(provider, new NoLegacyProtector());
    return operation == "protect"
        ? protector.Protect(input)
        : protector.Unprotect(input) ?? throw new CryptographicException();
}

static byte[] TransformOutbox(IDataProtectionProvider provider, string operation, byte[] input)
{
    var protector = provider.CreateProtector("PocketVault.Web/TransactionalEmail/v1");
    return operation == "protect" ? protector.Protect(input) : protector.Unprotect(input);
}

sealed class NoLegacyProtector : IAdminTotpSecretProtector
{
    public byte[] Protect(ReadOnlySpan<byte> secret) => throw new NotSupportedException();

    public byte[]? Unprotect(byte[] protectedSecret) => null;
}
