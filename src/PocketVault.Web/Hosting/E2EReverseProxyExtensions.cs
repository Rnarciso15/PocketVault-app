// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace PocketVault.Web.Hosting;

public static class E2EReverseProxyExtensions
{
    /// <summary>
    /// Aplica apenas o esquema encaminhado pelo Tailscale Serve em loopback e rejeita pedidos
    /// que não cheguem com o origin HTTPS público configurado para o deployment E2E.
    /// </summary>
    public static IApplicationBuilder UseE2EReverseProxy(this IApplicationBuilder app, Uri publicOrigin)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(publicOrigin);

        var forwardedOptions = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        forwardedOptions.KnownProxies.Clear();
        forwardedOptions.KnownIPNetworks.Clear();
        forwardedOptions.KnownProxies.Add(IPAddress.Loopback);

        app.UseForwardedHeaders(forwardedOptions);
        app.Use(async (context, next) =>
        {
            if (!string.Equals(context.Request.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) ||
                !string.Equals(context.Request.Host.Value, publicOrigin.Authority, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            await next(context);
        });
        return app;
    }
}
