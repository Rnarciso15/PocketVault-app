// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net;

namespace PocketVault.Web.Auth;

/// <summary>
/// Moldura das páginas de autorização (Desktop e extensão): marca, cartão e estilos do design system, só com folhas da
/// própria origem, sem scripts nem estilos embutidos. O <paramref name="body"/> já vem codificado por quem o constrói.
/// </summary>
internal static class ConnectPage
{
    public static string Render(string title, string body) =>
        "<!doctype html><html lang=\"pt-PT\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
        + "<meta name=\"theme-color\" content=\"#141518\"><title>" + WebUtility.HtmlEncode(title) + " — PocketVault</title>"
        + "<link rel=\"icon\" type=\"image/png\" href=\"/favicon.png\">"
        + "<link rel=\"stylesheet\" href=\"/design-tokens.css\"><link rel=\"stylesheet\" href=\"/tokens.css\"><link rel=\"stylesheet\" href=\"/css/connect.css\">"
        + "</head><body class=\"pv-connect\"><main class=\"pv-connect__card\">"
        + "<p class=\"pv-connect__brand\"><img src=\"/images/pocketvault-primary-blue.png\" alt=\"\" width=\"40\" height=\"40\"><span>PocketVault</span></p>"
        + "<h1>" + WebUtility.HtmlEncode(title) + "</h1>" + body + "</main></body></html>";
}
