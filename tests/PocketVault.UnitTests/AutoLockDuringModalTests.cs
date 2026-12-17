// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Threading;

namespace PocketVault.UnitTests;

/// <summary>
/// O temporizador do bloqueio automático continua a bater com um diálogo modal aberto?
/// </summary>
/// <remarks>
/// <para>O bloqueio automático é um <c>DispatcherTimer</c> de dez segundos (<c>App.xaml.cs</c>), o
/// pedido da Master Password é uma <c>Window</c> com <c>ShowDialog()</c>, e os eventos de atividade
/// estão na <b>janela principal</b>: se o temporizador bater durante o modal, o cofre fecha por
/// baixo. O teste abre um modal a sério e conta as batidas.</para>
///
/// <para>Não bloqueia a suite se a resposta for «não»: a janela é fechada à força por um
/// <c>System.Threading.Timer</c> fora do dispatcher, que só depende de o modal bombear mensagens.</para>
/// </remarks>
public sealed class AutoLockDuringModalTests
{
    [Fact]
    public void ADispatcherTimerKeepsTickingWhileAModalWindowIsOpen()
    {
        var ticks = 0;
        var closedByFailsafe = false;

        Sta(() =>
        {
            // Fora do ecrã, sem barra de tarefas e sem roubar o foco: um teste não interrompe
            // quem estiver a usar a máquina.
            var dialog = new Window
            {
                // Sem o estilo implícito do WPF-UI (poria `AllowsTransparency` numa janela já mostrada e rebentaria); é um instrumento de medida.
                Style = null,
                Width = 1,
                Height = 1,
                Left = -32000,
                Top = -32000,
                Opacity = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None
            };

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) =>
            {
                if (++ticks < 3) return;
                timer.Stop();
                dialog.Close();
            };

            using var failsafe = new System.Threading.Timer(_ =>
            {
                try { dialog.Dispatcher.Invoke(() => { closedByFailsafe = true; dialog.Close(); }); }
                catch (TaskCanceledException) { }
                catch (InvalidOperationException) { }
            }, null, TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);

            timer.Start();
            dialog.ShowDialog();
            timer.Stop();
        });

        Assert.False(closedByFailsafe, "A janela teve de ser fechada de fora: o temporizador não bateu.");
        Assert.True(ticks >= 3,
            $"O DispatcherTimer bateu {ticks} vezes durante o modal. Se fosse zero, o bloqueio automático " +
            "não podia disparar com o diálogo da palavra-passe aberto — e o tratamento de VaultLockedException " +
            "na ativação estaria a cobrir um caminho inalcançável.");
    }

    /// <summary>Corre o corpo numa thread STA e volta a lançar o que ele tiver lançado.</summary>
    private static void Sta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { body(); } catch (Exception exception) { failure = exception; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
