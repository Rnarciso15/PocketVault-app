// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Presentation;

/// <summary>
/// Decide quando um carregamento merece um esqueleto: só se passar de <see cref="DelayMs"/> (um carregamento rápido não pisca) e
/// nunca depois de terminar. <see cref="HasCompleted"/> distingue «ainda não carregou» de «carregou e está vazio», para o estado
/// vazio não aparecer durante o primeiro carregamento. Pertence ao thread da interface: o atraso retoma no contexto de quem o iniciou.
/// </summary>
public sealed class LoadingGate
{
    /// <summary>Quanto tempo um carregamento pode demorar antes de o esqueleto aparecer.</summary>
    public const int DelayMs = 150;

    private readonly Action _changed;
    private readonly TimeSpan _delay;
    private int _generation;

    public LoadingGate(Action changed, TimeSpan? delay = null)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _delay = delay ?? TimeSpan.FromMilliseconds(DelayMs);
    }

    /// <summary>Verdadeiro quando o carregamento já passou o atraso e ainda não acabou.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>Verdadeiro depois de o primeiro carregamento ter acabado (com êxito ou não) nesta sessão.</summary>
    public bool HasCompleted { get; private set; }

    /// <summary>Começa um carregamento; destruir o resultado termina-o.</summary>
    public IDisposable Begin()
    {
        var generation = Interlocked.Increment(ref _generation);
        var cancellation = new CancellationTokenSource();
        _ = ShowAfterDelayAsync(generation, cancellation.Token);
        return new Handle(this, generation, cancellation);
    }

    /// <summary>Nova sessão: esquece o que já carregou e esconde qualquer esqueleto.</summary>
    public void Reset()
    {
        Interlocked.Increment(ref _generation);
        var changed = IsVisible || HasCompleted;
        IsVisible = false; HasCompleted = false;
        if (changed) _changed();
    }

    private async Task ShowAfterDelayAsync(int generation, CancellationToken cancellation)
    {
        try { await Task.Delay(_delay, cancellation); }
        catch (OperationCanceledException) { return; }
        if (cancellation.IsCancellationRequested || generation != Volatile.Read(ref _generation) || IsVisible) return;
        IsVisible = true;
        _changed();
    }

    private void End(int generation)
    {
        if (generation != Volatile.Read(ref _generation)) return;
        IsVisible = false; HasCompleted = true;
        _changed();
    }

    private sealed class Handle(LoadingGate owner, int generation, CancellationTokenSource cancellation) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            cancellation.Cancel();
            cancellation.Dispose();
            owner.End(generation);
        }
    }
}
