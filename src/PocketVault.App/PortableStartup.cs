// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
#if POCKETVAULT_PORTABLE
using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;
using PocketVault.Core.Persistence;
using PocketVault.App.Localization;

namespace PocketVault.App;

/// <summary>Validação de arranque do canal Portable (ADR-0104, experimental). Falha fechada: nunca cria nem abre um cofre noutro sítio.</summary>
internal static class PortableStartup
{
    /// <returns><c>false</c> quando a aplicação deve fechar sem tocar em nada.</returns>
    public static bool Validate()
    {
        string root;
        try
        {
            root = AppDataVaultPaths.Root;
            PortableRootPolicy.EnsureWritable(root);
        }
        catch (Exception exception) when (exception is PortableRootException or TypeInitializationException)
        {
            var reason = (exception as PortableRootException ?? exception.InnerException as PortableRootException)?.Reason;
            Show(Message(reason));
            return false;
        }

        switch (PortableRootPolicy.Inspect(root))
        {
            case PortableVaultState.Unavailable:
                Show(Loc.Get("PortableStartup_OCofreDestaUnidadeNao"));
                return false;
            case PortableVaultState.Ready:
                try { PortableRootPolicy.WriteSentinel(root); } catch (IOException) { }
                break;
        }
        return true;
    }

    /// <summary>Verdadeiro enquanto a unidade e (se já existiu) a base do cofre estão acessíveis. Falso ⇒ unidade removida/indisponível.</summary>
    public static bool IsVolumeAvailable()
    {
        // Sem a pen o marcador desaparece; um cofre que já existiu (sentinela) mas cuja base falta também conta como indisponível.
        // Antes da primeira criação não há base nem sentinela, e isso NÃO é uma unidade perdida.
        try
        {
            return File.Exists(Path.Combine(AppContext.BaseDirectory, PortableRootPolicy.MarkerFileName))
                && PortableRootPolicy.Inspect(AppDataVaultPaths.Root) != PortableVaultState.Unavailable;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Message(PortableRootFailure? reason) => reason switch
    {
        PortableRootFailure.MarkerMissing => Loc.Get("PortableStartup_FaltaOFicheiroPocketvaultPortable"),
        PortableRootFailure.PackagedIdentity => Loc.Get("PortableStartup_OPocketVaultPortableNaoCorre"),
        PortableRootFailure.NotLocalPath => Loc.Get("PortableStartup_OPocketVaultPortableTemDe"),
        PortableRootFailure.ReparsePoint => Loc.Get("PortableStartup_APastaDoPocketVaultPortable"),
        PortableRootFailure.UnsupportedFileSystem => Loc.Get("PortableStartup_NestaVersaoExperimentalOPocketVault"),
        PortableRootFailure.NotWritable => Loc.Get("PortableStartup_AUnidadeEstaSoDe"),
        _ => Loc.Get("PortableStartup_NaoFoiPossivelValidarA")
    };

    private static void Show(string message) =>
        MessageBox.Show(message, "PocketVault Portable", MessageBoxButton.OK, MessageBoxImage.Warning);
}
#endif
