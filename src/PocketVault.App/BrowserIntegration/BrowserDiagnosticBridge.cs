// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Collections.Concurrent;

namespace PocketVault.App.BrowserIntegration;

/// <summary>Endpoint experimental de diagnóstico público, sem acesso ao cofre.</summary>
public sealed class BrowserDiagnosticBridge : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _connections = new(4, 4);
    private readonly IReadOnlyCollection<string> _ids;
    private readonly Task _loop;
    private readonly ConcurrentDictionary<Task, byte> _active = new();

    private BrowserDiagnosticBridge(int port, IReadOnlyCollection<string> ids)
    {
        _ids = ids.ToArray();
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _loop = Task.Run(ListenAsync);
    }

    public static BrowserDiagnosticBridge Start(int port, IReadOnlyCollection<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (port is < 1 or > 65535 || ids.Count == 0 || ids.Any(id => !BrowserExtensionOrigin.IsAllowed("chrome-extension://" + id, [id])))
            throw new ArgumentException("Configuração de diagnóstico inválida.");
        return new BrowserDiagnosticBridge(port, ids);
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync().WaitAsync(_stop.Token); }
            catch (Exception e) when (e is OperationCanceledException or HttpListenerException or ObjectDisposedException) { break; }
            if (!context.Request.IsWebSocketRequest || context.Request.Url?.AbsolutePath != "/" ||
                !BrowserExtensionOrigin.IsAllowed(context.Request.Headers["Origin"], _ids) || !_connections.Wait(0))
            {
                context.Response.StatusCode = 403;
                context.Response.Close();
                continue;
            }
            var task = HandleAsync(context);
            _active.TryAdd(task, 0);
            _ = task.ContinueWith(completed => _active.TryRemove(completed, out _), TaskScheduler.Default);
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
            var buffer = new byte[64];
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, timeout.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                    break;
                }
                if (result.MessageType != WebSocketMessageType.Text || !result.EndOfMessage) break;
                var response = Encoding.UTF8.GetString(buffer, 0, result.Count) switch
                {
                    "status" => "available",
                    "version" => "pocketvault-diagnostic/1",
                    "diagnostic" => "diagnostic-ok",
                    _ => null
                };
                if (response is null) break;
                await socket.SendAsync(Encoding.UTF8.GetBytes(response), WebSocketMessageType.Text, true, timeout.Token);
            }
        }
        catch (Exception e) when (e is WebSocketException or HttpListenerException or OperationCanceledException or ObjectDisposedException) { }
        finally { _connections.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Close();
        await _loop.ConfigureAwait(false);
        await Task.WhenAll(_active.Keys).ConfigureAwait(false);
        _connections.Dispose();
        _stop.Dispose();
    }
}
