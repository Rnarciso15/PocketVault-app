// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;
using System.Net.Sockets;

namespace PocketVault.Web.Auth;

/// <summary>
/// Chave de «origem» usada pelos limites de pedidos. Só confia em <c>Connection.RemoteIpAddress</c>: cabeçalhos
/// <c>X-Forwarded-*</c> chegam aqui apenas se <see cref="Hosting.ForwardedHeadersConfiguration"/> os tiver aplicado, o que
/// exige proxies configurados explicitamente.
/// </summary>
internal static class ClientOrigin
{
    public static string Key(HttpContext context) => Key(context.Connection.RemoteIpAddress);

    /// <summary>
    /// IPv4 pelo endereço; IPv6 pelo prefixo /64, a menor atribuição normal a um cliente: sem isto um único cliente com
    /// milhões de endereços IPv6 teria um balde novo por pedido. Sem endereço (não esperado em IIS in-process) partilha
    /// um balde «unknown», o comportamento anterior.
    /// </summary>
    public static string Key(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        Span<byte> bytes = stackalloc byte[16];
        return address.TryWriteBytes(bytes, out _) ? "v6:" + Convert.ToHexString(bytes[..8]) : "unknown";
    }
}
