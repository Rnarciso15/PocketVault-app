// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using PocketVault.Core.Accounts;

namespace PocketVault.Web.Application.Auth;

public sealed record DesktopAccountAuthorizationRequest(string ClientId, string RedirectUri, string State,
    string Challenge, Guid DeviceId, string DeviceName, string Scope = DesktopAccountProtocol.Scope);

public sealed record DesktopAccountDeviceSession(Guid AccountId, Guid DeviceId, string DeviceName,
    DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc, string Scope = DesktopAccountProtocol.Scope);

public sealed record DesktopAccountToken(string Value, DesktopAccountDeviceSession Session);

public sealed class DesktopAccountAuthService(IDesktopAccountAuthStore store)
{
    public async Task<string?> IssueCodeAsync(Guid accountId, string webSessionToken, DesktopAccountAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        if (accountId == Guid.Empty || string.IsNullOrWhiteSpace(webSessionToken) || webSessionToken.Length > 256
            || request.ClientId != DesktopAccountProtocol.ClientId
            || !DesktopAccountProtocol.IsValidRedirectUri(request.RedirectUri)
            || !DesktopAccountProtocol.IsValidScope(request.Scope)
            || !DesktopAccountProtocol.IsValidChallenge(request.Challenge)
            || request.State.Length is < 43 or > 128
            || request.State.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            || request.DeviceId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.DeviceName)
            || request.DeviceName.Length > DesktopAccountProtocol.MaximumDeviceNameLength
            || request.DeviceName.Any(char.IsControl)) return null;

        var raw = RandomNumberGenerator.GetBytes(32);
        var hash = SHA256.HashData(raw);
        try
        {
            if (!await store.IssueCodeAsync(accountId, webSessionToken, request, hash, DesktopAccountProtocol.AuthorizationCodeLifetime, cancellationToken).ConfigureAwait(false)) return null;
            return Encode(raw);
        }
        finally { CryptographicOperations.ZeroMemory(raw); CryptographicOperations.ZeroMemory(hash); }
    }

    public async Task<DesktopAccountToken?> ExchangeCodeAsync(string? code, string? clientId, string? redirectUri,
        string? state, string? verifier, Guid deviceId, CancellationToken cancellationToken, string? scope = null)
    {
        scope ??= DesktopAccountProtocol.Scope;
        if (code is not { Length: 43 } || code.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            || clientId != DesktopAccountProtocol.ClientId
            || redirectUri is null || !DesktopAccountProtocol.IsValidRedirectUri(redirectUri)
            || state is not { Length: >= 43 and <= 128 }
            || state.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            || deviceId == Guid.Empty || verifier is null || !DesktopAccountProtocol.IsValidScope(scope)) return null;

        string challenge;
        try { challenge = DesktopAccountProtocol.CreateChallenge(verifier); }
        catch (ArgumentException) { return null; }

        var codeBytes = Decode(code);
        if (codeBytes is null) return null;
        var codeHash = SHA256.HashData(codeBytes);
        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var tokenHash = SHA256.HashData(tokenBytes);
        try
        {
            var session = await store.ExchangeCodeAsync(codeHash, clientId, redirectUri, state, challenge,
                deviceId, tokenHash, DesktopAccountProtocol.DeviceTokenLifetime, cancellationToken, scope).ConfigureAwait(false);
            return session is null ? null : new DesktopAccountToken(Encode(tokenBytes), session);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(codeBytes);
            CryptographicOperations.ZeroMemory(codeHash);
            CryptographicOperations.ZeroMemory(tokenBytes);
            CryptographicOperations.ZeroMemory(tokenHash);
        }
    }

    public Task<DesktopAccountDeviceSession?> ResolveTokenAsync(string token, CancellationToken cancellationToken) =>
        store.ResolveTokenAsync(token, cancellationToken);

    public Task<bool> RevokeDeviceAsync(Guid accountId, Guid deviceId, CancellationToken cancellationToken) =>
        store.RevokeDeviceAsync(accountId, deviceId, cancellationToken);

    private static byte[]? Decode(string value)
    {
        try
        {
            var bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
            return bytes.Length == 32 && Encode(bytes) == value ? bytes : null;
        }
        catch (FormatException) { return null; }
    }

    private static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
