// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Core.Accounts;

public static class DesktopAccountProtocol
{
    public const string ClientId = "pocketvault-desktop-public";
    public const string Scope = "account.profile account.device";
    public const string ProfilePhotoWriteScope = Scope + " account.profile.photo.write";

    /// <summary>Âmbito opcional da partilha direta entre contas (ADR-0100): só estas rotas o aceitam, e um token sem ele recebe 403.</summary>
    public const string SharingScope = Scope + " account.sharing";

    /// <summary>Fotografia e partilha na mesma autorização.</summary>
    public const string ProfilePhotoAndSharingScope = ProfilePhotoWriteScope + " account.sharing";

    public static bool IsValidScope(string? scope) => scope is Scope or ProfilePhotoWriteScope or SharingScope or ProfilePhotoAndSharingScope;

    /// <summary>Se o âmbito concedido inclui a escrita da fotografia de perfil.</summary>
    public static bool AllowsProfilePhotoWrite(string? scope) => scope is ProfilePhotoWriteScope or ProfilePhotoAndSharingScope;

    /// <summary>Se o âmbito concedido inclui a partilha direta entre contas.</summary>
    public static bool AllowsSharing(string? scope) => scope is SharingScope or ProfilePhotoAndSharingScope;
    public const string CallbackPath = "/oauth/callback";
    public static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan DeviceTokenLifetime = TimeSpan.FromDays(30);
    public const int MaximumDeviceNameLength = 128;

    public static bool IsValidRedirectUri(string? value)
    {
        if (value is null || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp || uri.UserInfo.Length != 0 || uri.Query.Length != 0
            || uri.Fragment.Length != 0 || uri.AbsolutePath != CallbackPath || uri.Port is < 1 or > 65535)
            return false;
        var host = uri.Host.Trim('[', ']');
        if (!IPAddress.TryParse(host, out var address)
            || !(address.Equals(IPAddress.Loopback) || address.Equals(IPAddress.IPv6Loopback))) return false;
        var canonicalHost = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{address}]" : address.ToString();
        return string.Equals(value, $"http://{canonicalHost}:{uri.Port}{CallbackPath}", StringComparison.Ordinal);
    }

    public static bool IsValidChallenge(string? value)
    {
        if (value is not { Length: 43 } || value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))) return false;
        try
        {
            var bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
            return bytes.Length == 32 && Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') == value;
        }
        catch (FormatException) { return false; }
    }

    public static string CreateChallenge(string verifier)
    {
        if (verifier.Length is < 43 or > 128 || verifier.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~')))
            throw new ArgumentException("Invalid PKCE verifier.", nameof(verifier));
        var digest = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        try { return Convert.ToBase64String(digest).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }
}
