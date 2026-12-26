// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Sync;

internal enum LoopbackOutcome { Linked, Cancelled, Failed }

/// <summary>
/// A página que o browser mostra no porto local depois de autorizar o dispositivo. Não usa scripts nem recursos externos;
/// as cores são as do tema escuro do design system, porque a aplicação não pode depender do site para a mostrar.
/// </summary>
internal static class LoopbackPage
{
    private const string Style =
        "body{margin:0;min-height:100vh;display:grid;place-items:center;padding:16px;box-sizing:border-box;background:#141518;color:#f2f5fa;"
        + "font:16px/1.65 'Segoe UI Variable Text','Segoe UI',system-ui,sans-serif}"
        + "main{width:min(100%,460px);box-sizing:border-box;padding:38px 24px;border:1px solid #383c43;border-radius:12px;background:#1d1e22;text-align:center}"
        + "p{margin:0;color:#c4c6cc}.brand{font-weight:650;color:#9bcaff;margin-bottom:20px}"
        + "h1{margin:0 0 12px;font-size:28px;line-height:1.2}";

    public static string ContentSecurityPolicy { get; } =
        "default-src 'none'; style-src 'sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Style)))
        + "'; img-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public static string Html(LoopbackOutcome outcome, CultureInfo culture)
    {
        var english = culture.TwoLetterISOLanguageName == "en";
        var (title, text) = outcome switch
        {
            LoopbackOutcome.Linked => english
                ? ("Connection complete", "You can close this tab and go back to the PocketVault app.")
                : ("Ligação concluída", "Podes fechar esta aba e voltar à aplicação PocketVault."),
            LoopbackOutcome.Cancelled => english
                ? ("Connection cancelled", "Nothing was authorised. You can close this tab.")
                : ("Ligação cancelada", "Nada foi autorizado. Podes fechar esta aba."),
            _ => english
                ? ("Could not connect", "Close this tab, go back to the PocketVault app and try again.")
                : ("Não foi possível ligar", "Fecha esta aba, volta à aplicação PocketVault e tenta novamente.")
        };
        return "<!doctype html><html lang=\"" + (english ? "en" : "pt-PT") + "\"><head><meta charset=\"utf-8\">"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>" + WebUtility.HtmlEncode(title)
            + " — PocketVault</title><link rel=\"icon\" href=\"data:,\"><style>" + Style + "</style></head><body><main>"
            + "<p class=\"brand\">PocketVault</p><h1>" + WebUtility.HtmlEncode(title) + "</h1><p>" + WebUtility.HtmlEncode(text)
            + "</p></main></body></html>";
    }
}
