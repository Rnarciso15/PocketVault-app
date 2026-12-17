// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Documents;

/// <summary>Porque é que um documento não pode ser aberto pelo Windows.</summary>
public enum ShellExecuteRefusal
{
    /// <summary>Pode ser aberto.</summary>
    None = 0,
    Executable = 1,
    Script = 2,
    Installer = 3,
    Shortcut = 4,
    SystemPayload = 5,

    /// <summary>Sem extensão, ou com uma que o shell não sabe classificar.</summary>
    Unknown = 6
}

/// <summary>
/// O que o PocketVault se recusa a entregar ao Windows para executar.
/// </summary>
/// <remarks>
/// Guardar um `.exe` é legítimo; executá-lo a partir do cofre não é. A decisão é <b>por extensão</b>
/// (é a que o shell usa; o <c>mediaType</c> guardado é um palpite) e por <b>lista de recusa</b>
/// (uma lista de permissões recusaria formatos legítimos imprevistos). Recusar não impede
/// <b>exportar</b>, onde valem as proteções do Windows.
/// </remarks>
public static class ShellExecutePolicy
{
    private static readonly Dictionary<string, ShellExecuteRefusal> Blocked = new(StringComparer.OrdinalIgnoreCase)
    {
        // Executáveis nativos.
        [".exe"] = ShellExecuteRefusal.Executable,
        [".com"] = ShellExecuteRefusal.Executable,
        [".scr"] = ShellExecuteRefusal.Executable,
        [".pif"] = ShellExecuteRefusal.Executable,
        [".dll"] = ShellExecuteRefusal.Executable,
        [".ocx"] = ShellExecuteRefusal.Executable,
        [".sys"] = ShellExecuteRefusal.Executable,
        [".drv"] = ShellExecuteRefusal.Executable,
        [".efi"] = ShellExecuteRefusal.Executable,
        [".gadget"] = ShellExecuteRefusal.Executable,

        // Interpretados pelo shell, pelo WSH, pelo PowerShell ou pelo navegador local.
        [".bat"] = ShellExecuteRefusal.Script,
        [".cmd"] = ShellExecuteRefusal.Script,
        [".ps1"] = ShellExecuteRefusal.Script,
        [".psm1"] = ShellExecuteRefusal.Script,
        [".psd1"] = ShellExecuteRefusal.Script,
        [".ps1xml"] = ShellExecuteRefusal.Script,
        [".vbs"] = ShellExecuteRefusal.Script,
        [".vbe"] = ShellExecuteRefusal.Script,
        [".js"] = ShellExecuteRefusal.Script,
        [".jse"] = ShellExecuteRefusal.Script,
        [".wsf"] = ShellExecuteRefusal.Script,
        [".wsh"] = ShellExecuteRefusal.Script,
        [".hta"] = ShellExecuteRefusal.Script,
        [".jar"] = ShellExecuteRefusal.Script,
        [".py"] = ShellExecuteRefusal.Script,
        [".pyw"] = ShellExecuteRefusal.Script,
        [".rb"] = ShellExecuteRefusal.Script,
        [".pl"] = ShellExecuteRefusal.Script,
        [".sh"] = ShellExecuteRefusal.Script,
        [".ahk"] = ShellExecuteRefusal.Script,

        // Instaladores e pacotes que correm com privilégios.
        [".msi"] = ShellExecuteRefusal.Installer,
        [".msp"] = ShellExecuteRefusal.Installer,
        [".mst"] = ShellExecuteRefusal.Installer,
        [".msix"] = ShellExecuteRefusal.Installer,
        [".appx"] = ShellExecuteRefusal.Installer,
        [".appinstaller"] = ShellExecuteRefusal.Installer,

        // Atalhos: o ficheiro é inofensivo, o que ele aponta é que não.
        [".lnk"] = ShellExecuteRefusal.Shortcut,
        [".url"] = ShellExecuteRefusal.Shortcut,
        [".website"] = ShellExecuteRefusal.Shortcut,
        [".scf"] = ShellExecuteRefusal.Shortcut,
        [".desktop"] = ShellExecuteRefusal.Shortcut,
        [".pif "] = ShellExecuteRefusal.Shortcut,

        // Mexem no sistema quando abertos com um duplo clique.
        [".reg"] = ShellExecuteRefusal.SystemPayload,
        [".msc"] = ShellExecuteRefusal.SystemPayload,
        [".cpl"] = ShellExecuteRefusal.SystemPayload,
        [".inf"] = ShellExecuteRefusal.SystemPayload,
        [".job"] = ShellExecuteRefusal.SystemPayload,
        [".chm"] = ShellExecuteRefusal.SystemPayload,
        [".application"] = ShellExecuteRefusal.SystemPayload,
        [".theme"] = ShellExecuteRefusal.SystemPayload,
        [".settingcontent-ms"] = ShellExecuteRefusal.SystemPayload,
        [".library-ms"] = ShellExecuteRefusal.SystemPayload,
        [".searchconnector-ms"] = ShellExecuteRefusal.SystemPayload
    };

    public static ShellExecuteRefusal Classify(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return ShellExecuteRefusal.Unknown;

        // A última extensão é a que o shell usa: `relatorio.pdf.exe` é um `.exe`.
        var extension = System.IO.Path.GetExtension(fileName.Trim());
        if (string.IsNullOrEmpty(extension)) return ShellExecuteRefusal.Unknown;
        return Blocked.TryGetValue(extension, out var refusal) ? refusal : ShellExecuteRefusal.None;
    }

    public static bool CanOpenOutside(string? fileName) => Classify(fileName) == ShellExecuteRefusal.None;

    public static string Explain(ShellExecuteRefusal refusal) => refusal switch
    {
        ShellExecuteRefusal.Executable => "É um programa. O PocketVault não executa o que guarda.",
        ShellExecuteRefusal.Script => "É um guião que o Windows executaria ao abrir.",
        ShellExecuteRefusal.Installer => "É um instalador, e correria com privilégios.",
        ShellExecuteRefusal.Shortcut => "É um atalho: o Windows abriria o que ele apontar, não o ficheiro.",
        ShellExecuteRefusal.SystemPayload => "Abrir isto com um duplo clique mexe no sistema.",
        ShellExecuteRefusal.Unknown => "Sem extensão conhecida, o Windows não saberia o que fazer com isto em segurança.",
        _ => ""
    };
}
