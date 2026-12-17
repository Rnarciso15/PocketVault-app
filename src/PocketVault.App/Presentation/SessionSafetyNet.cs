// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PocketVault.App.Presentation;

/// <summary>
/// Rede de segurança do processo: (1) exceções que ninguém tratou deixam o cofre bloqueado em vez de matarem a aplicação
/// sem aviso ou a deixarem desbloqueada num estado desconhecido; (2) bloquear o Windows (Win+L), terminar sessão ou suspender
/// bloqueia o cofre de imediato, sem esperar pela inatividade. Só regista o TIPO da exceção, nunca a mensagem nem o
/// conteúdo (invariante do projeto). <see cref="SystemEvents"/> só escuta o sistema: não escreve no Registry.
/// </summary>
internal sealed class SessionSafetyNet : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<Task> _lockAsync;
    private readonly Action<string> _notifyUser;
    private int _notified;
    private bool _installed;

    public SessionSafetyNet(Dispatcher dispatcher, Func<Task> lockAsync, Action<string> notifyUser)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _lockAsync = lockAsync ?? throw new ArgumentNullException(nameof(lockAsync));
        _notifyUser = notifyUser ?? throw new ArgumentNullException(nameof(notifyUser));
    }

    public static bool ShouldLock(SessionSwitchReason reason) =>
        reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect;

    public static bool ShouldLock(PowerModes mode) => mode == PowerModes.Suspend;

    public void Install()
    {
        if (_installed) return;
        _installed = true;
        _dispatcher.UnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Dispose()
    {
        if (!_installed) return;
        _installed = false;
        _dispatcher.UnhandledException -= OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Trace.TraceError("Exceção não tratada na interface: {0}", e.Exception.GetType().FullName);
        e.Handled = true;   // continua a correr, mas fechado: o estado interno é desconhecido
        LockQuietly();
        if (Interlocked.Exchange(ref _notified, 1) == 0)
            _notifyUser("Ocorreu um erro inesperado. Por segurança, o cofre foi bloqueado. Podes voltar a desbloqueá-lo; se o problema se repetir, reinicia o PocketVault.");
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Trace.TraceError("Exceção de tarefa não observada: {0}", e.Exception.InnerException?.GetType().FullName ?? e.Exception.GetType().FullName);
        e.SetObserved();
        LockQuietly();
    }

    private static void OnDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e) =>
        Trace.TraceError("Exceção fatal: {0}", e.ExceptionObject.GetType().FullName);   // o processo vai terminar; a chave sai com ele

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (ShouldLock(e.Reason)) LockQuietly();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (ShouldLock(e.Mode)) LockQuietly();
    }

    private void LockQuietly() => _dispatcher.BeginInvoke(new Action(async () =>
    {
        try { await _lockAsync().ConfigureAwait(true); }
        catch (Exception exception) { Trace.TraceError("Falha ao bloquear: {0}", exception.GetType().FullName); }
    }));
}
