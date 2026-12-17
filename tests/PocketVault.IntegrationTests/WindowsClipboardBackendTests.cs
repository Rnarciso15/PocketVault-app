// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using PocketVault.Core.Security;
using PocketVault.Infrastructure.Security;
using PocketVault.Application.Security;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Exercises the real Win32 clipboard. The unit-test fake cannot observe the ordering
/// defect these cases cover: an ownership token captured before <c>CloseClipboard</c>
/// never matches again, which silently disabled expiry and clear-on-lock.
/// Only synthetic, non-secret values are placed on the clipboard.
/// </summary>
/// <summary>
/// Corre apenas com opt-in explícito (<c>POCKETVAULT_TEST_ALLOW_REAL_CLIPBOARD=1</c>, num ambiente descartável) e numa sessão
/// com estação de janelas interativa: estes casos substituem e limpam o clipboard da sessão e não restauram o que lá estava.
/// </summary>
public sealed class ClipboardFactAttribute : FactAttribute
{
    private const string RealClipboardOptInVariable = "POCKETVAULT_TEST_ALLOW_REAL_CLIPBOARD";

    public ClipboardFactAttribute()
    {
        var optIn = Environment.GetEnvironmentVariable(RealClipboardOptInVariable, EnvironmentVariableTarget.Process);
        if (!HasExplicitOptIn(optIn))
        {
            Skip = $"Este teste substitui e limpa o clipboard real; defina {RealClipboardOptInVariable}=1 apenas numa sessão descartável autorizada.";
            return;
        }

        if (!ClipboardProbe.IsUsable()) Skip = "Esta sessão do Windows não tem uma área de transferência utilizável.";
    }

    internal static bool HasExplicitOptIn(string? value) => string.Equals(value, "1", StringComparison.Ordinal);
}

internal static class ClipboardProbe
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();

    public static IntPtr GetOwnerWindowHandle() => OperatingSystem.IsWindows() ? GetDesktopWindow() : IntPtr.Zero;

    public static bool IsUsable()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var owner = GetOwnerWindowHandle();
            if (owner == IntPtr.Zero || !OpenClipboard(owner)) return false;
            CloseClipboard();
            return true;
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
    }
}

[Collection("Clipboard")]
public sealed class WindowsClipboardBackendTests
{
    private const string SyntheticValue = "synthetic-only-clipboard-probe";

    [ClipboardFact]
    public void SetTextReturnsTheSequenceNumberTheSystemReportsAfterwards()
    {
        if (!OperatingSystem.IsWindows()) return;
        var backend = new WindowsClipboardBackend(ClipboardProbe.GetOwnerWindowHandle);
        long? ownedSequence = null;
        try
        {
            ownedSequence = backend.SetText(SyntheticValue);
            Assert.Equal(ownedSequence, backend.SequenceNumber);
        }
        finally
        {
            if (ownedSequence is long expected) backend.Clear(expected);
        }
    }

    /// <summary>
    /// Limpar apaga mesmo o que foi copiado, quando ainda somos donos (<c>ClearIfOwned</c> não limpa o que passou a ser de outro).
    /// A interferência de fora é detetada pela sequência e a ronda repete-se; se todas forem interferidas o teste falha a dizê-lo.
    /// </summary>
    [ClipboardFact]
    public async Task ClearIfOwnedClearsAfterWritingThroughTheRealBackend()
    {
        if (!OperatingSystem.IsWindows()) return;

        const int rounds = 5;
        for (var round = 1; round <= rounds; round++)
        {
            var backend = new WindowsClipboardBackend(ClipboardProbe.GetOwnerWindowHandle);
            await using var service = new ClipboardOwnershipService(backend);

            await service.CopyAsync(SyntheticValue.AsMemory(), TimeSpan.FromMinutes(1));
            var afterCopy = backend.SequenceNumber;

            // Alguém escreveu entre a cópia e o pedido: deixámos de ser donos, e a partir daqui
            // esta ronda não prova nada em nenhum dos sentidos.
            if (backend.SequenceNumber != afterCopy) continue;

            await service.ClearIfOwnedAsync();
            if (backend.SequenceNumber != afterCopy) return;   // limpou, que é o que se queria

            // Não mudou. Ou o código não limpou — e isso é a falha que este teste existe para
            // apanhar — ou perdemos a posse exatamente entre as duas leituras. A diferença
            // aparece na repetição: um código que não limpa falha todas as rondas.
        }

        Assert.Fail($"A área de transferência não foi limpa em nenhuma de {rounds} tentativas.");
    }

