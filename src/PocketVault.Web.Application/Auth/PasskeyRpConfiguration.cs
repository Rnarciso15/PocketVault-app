// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

using System.Net;

public sealed record PasskeyRpConfiguration(string? RpId, string? AllowedOrigin)
{
    public bool IsValid
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RpId) || string.IsNullOrWhiteSpace(AllowedOrigin) ||
                !Uri.TryCreate(AllowedOrigin, UriKind.Absolute, out var origin) || origin.UserInfo.Length != 0 ||
                Uri.CheckHostName(RpId) != UriHostNameType.Dns || IPAddress.TryParse(RpId, out _) ||
                origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0 ||
                !string.Equals(AllowedOrigin, origin.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal) ||
                !string.Equals(origin.Host, RpId, StringComparison.OrdinalIgnoreCase) &&
                !origin.Host.EndsWith("." + RpId, StringComparison.OrdinalIgnoreCase)) return false;
            return origin.Scheme == Uri.UriSchemeHttps ||
                origin.Scheme == Uri.UriSchemeHttp && string.Equals(origin.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        }
    }
}
