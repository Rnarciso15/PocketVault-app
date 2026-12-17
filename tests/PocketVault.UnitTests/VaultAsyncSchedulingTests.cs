// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// O que se garante sobre onde a derivação corre — e o que não se pode garantir.
/// </summary>
/// <remarks>
/// Não se comparam identificadores de thread (o pool pode legitimamente reutilizar a thread do chamador).
/// Afirma-se o que importa: um contexto de sincronização de uma só thread continua a despachar
/// enquanto o KDF corre; se o KDF corresse aí, a interface congelava.
/// </remarks>
[Collection("VaultScheduling")]
public sealed class VaultAsyncSchedulingTests
{
    /// <summary>Generoso, e de propósito: não faz parte do que está a ser afirmado.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task TheDispatcherKeepsWorkingWhileTheKdfRunsAndLateCancellationPreventsPersistence()
    {
        var derivation = new BlockingDerivation();
        var repository = new RecordingRepository();
        var service = new VaultService(repository, derivation, new AesGcmCryptoService());
        using var cancellation = new CancellationTokenSource();
        using var dispatcher = new SingleThreadDispatcher();

        // Começar a criação a partir da thread do dispatcher, como acontece a partir da interface.
        var creation = await dispatcher.InvokeAsync(() => service.CreateAsync("synthetic-only"u8.ToArray(), cancellation.Token));
        await derivation.Started.Task.WaitAsync(Patience);

        try
        {
            // A derivação está bloqueada neste momento. Se estivesse a correr na thread do
            // dispatcher, isto nunca voltava.
            var pumped = dispatcher.InvokeAsync(() => 42);
            Assert.Equal(42, await pumped.WaitAsync(Patience));
        }
        finally
        {
            cancellation.Cancel();
            derivation.Release();
        }

        // Cancelar depois de a derivação já ter começado não deixa meio cofre escrito.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => creation);
        Assert.Equal(0, repository.CreateCalls);
    }

    /// <summary>
    /// Uma thread só, com fila, como um dispatcher de interface.
    /// </summary>
    /// <remarks>
    /// Suficiente para a única pergunta que interessa: com a derivação a decorrer, esta thread
    /// ainda despacha o que lhe puserem à frente? Um <c>Dispatcher</c> do WPF responderia ao
    /// mesmo, e traria uma dependência de WPF a um teste que é sobre escalonamento.
    /// </remarks>
    private sealed class SingleThreadDispatcher : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly Thread _thread;

        public SingleThreadDispatcher()
        {
            _thread = new Thread(Pump) { IsBackground = true, Name = "teste-dispatcher" };
            _thread.Start();
        }

        public override void Post(SendOrPostCallback callback, object? state) => _queue.Add((callback, state));

        private void Pump()
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable()) callback(state);
        }

        public Task<T> InvokeAsync<T>(Func<T> work)
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(_ =>
            {
                try { completion.TrySetResult(work()); }
                catch (Exception exception) { completion.TrySetException(exception); }
            }, null);
            return completion.Task;
        }

        public void Dispose() => _queue.CompleteAdding();
    }

    private sealed class BlockingDerivation : IKeyDerivationService
    {
        private readonly ManualResetEventSlim _release = new(false);
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            Started.TrySetResult();
            // Longo: quem liberta é o teste. Um auto-desbloqueio curto faria a derivação acabar
            // sozinha a meio da observação e tornava o resultado dependente do relógio.
            _release.Wait(TimeSpan.FromSeconds(60));
            return new byte[outputLength];
        }

        public void Release() => _release.Set();
    }

    private sealed class RecordingRepository : IVaultRepository
    {
        public int CreateCalls { get; private set; }
        public Task CreateAsync(VaultHeader header, CancellationToken cancellationToken = default) { CreateCalls++; return Task.CompletedTask; }
        public Task<VaultHeader> ReadHeaderAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateHeaderAsync(VaultHeader header, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EncryptedEntry>> ReadEntriesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EncryptedEntry?> ReadEntryAsync(Guid entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntryAsync(EncryptedEntry entry, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateEntriesAsync(IReadOnlyList<EncryptedEntry> entries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> UpdateEntryAsync(EncryptedEntry entry, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteEntryAsync(Guid entryId, long expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

[CollectionDefinition("VaultScheduling", DisableParallelization = true)]
public sealed class VaultSchedulingCollection;
