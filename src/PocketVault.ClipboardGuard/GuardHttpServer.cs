// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Text;

namespace PocketVault.ClipboardGuard;

/// <summary>
/// Loopback-only bridge between the Web vault page and the local clipboard-history cleaner. The
/// listener prefix uses "localhost", never a wildcard, so only this machine can ever connect — and
/// the Origin allowlist on top of that stops any *other* site open in the same browser from
/// reaching it too. It never receives or returns the copied value itself: the newest
/// clipboard-history entry is assumed to be the one the page just copied, so no secret ever
/// crosses this channel, only a "clear the last thing" instruction.
/// </summary>
public sealed class GuardHttpServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly IClipboardHistoryCleaner _cleaner;
    private readonly HashSet<string> _allowedOrigins;
    private readonly CancellationTokenSource _cts = new();

    public GuardHttpServer(int port, IEnumerable<string> allowedOrigins, IClipboardHistoryCleaner cleaner)
    {
        _cleaner = cleaner;
        _allowedOrigins = new HashSet<string>(allowedOrigins, StringComparer.OrdinalIgnoreCase);
        _listener.Prefixes.Add($"http://localhost:{port}/");
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                continue; // One bad accept must not take the whole listener down.
            }

            _ = HandleAsync(context);
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            var origin = context.Request.Headers["Origin"];
            var allowed = origin is not null && _allowedOrigins.Contains(origin);
            if (allowed) ApplyCors(context, origin!);

            if (context.Request.HttpMethod == "OPTIONS")
            {
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                context.Response.Close();
                return;
            }

            if (!allowed)
            {
                await WriteAsync(context, HttpStatusCode.Forbidden, "origin not allowed");
                return;
            }

            switch (context.Request.Url?.AbsolutePath)
            {
                case "/health":
                    await WriteAsync(context, HttpStatusCode.OK, "PocketVault ClipboardGuard");
                    return;
                case "/clear-recent-clipboard-history" when context.Request.HttpMethod == "POST":
                    await HandleClearAsync(context);
                    return;
                default:
                    await WriteAsync(context, HttpStatusCode.NotFound, string.Empty);
                    return;
            }
        }
        catch (Exception)
        {
            // Never leak exception detail to a network caller.
            try { context.Response.StatusCode = (int)HttpStatusCode.InternalServerError; context.Response.Close(); } catch { /* connection already gone */ }
        }
    }

    private async Task HandleClearAsync(HttpListenerContext context)
    {
        var result = await _cleaner.TryClearMostRecentEntryAsync();
        switch (result)
        {
            case ClipboardHistoryClearResult.Cleared:
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                context.Response.Close();
                return;
            case ClipboardHistoryClearResult.HistoryDisabled:
                await WriteAsync(context, HttpStatusCode.OK, "clipboard history is off");
                return;
            case ClipboardHistoryClearResult.NoItems:
            case ClipboardHistoryClearResult.Failed:
            default:
                await WriteAsync(context, HttpStatusCode.InternalServerError, string.Empty);
                return;
        }
    }

    private static void ApplyCors(HttpListenerContext context, string origin)
    {
        context.Response.Headers["Access-Control-Allow-Origin"] = origin;
        context.Response.Headers["Access-Control-Allow-Methods"] = "POST, GET, OPTIONS";
        context.Response.Headers["Vary"] = "Origin";
    }

    private static async Task WriteAsync(HttpListenerContext context, HttpStatusCode status, string body)
    {
        context.Response.StatusCode = (int)status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(body);
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { /* already stopped */ }
        try { _listener.Close(); } catch { /* already closed */ }
        _cts.Dispose();
    }
}
