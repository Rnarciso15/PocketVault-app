// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Auth;

/// <summary>Os nomes que o middleware de sessão e as rotas partilham. Um só sítio, para não divergirem.</summary>
internal static class WebAuthKeys
{
    /// <summary>O cookie de sessão. O prefixo `__Host-` obriga a Secure, Path=/ e nenhum Domain.</summary>
    public const string SessionCookie = "__Host-PocketVault-Session";

    /// <summary>A chave em <c>HttpContext.Items</c> com a conta autenticada, posta pelo middleware de sessão.</summary>
    public const string AuthenticatedAccountId = "PocketVault.AuthenticatedAccountId";
    public const string SessionCreatedUtc = "PocketVault.SessionCreatedUtc";
    public const string CloudQuotaBytes = "PocketVault.CloudQuotaBytes";

    public const string AuthenticationScheme = "PocketVault.AuthenticationScheme";
    public const string AuthenticatedVaultId = "PocketVault.AuthenticatedVaultId";
    public const string ValidatedExtensionAccountId = "PocketVault.ValidatedExtensionAccountId";
    public const string ValidatedExtensionEntryWriter = "PocketVault.ValidatedExtensionEntryWriter";
    public const string AuthenticatedAccountDeviceId = "PocketVault.AuthenticatedAccountDeviceId";
    public const string AuthenticatedAccountDeviceSession = "PocketVault.AuthenticatedAccountDeviceSession";

    public static bool IsWebCookie(HttpContext context) =>
        context.Items[AuthenticationScheme] is AccountAuthenticationScheme.WebCookie;

    public static bool IsDesktopBearer(HttpContext context) =>
        context.Items[AuthenticationScheme] is AccountAuthenticationScheme.DesktopBearer;

    public static bool IsDesktopAccountBearer(HttpContext context) =>
        context.Items[AuthenticationScheme] is AccountAuthenticationScheme.DesktopAccountBearer;

    public static bool TryGetAccountForVault(HttpContext context, Guid vaultId, out Guid accountId)
    {
        accountId = default;
        if (context.Items[AuthenticatedAccountId] is not Guid account) return false;
        if (IsDesktopBearer(context)
            && (context.Items[AuthenticatedVaultId] is not Guid boundVault || boundVault != vaultId))
            return false;
        accountId = account;
        return true;
    }

    public static CookieOptions SessionCookieOptions(DateTimeOffset? expires = null) =>
        new() { Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = expires };
}

internal enum AccountAuthenticationScheme
{
    WebCookie = 1,
    DesktopBearer = 2,
    DesktopAccountBearer = 3
}
