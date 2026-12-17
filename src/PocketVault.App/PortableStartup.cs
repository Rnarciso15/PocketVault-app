// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
#if POCKETVAULT_PORTABLE
using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;
using PocketVault.Core.Persistence;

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
                Show("O cofre desta unidade não está disponível (a base de dados desapareceu ou não pode ser lida). " +
                     "O PocketVault não cria um cofre novo em silêncio. Volta a ligar a unidade ou restaura uma cópia de segurança cifrada.");
                return false;
            case PortableVaultState.Ready:
                try { PortableRootPolicy.WriteSentinel(root); } catch (IOException) { }
                break;
        }
        return true;
    }

    /// <summary>Verdadeiro enquanto a base do cofre está acessível. Falso ⇒ unidade removida/indisponível.</summary>
    public static bool IsVolumeAvailable()
    {
        try { return File.Exists(AppDataVaultPaths.DatabasePath); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Message(PortableRootFailure? reason) => reason switch
    {
        PortableRootFailure.MarkerMissing => "Falta o ficheiro «pocketvault.portable» junto da aplicação. Extrai o pacote completo do PocketVault Portable.",
        PortableRootFailure.PackagedIdentity => "O PocketVault Portable não corre como pacote da Microsoft Store.",
        PortableRootFailure.NotLocalPath => "O PocketVault Portable tem de correr de uma unidade local ou removível, não de uma pasta de rede.",
        PortableRootFailure.ReparsePoint => "A pasta do PocketVault Portable não pode estar atrás de uma ligação simbólica ou junction.",
        PortableRootFailure.UnsupportedFileSystem => "Nesta versão experimental, o PocketVault Portable só funciona em unidades formatadas em NTFS. FAT32 não é suportado e exFAT ainda não foi validado.",
        PortableRootFailure.NotWritable => "A unidade está só de leitura, cheia ou indisponível. Nada foi alterado.",
        _ => "Não foi possível validar a pasta do PocketVault Portable. Nada foi alterado."
    };

    private static void Show(string message) =>
        MessageBox.Show(message, "PocketVault Portable", MessageBoxButton.OK, MessageBoxImage.Warning);
}
#endif
