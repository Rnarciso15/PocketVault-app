// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Extensions.Logging;

namespace PocketVault.Web.Application.Auth;

/// <summary>Allow-listed account sign-in outcomes (security invariant 11): a fixed event id and the exception type, never its message or any credential.</summary>
/// <remarks>
/// The ids 4101 and 4102 belonged to the passkey ceremonies, which ADR-0033 removed. They are not reused, so an
/// old log line never means something different from what it said.
/// </remarks>
internal static partial class AuthEvents
{
    // The kind of failure names what went wrong (a wrong code, a repeated one, a locked account) and
    // never the code, the secret or the request.
    [LoggerMessage(EventId = 4103, EventName = "TotpRejected", Level = LogLevel.Warning,
        Message = "A TOTP code was rejected ({FailureType}).")]
    public static partial void TotpRejected(ILogger logger, string failureType);

    [LoggerMessage(EventId = 4104, EventName = "TotpAccountLocked", Level = LogLevel.Warning,
        Message = "The account was locked after repeated wrong TOTP codes.")]
    public static partial void TotpLocked(ILogger logger);

    [LoggerMessage(EventId = 4105, EventName = "TotpEnrolled", Level = LogLevel.Information,
        Message = "An authenticator was registered for the account.")]
    public static partial void TotpEnrolled(ILogger logger);

    [LoggerMessage(EventId = 4531, EventName = "AccountDeleted", Level = LogLevel.Information,
        Message = "An account was deleted.")]
    public static partial void AccountDeleted(ILogger logger);
}
