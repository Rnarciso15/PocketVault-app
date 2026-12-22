// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// Faz os diálogos nativos do Windows («Guardar como», impressão) seguirem o idioma escolhido na aplicação, em vez do idioma do Windows.
/// É um pedido de melhor esforço à thread de interface: só tem efeito se o Windows tiver esse idioma instalado; se não tiver, o diálogo
/// fica no idioma do Windows (o texto do próprio PocketVault, o título, o filtro e o ficheiro do kit seguem sempre o idioma escolhido).
/// Não escreve no Registry nem guarda nada.
/// </summary>
internal static class NativeDialogLanguage
{
    [DllImport("kernel32.dll")]
    private static extern ushort SetThreadUILanguage(ushort langId);

    public static void Apply()
    {
        try { SetThreadUILanguage(Loc.Language == AppLanguage.English ? (ushort)0x0809 : (ushort)0x0816); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }
}
