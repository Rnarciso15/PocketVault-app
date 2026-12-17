// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.Data.Sqlite;

namespace PocketVault.TestSupport;

/// <summary>
/// Apagamento de pastas temporárias de teste com repetição. No Windows, antivírus, indexação e ligações SQLite
/// recém-fechadas deixam um ficheiro bloqueado por instantes; um <c>Directory.Delete(recursive)</c> sem
/// repetição transformava isso em falhas intermitentes. São 5 tentativas com espera de 50, 100, 200 e 400 ms.
/// </summary>
internal static class TestDirectory
{
    private static readonly int[] BackoffMilliseconds = [50, 100, 200, 400];

    public static async Task DeleteAsync(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (TryDelete(path, rethrow: attempt >= BackoffMilliseconds.Length)) return;
            await Task.Delay(BackoffMilliseconds[attempt]).ConfigureAwait(false);
        }
    }

    public static void Delete(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (TryDelete(path, rethrow: attempt >= BackoffMilliseconds.Length)) return;
            Thread.Sleep(BackoffMilliseconds[attempt]);
        }
    }

    /// <summary>Limpeza de fim de processo: nunca lança.</summary>
    public static void DeleteQuietly(string path)
    {
        try { Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static bool TryDelete(string path, bool rethrow)
    {
        try
        {
            // O repositório usa Pooling=false, mas outras ligações do processo de teste podem ainda estar no pool.
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            return true;
        }
        catch (Exception exception) when (!rethrow && exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
