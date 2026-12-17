// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Threading;

namespace PocketVault.UnitTests;

/// <summary>
/// A única <see cref="Application"/> WPF dos testes, numa thread STA própria com os temas da
/// aplicação carregados.
/// </summary>
/// <remarks>
/// O WPF só admite uma Application por processo, e os dicionários do tema resolvem recursos do
/// WPF-UI através dela. Enquanto só um teste precisava disso, cada um criar a sua servia; com mais
/// do que um, o segundo rebentava ou dependia da ordem. Todos os corpos correm aqui, um de cada
/// vez, pela mesma fila do dispatcher.
/// </remarks>
internal static class WpfTestHost
{
    private static readonly Lazy<Dispatcher> Host = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Um corpo de cada vez, com o trinco do lado de fora do dispatcher.
    /// </summary>
    /// <remarks>
    /// Serializar só pela fila do dispatcher não chega: um corpo que espera (Pump, Settle) abre um
    /// frame aninhado, e esse frame corre o corpo seguinte que já estiver na fila — um teste que
    /// conta animações via os spinners que outro teste criou de propósito. O trinco impede que haja
    /// um segundo corpo na fila enquanto o primeiro não acabou.
    /// </remarks>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static void Run(Action body, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromSeconds(90);
        Assert.True(Gate.Wait(limit + limit), "Outro teste de interface não libertou o anfitrião a tempo.");
        try
        {
            Exception? failure = null;
            var operation = Host.Value.InvokeAsync(() =>
            {
                // Sem movimento, salvo quem o peça: uma transição a meio deixava as imagens dos
                // testes de desenho a meia opacidade, e o que se compara com o protótipo é o fim.
                PocketVault.App.Presentation.MotionPolicy.OverrideForTests(false);
                try { body(); }
                catch (Exception exception) { failure = exception; }
                finally { PocketVault.App.Presentation.MotionPolicy.OverrideForTests(null); }
            });
            Assert.True(operation.Wait(limit) == DispatcherOperationStatus.Completed, "O corpo do teste de interface não terminou a tempo.");
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        finally { Gate.Release(); }
    }

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        Exception? failure = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark });
                app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                foreach (var theme in new[] { "VaultTheme" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/PocketVault.App;component/Themes/{theme}.xaml") });
                app.Resources.Add("BooleanToVisibilityConverter", new System.Windows.Controls.BooleanToVisibilityConverter());
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                dispatcher = Dispatcher.CurrentDispatcher;
            }
            catch (Exception exception) { failure = exception; }
            finally { ready.Set(); }
            if (failure is null) Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF test host" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (failure is not null) throw new InvalidOperationException("Não foi possível arrancar a aplicação WPF dos testes.", failure);
        return dispatcher!;
    }

    /// <summary>Espera por uma tarefa sem bloquear o dispatcher onde ela precisa de continuar.</summary>
    public static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        var dispatcher = Dispatcher.CurrentDispatcher;
        _ = task.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
        if (!task.IsCompleted) Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    /// <summary>Deixa correr o que está na fila até à prioridade indicada (layout, Loaded, render).</summary>
    public static void Settle(DispatcherPriority priority = DispatcherPriority.ApplicationIdle)
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(priority, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
