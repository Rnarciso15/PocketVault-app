// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PocketVault.App.Presentation;

/// <summary>
/// Faz as janelas do PocketVault aparecerem pretas em partilhas de ecrã e capturas (Teams, Discord, OBS, Captura de Ecrã),
/// com <c>SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)</c> (Windows 10 2004 ou posterior). Não altera o que o utilizador vê.
/// É uma proteção contra partilhas por engano: não impede fotografias ao ecrã nem malware com acesso ao computador.
/// </summary>
public static class ScreenCaptureProtection
{
    private const uint ExcludeFromCapture = 0x11;
    private const uint None = 0x0;

    private static bool _enabled;
    private static readonly List<WeakReference<Window>> Windows = [];

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    public static bool Enabled => _enabled;

    /// <summary>Liga ou desliga a proteção em todas as janelas registadas.</summary>
    public static void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Windows.RemoveAll(reference => !reference.TryGetTarget(out _));
        foreach (var reference in Windows)
            if (reference.TryGetTarget(out var window)) Apply(window);
    }

    /// <summary>Regista a janela: aplica já (se tiver handle) ou quando o handle existir, e acompanha mudanças futuras.</summary>
    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        Windows.Add(new WeakReference<Window>(window));
        window.SourceInitialized += (_, _) => Apply(window);
        Apply(window);
    }

    private static void Apply(Window window)
    {
        // Cada janela só se toca na sua própria thread de interface.
        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.BeginInvoke(() => Apply(window));
            return;
        }
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        // Falhar (sistema antigo) deixa a janela como está: a opção é um extra, não uma barreira.
        SetWindowDisplayAffinity(handle, _enabled ? ExcludeFromCapture : None);
    }
}
