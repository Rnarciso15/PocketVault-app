// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Localization;
using PocketVault.Core.Documents;

namespace PocketVault.App.Presentation;

/// <summary>Por que o PocketVault não abre um ficheiro fora do cofre, no idioma da interface (o texto do Core é só em português).</summary>
internal static class ShellExecuteExplanation
{
    public static string For(ShellExecuteRefusal refusal) => refusal switch
    {
        ShellExecuteRefusal.Executable => Loc.Get("Shell_Refusal_Executable"),
        ShellExecuteRefusal.Script => Loc.Get("Shell_Refusal_Script"),
        ShellExecuteRefusal.Installer => Loc.Get("Shell_Refusal_Installer"),
        ShellExecuteRefusal.Shortcut => Loc.Get("Shell_Refusal_Shortcut"),
        ShellExecuteRefusal.SystemPayload => Loc.Get("Shell_Refusal_SystemPayload"),
        ShellExecuteRefusal.Unknown => Loc.Get("Shell_Refusal_Unknown"),
        _ => ""
    };
}
