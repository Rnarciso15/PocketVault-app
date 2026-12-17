// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Administration;

public enum AdminHttpDenialEvent
{
    HttpsRejected,
    CustomerCredentialsRejected,
    PayloadTooLarge,
    MalformedRequest,
    AuthenticationRequired,
    PermissionDenied,
    RecentMfaRequired,
    CsrfRejected,
    RateLimited
}

public static class AdminHttpDenialEventNames
{
    public static string ToPersistedName(this AdminHttpDenialEvent eventType) => eventType switch
    {
        AdminHttpDenialEvent.HttpsRejected => "https_rejected",
        AdminHttpDenialEvent.CustomerCredentialsRejected => "customer_credentials_rejected",
        AdminHttpDenialEvent.PayloadTooLarge => "payload_too_large",
        AdminHttpDenialEvent.MalformedRequest => "malformed_request",
        AdminHttpDenialEvent.AuthenticationRequired => "authentication_required",
        AdminHttpDenialEvent.PermissionDenied => "permission_denied",
        AdminHttpDenialEvent.RecentMfaRequired => "recent_mfa_required",
        AdminHttpDenialEvent.CsrfRejected => "csrf_rejected",
        AdminHttpDenialEvent.RateLimited => "rate_limited",
        _ => throw new ArgumentOutOfRangeException(nameof(eventType))
    };
}
