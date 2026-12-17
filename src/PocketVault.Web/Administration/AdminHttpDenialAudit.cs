// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Administration;

namespace PocketVault.Web.Administration;

internal static class AdminHttpDenialAudit
{
    private static readonly object AttemptKey = new();

    internal static async Task RecordAsync(HttpContext context, AdminHttpDenialEvent eventType, Guid? administratorId = null)
    {
        var eventName = eventType.ToPersistedName();
        Guid correlation;
        lock (context.Items)
        {
            if (context.Items.ContainsKey(AttemptKey)) return;
            correlation = Guid.NewGuid();
            // Reservar antes do await: uma escrita falhada ou pendente nunca permite uma segunda tentativa.
            context.Items[AttemptKey] = correlation;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await context.RequestServices.GetRequiredService<IAdminIdentityStore>()
                .RecordHttpDenialAsync(administratorId, eventType, correlation, timeout.Token);
        }
        catch (Exception)
        {
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("PocketVault.AdminHttp")
                .LogWarning(new EventId(4402, "AdminDenialAuditUnavailable"),
                    "Administrative denial {Event} for {Administrator}; correlation {Correlation}", eventName, administratorId, correlation);
        }
    }
}