    [ClipboardFact]
    public async Task ExpiryClearsTheClipboardWithoutAnExplicitLock()
    {
        if (!OperatingSystem.IsWindows()) return;
        var backend = new CountingBackend();
        var service = new ClipboardOwnershipService(backend);
        await using (service)
        {
            await service.CopyAsync(SyntheticValue.AsMemory(), TimeSpan.FromMilliseconds(150));

            for (var attempt = 0; attempt < 40 && backend.ClearCalls == 0; attempt++)
                await Task.Delay(50);

            Assert.Equal(1, backend.ClearCalls);
        }
    }

    [ClipboardFact]
    public void CopiedSecretsAreMarkedAsExcludedFromClipboardHistoryAndCloud()
    {
        if (!OperatingSystem.IsWindows()) return;

        // A área de transferência é única na sessão do Windows: se outra coisa escrever entre o
        // SetText e as leituras, os formatos que se procuram já não são os nossos. Isso é
        // interferência e não avaria — deteta-se pelo número de sequência e repete-se a ronda.
        const int rounds = 5;
        for (var round = 1; round <= rounds; round++)
        {
            var backend = new WindowsClipboardBackend(ClipboardProbe.GetOwnerWindowHandle);
            long? ownedSequence = null;
            try
            {
                var afterCopy = ownedSequence = backend.SetText(SyntheticValue);

                // Clearing the clipboard does not retract a value from Windows Clipboard
                // History, so the copy itself has to opt out of history and cloud sync.
                var excluded = IsClipboardFormatAvailable(RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"));
                var history = IsClipboardFormatAvailable(RegisterClipboardFormat("CanIncludeInClipboardHistory"));
                var cloud = IsClipboardFormatAvailable(RegisterClipboardFormat("CanUploadToCloudClipboard"));
                var text = IsClipboardFormatAvailable(13);

                if (backend.SequenceNumber != afterCopy) continue;   // alguém escreveu pelo meio

                Assert.True(excluded);
                Assert.True(history);
                Assert.True(cloud);
                Assert.True(text, "O texto copiado tem de continuar disponível para colar.");
                return;
            }
            finally
            {
                if (ownedSequence is long expected) backend.Clear(expected);
            }
        }

        Assert.Fail($"A área de transferência foi alterada por outro processo em todas as {rounds} tentativas.");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);

    /// <summary>Real Win32 writes, with clear calls counted rather than faked.</summary>
    private sealed class CountingBackend : IClipboardBackend
    {
        private readonly WindowsClipboardBackend _inner = new(ClipboardProbe.GetOwnerWindowHandle);
        public int ClearCalls;
        public long SequenceNumber => _inner.SequenceNumber;
        public long SetText(ReadOnlySpan<char> value) => _inner.SetText(value);
        public bool Clear(long expectedSequence)
        {
            Interlocked.Increment(ref ClearCalls);
            return _inner.Clear(expectedSequence);
        }
    }
}

/// <summary>
/// Um cadeado à escala da sessão do Windows, e não só deste processo: a área de transferência é global e <c>dotnet test</c>
/// corre projetos em processos paralelos, que uma coleção do xUnit não atravessa. Semáforo e não <c>Mutex</c> (afim à thread).
/// Se não for obtido a tempo, os testes correm à mesma, para a suite nunca ficar presa.
/// </summary>
public sealed class ClipboardExclusivity : IDisposable
{
    private readonly Semaphore _gate = new(1, 1, @"Local\PocketVault.Tests.Clipboard");
    private readonly bool _held;

    public ClipboardExclusivity()
    {
        try { _held = _gate.WaitOne(TimeSpan.FromMinutes(2)); }
        catch (AbandonedMutexException) { _held = true; }
    }

    public void Dispose()
    {
        if (_held) { try { _gate.Release(); } catch (SemaphoreFullException) { } }
        _gate.Dispose();
    }
}

[CollectionDefinition("Clipboard", DisableParallelization = true)]
public sealed class ClipboardCollection : ICollectionFixture<ClipboardExclusivity>;
