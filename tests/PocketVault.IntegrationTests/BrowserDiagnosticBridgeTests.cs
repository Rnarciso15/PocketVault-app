// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.WebSockets;
using System.Text;
using PocketVault.App.BrowserIntegration;

namespace PocketVault.IntegrationTests;

public sealed class BrowserDiagnosticBridgeTests
{
    private const string Id = "abcdefghijklmnopabcdefghijklmnop";

    [Fact]
    public async Task RealWebSocketAcceptsOnlyFixedDiagnosticsAndCanReconnect()
    {
        await using var server = BrowserDiagnosticBridge.Start(39874, [Id]);
        for (var i = 0; i < 2; i++)
        {
            using var client = new ClientWebSocket();
            client.Options.SetRequestHeader("Origin", "chrome-extension://" + Id);
            await client.ConnectAsync(new Uri("ws://127.0.0.1:39874/"), CancellationToken.None);
            await client.SendAsync("version"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
            var buffer = new byte[64];
            var result = await client.ReceiveAsync(buffer, CancellationToken.None);
            Assert.Equal("pocketvault-diagnostic/1", Encoding.UTF8.GetString(buffer, 0, result.Count));
            await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        }
    }

    [Fact]
    public async Task RealWebSocketRejectsUnlistedOrigin()
    {
        await using var server = BrowserDiagnosticBridge.Start(39874, [Id]);
        using var client = new ClientWebSocket();
        client.Options.SetRequestHeader("Origin", "https://example.invalid");
        await Assert.ThrowsAsync<WebSocketException>(() => client.ConnectAsync(new Uri("ws://127.0.0.1:39874/"), CancellationToken.None));
    }
}
