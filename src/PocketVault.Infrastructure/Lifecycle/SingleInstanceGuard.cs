// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Infrastructure.Lifecycle;

/// <summary>
/// Deixa correr uma só aplicação por cofre, e acorda a que já está aberta.
/// </summary>
/// <remarks>
/// Duas instâncias sobre o mesmo cofre dariam duas sessões, dois temporizadores de bloqueio e duas
/// ligações SQLite a disputar o ficheiro. O âmbito é o caminho do cofre, não a aplicação.
///
/// Usa um mutex e um evento nomeados (objetos de kernel; nada de ficheiros nem Registo). O nome
/// deriva de um caminho e não de um segredo: ocupá-lo é uma questão de disponibilidade, não de
/// confidencialidade.
/// </remarks>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _wake;
    private readonly ManualResetEventSlim _stopping = new(false);
    private readonly bool _first;
    private Thread? _listener;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, EventWaitHandle wake, bool first)
    {
        _mutex = mutex; _wake = wake; _first = first;
    }

    /// <summary>Verdadeiro se esta é a única instância deste cofre.</summary>
    public bool IsFirst => _first;

    public static SingleInstanceGuard Acquire(string vaultPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultPath);
        var scope = Name(vaultPath);
        // Local\ e não Global\: o limite é a sessão do utilizador.
        var mutex = new Mutex(initiallyOwned: true, $@"Local\PocketVault-instance-{scope}", out var first);
        var wake = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\PocketVault-wake-{scope}");
        return new SingleInstanceGuard(mutex, wake, first);
    }

    /// <summary>Acorda a instância que já está aberta. Só faz sentido quando não somos a primeira.</summary>
    /// <remarks>
    /// Cede-se o primeiro plano antes de sinalizar: o Windows recusa <c>SetForegroundWindow</c> à
    /// instância já aberta, e a janela reapareceria atrás das outras.
    /// </remarks>
    public void SignalExisting()
    {
        // Pode falhar sem privilégio de primeiro plano; a outra instância acorda na mesma, sem roubar o foco.
        try { AllowSetForegroundWindow(AnyProcess); } catch (EntryPointNotFoundException) { }
        try { _wake.Set(); }
        // A outra pode ter fechado entre a deteção e o sinal; desiste-se na mesma.
        catch (ObjectDisposedException) { }
    }

    /// <summary>ASFW_ANY: qualquer processo pode tomar o primeiro plano a seguir a esta chamada.</summary>
    private const int AnyProcess = -1;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    /// <summary>Chama <paramref name="onRequested"/> sempre que outra instância tenta abrir.</summary>
    public void ListenForOtherInstances(Action onRequested)
    {
        ArgumentNullException.ThrowIfNull(onRequested);
        if (!_first || _listener is not null) return;
        _listener = new Thread(() =>
        {
            // Em segundo plano, para não manter o processo vivo depois de fechado.
            while (!_stopping.IsSet)
            {
                if (WaitHandle.WaitAny([_wake, _stopping.WaitHandle]) != 0) return;
                try { onRequested(); } catch (InvalidOperationException) { }
            }
        })
        { IsBackground = true, Name = "PocketVault single instance" };
        _listener.Start();
    }

    private static string Name(string vaultPath)
    {
        var normalised = Path.GetFullPath(vaultPath).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalised)))[..24];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stopping.Set();
        _listener?.Join(TimeSpan.FromSeconds(1));
        if (_first) { try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } }
        _mutex.Dispose();
        _wake.Dispose();
        _stopping.Dispose();
    }
}
