// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Data;
using PocketVault.App.Presentation;
using PocketVault.Core.Vaults;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Threading;

namespace PocketVault.UnitTests;

public sealed class SyncConflictPresentationTests
{
    [Theory]
    [InlineData("remote")]
    [InlineData("local")]
    [InlineData("both")]
    public void ResolvingConflictWithBoundWpfCollectionStaysOnTheDispatcher(string resolution)
    {
        WpfTestHost.Run(() =>
        {
            var operation = Guid.Parse("af3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var dialogs = new FeaturePresentationTests.TestDialogs
            {
                Confirm = true,
                Gate = gate.Task
            };
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
                dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                    [new SyncConflict(operation, VaultRecordType.Entry, SyncOperationKind.Update)]),
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask);
            _ = CollectionViewSource.GetDefaultView(viewModel.Conflicts);
            WpfTestHost.Pump(viewModel.LoadConflictsAsync());

            var item = Assert.Single(viewModel.Conflicts);
            var action = resolution switch
            {
                "remote" => viewModel.KeepRemoteCommand.ExecuteAsync(item),
                "local" => viewModel.KeepLocalCommand.ExecuteAsync(item),
                "both" => viewModel.KeepBothCommand.ExecuteAsync(item),
                _ => throw new InvalidOperationException("Unknown synthetic conflict resolution.")
            };
            _ = Task.Run(() => gate.TrySetResult());
            WpfTestHost.Pump(action);

            Assert.Empty(viewModel.Conflicts);
        });
    }

    [Fact]
    public void RegisterUpdatesBoundStateAndStatusOnTheDispatcher()
    {
        WpfTestHost.Run(() =>
        {
            var register = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var notificationThreads = new List<int>();
            var statusThreads = new List<int>();
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => statusThreads.Add(Environment.CurrentManagedThreadId),
                (_, _, _) => register.Task, new FeaturePresentationTests.TestDialogs(),
                _ => Task.FromResult<IReadOnlyList<SyncConflict>>([]),
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask)
            {
                TotpCode = "123456"
            };
            viewModel.PropertyChanged += (_, _) => notificationThreads.Add(Environment.CurrentManagedThreadId);

            var execution = viewModel.RegisterCommand.ExecuteAsync();
            _ = Task.Run(() => register.TrySetResult());
            WpfTestHost.Pump(execution);

            var dispatcherThread = Environment.CurrentManagedThreadId;
            Assert.NotEmpty(notificationThreads);
            Assert.All(notificationThreads, thread => Assert.Equal(dispatcherThread, thread));
            Assert.Equal([dispatcherThread], statusThreads);
            Assert.Empty(viewModel.TotpCode);
            Assert.Equal("A sincronização ficou ligada nesta instalação.", viewModel.Message);
        });
    }

    [Fact]
    public void LateRegistrationCannotPublishUiStateAfterLockClearsThePage()
    {
        WpfTestHost.Run(() =>
        {
            var register = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var statusMessages = new List<string>();
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), statusMessages.Add,
                (_, _, _) => register.Task, new FeaturePresentationTests.TestDialogs(),
                _ => Task.FromResult<IReadOnlyList<SyncConflict>>([]),
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask)
            {
                TotpCode = "123456"
            };

            var execution = viewModel.RegisterCommand.ExecuteAsync();
            viewModel.ClearConflicts();
            _ = Task.Run(() => register.TrySetResult());
            WpfTestHost.Pump(execution);

            Assert.Null(viewModel.Message);
            Assert.Empty(statusMessages);
            Assert.Empty(viewModel.TotpCode);
        });
    }

    [Fact]
    public void LoadingConflictsDoesNotInvalidateAnInFlightRegistration()
    {
        WpfTestHost.Run(() =>
        {
            var register = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var statusMessages = new List<string>();
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), statusMessages.Add,
                (_, _, _) => register.Task, new FeaturePresentationTests.TestDialogs(),
                _ => Task.FromResult<IReadOnlyList<SyncConflict>>([]),
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask)
            {
                TotpCode = "123456"
            };

            var registration = viewModel.RegisterCommand.ExecuteAsync();
            WpfTestHost.Pump(viewModel.LoadConflictsAsync());
            _ = Task.Run(() => register.TrySetResult());
            WpfTestHost.Pump(registration);

            Assert.Equal("A sincronização ficou ligada nesta instalação.", viewModel.Message);
            Assert.Equal(["✓ Sincronização ativada nesta instalação"], statusMessages);
            Assert.Empty(viewModel.TotpCode);
        });
    }

    [Fact]
    public void LateConflictListCannotRepopulateAfterLockClearsThePage()
    {
        WpfTestHost.Run(() =>
        {
            var pending = new TaskCompletionSource<IReadOnlyList<SyncConflict>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var operation = Guid.Parse("c13c2b10-9a44-4d01-8c6e-2b5a10f9d743");
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
                new FeaturePresentationTests.TestDialogs(), _ => pending.Task,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask);

            var loading = viewModel.LoadConflictsAsync();
            viewModel.ClearConflicts();
            _ = Task.Run(() => pending.TrySetResult([new SyncConflict(operation, VaultRecordType.Entry, SyncOperationKind.Update)]));
            WpfTestHost.Pump(loading);

            Assert.Empty(viewModel.Conflicts);
        });
    }

    [Fact]
    public void LoadingConflictsWithBoundWpfCollectionStaysOnTheDispatcher()
    {
        WpfTestHost.Run(() =>
        {
            var conflicts = new TaskCompletionSource<IReadOnlyList<SyncConflict>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
                new FeaturePresentationTests.TestDialogs(), _ => conflicts.Task,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask);
            _ = CollectionViewSource.GetDefaultView(viewModel.Conflicts);

            var load = viewModel.LoadConflictsAsync();
            _ = Task.Run(() => conflicts.TrySetResult([]));
            WpfTestHost.Pump(load);

            Assert.Empty(viewModel.Conflicts);
        });
    }

    [Fact]
    public void LoadingConflictsAfterAnAsyncReadMutatesTheCollectionOnTheWpfDispatcher()
    {
        WpfTestHost.Run(() =>
        {
            var read = new TaskCompletionSource<IReadOnlyList<SyncConflict>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
                new FeaturePresentationTests.TestDialogs(), _ => read.Task,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
                (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask);
            var dispatcher = Dispatcher.CurrentDispatcher;
            var collectionChangedOnDispatcher = true;
            var propertyChangedOnDispatcher = true;
            viewModel.Conflicts.CollectionChanged += (_, _) => collectionChangedOnDispatcher &= dispatcher.CheckAccess();
            viewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.HasConflicts))
                    propertyChangedOnDispatcher &= dispatcher.CheckAccess();
            };

            var load = viewModel.LoadConflictsAsync();
            _ = Task.Run(() => read.TrySetResult(
                [new SyncConflict(Guid.NewGuid(), VaultRecordType.Note, SyncOperationKind.Update)]));
            WpfTestHost.Pump(load);

            Assert.True(collectionChangedOnDispatcher);
            Assert.True(propertyChangedOnDispatcher);
            Assert.Single(viewModel.Conflicts);
        });
    }

    [Fact]
    public async Task AConflictReadFromALockedSessionCannotReplaceTheCurrentList()
    {
        var original = new SyncConflict(Guid.NewGuid(), VaultRecordType.Note, SyncOperationKind.Update);
        Task<IReadOnlyList<SyncConflict>> read = Task.FromResult<IReadOnlyList<SyncConflict>>([original]);
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            new FeaturePresentationTests.TestDialogs(), _ => read,
            (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
            (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask);
        await viewModel.LoadConflictsAsync();
        var staleRead = new TaskCompletionSource<IReadOnlyList<SyncConflict>>(TaskCreationOptions.RunContinuationsAsynchronously);
        read = staleRead.Task;
        var sessionIsCurrent = true;

        var loading = viewModel.LoadConflictsAsync(isCurrent: () => sessionIsCurrent);
        sessionIsCurrent = false;
        staleRead.SetResult([new SyncConflict(Guid.NewGuid(), VaultRecordType.Entry, SyncOperationKind.Create)]);
        await loading;

        Assert.Equal(original.OperationId, Assert.Single(viewModel.Conflicts).OperationId);
    }

    [Fact]
    public async Task CancellingRegistrationPropagatesTheCommandTokenToSync()
    {
        CancellationToken? receivedToken = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, token) =>
        {
            receivedToken = token;
            return Task.Delay(Timeout.Infinite, token);
        }, new FeaturePresentationTests.TestDialogs(), _ => Task.FromResult<IReadOnlyList<SyncConflict>>([]),
            (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
            (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask);
        viewModel.TotpCode = "123456";
        using var cancellation = new CancellationTokenSource();

        var pending = viewModel.RegisterCommand.ExecuteAsync(cancellationToken: cancellation.Token);
        while (receivedToken is null) await Task.Yield();
        cancellation.Cancel();
        await pending;

        Assert.True(receivedToken.Value.IsCancellationRequested);
        Assert.Equal("", viewModel.TotpCode);
        Assert.False(viewModel.RegisterCommand.IsExecuting);
    }

    [Fact]
    public async Task KeepingTheRemoteVersionRequiresConfirmationAndRemovesOnlyTheChosenItem()
    {
        var operation = Guid.Parse("7f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? discarded = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Note, SyncOperationKind.Update)]),
            (id, _) => { discarded = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."));

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepLocal);
        await viewModel.KeepRemoteCommand.ExecuteAsync(item);

        Assert.Equal(operation, discarded);
        Assert.Empty(viewModel.Conflicts);
        Assert.Equal(1, dialogs.Confirmations);
        Assert.Contains("descartar", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CancellingKeepsTheConflictUntouched()
    {
        var operation = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = false };
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Entry, SyncOperationKind.Delete)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao repositório."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia chegar ao resolvedor."));

        await viewModel.LoadConflictsAsync();
        await viewModel.KeepRemoteCommand.ExecuteAsync(Assert.Single(viewModel.Conflicts));

        Assert.Single(viewModel.Conflicts);
    }

    [Fact]
    public async Task ADocumentConflictCanKeepTheRemoteVersionWithoutTouchingItsContent()
    {
        var operation = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d744");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? discarded = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Document, SyncOperationKind.Update)]),
            (id, _) => { discarded = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("Um documento não pode recifrar metadados sem o conteúdo."),
            (_, _) => throw new InvalidOperationException("Um documento não pode recifrar metadados sem o conteúdo."),
            (_, _) => throw new InvalidOperationException("Um documento não pode recifrar metadados sem o conteúdo."),
            (_, _) => throw new InvalidOperationException("Um documento não pode manter ambas as versões ainda."),
            (_, _) => throw new InvalidOperationException("Um documento não pode manter ambas as versões ainda."));

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.Equal("Documento", item.RecordType);
        Assert.True(item.CanKeepLocal);
        Assert.True(item.CanKeepBoth);
        await viewModel.KeepRemoteCommand.ExecuteAsync(item);

        Assert.Equal(operation, discarded);
        Assert.Empty(viewModel.Conflicts);
    }

    [Fact]
    public async Task KeepingTheLocalDocumentUpdateUsesTheDocumentResolver()
    {
        var operation = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d745");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Document, SyncOperationKind.Update)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (_, _) => throw new InvalidOperationException("A entrada não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A nota não devia chegar ao resolvedor."),
            (id, _) => { kept = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("Um documento não pode manter ambas as versões ainda."),
            (_, _) => throw new InvalidOperationException("Um documento não pode manter ambas as versões ainda."));

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepLocal);
        Assert.True(item.CanKeepBoth);
        await viewModel.KeepLocalCommand.ExecuteAsync(item);

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
        Assert.Contains("documento", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task KeepingTheLocalDocumentDeleteUsesTheDocumentResolverWithoutClaimingReciphering()
    {
        var operation = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d746");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Document, SyncOperationKind.Delete)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (_, _) => throw new InvalidOperationException("A entrada não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A nota não devia chegar ao resolvedor."),
            (id, _) => { kept = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("Um documento não pode manter ambas as versões ainda."),
            (_, _) => throw new InvalidOperationException("Um documento não pode manter ambas as versões ainda."));

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepLocal);
        await viewModel.KeepLocalCommand.ExecuteAsync(item);

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
        Assert.Contains("eliminação", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("recifrada", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task KeepingBothDocumentVersionsUsesTheDocumentResolver()
    {
        var operation = Guid.Parse("8f3c2b10-9a44-4d01-8c6e-2b5a10f9d747");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Document, SyncOperationKind.Update)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (_, _) => throw new InvalidOperationException("A entrada não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("A nota não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("O documento não devia manter apenas local."),
            (_, _) => throw new InvalidOperationException("A entrada não devia manter ambas."),
            (_, _) => throw new InvalidOperationException("A nota não devia manter ambas."),
            keepBothDocument: (id, _) => { kept = id; return Task.CompletedTask; });

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepBoth);
        await viewModel.KeepBothCommand.ExecuteAsync(item);

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
        Assert.Contains("documento", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task KeepingTheLocalEntryRequiresConfirmationAndQueuesItsResolution()
    {
        var operation = Guid.Parse("9f3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Entry, SyncOperationKind.Update)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (id, _) => { kept = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("A nota não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("O documento não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("Não devia manter ambas."),
            (_, _) => throw new InvalidOperationException("Não devia manter ambas."));

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepLocal);
        await viewModel.KeepLocalCommand.ExecuteAsync(item);

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
        Assert.Contains("recifrada", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task KeepingTheLocalNoteUsesTheNoteResolver()
    {
        var operation = Guid.Parse("af3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Note, SyncOperationKind.Update)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (_, _) => throw new InvalidOperationException("A entrada não devia chegar ao resolvedor."),
            (id, _) => { kept = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("O documento não devia chegar ao resolvedor."),
            (_, _) => throw new InvalidOperationException("Não devia manter ambas."),
            (_, _) => throw new InvalidOperationException("Não devia manter ambas."));

        await viewModel.LoadConflictsAsync();
        await viewModel.KeepLocalCommand.ExecuteAsync(Assert.Single(viewModel.Conflicts));

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
    }

    [Fact]
    public async Task KeepingBothVersionsIsOnlyAvailableForANonDeleteEntry()
    {
        var operation = Guid.Parse("bf3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Entry, SyncOperationKind.Update)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia manter local."),
            (_, _) => throw new InvalidOperationException("A escolha não devia manter local."),
            (_, _) => throw new InvalidOperationException("A escolha não devia manter local."),
            (id, _) => { kept = id; return Task.CompletedTask; },
            (_, _) => throw new InvalidOperationException("A nota não devia manter ambas."));

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepBoth);
        await viewModel.KeepBothCommand.ExecuteAsync(item);

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
        Assert.Contains("nova identidade", dialogs.LastConfirmMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task KeepingBothNoteVersionsUsesTheNoteResolver()
    {
        var operation = Guid.Parse("cf3c2b10-9a44-4d01-8c6e-2b5a10f9d743");
        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true };
        Guid? kept = null;
        var viewModel = new ServerEndpointViewModel(new EndpointStore(), _ => { }, (_, _, _) => Task.CompletedTask,
            dialogs, _ => Task.FromResult<IReadOnlyList<SyncConflict>>(
                [new SyncConflict(operation, VaultRecordType.Note, SyncOperationKind.Update)]),
            (_, _) => throw new InvalidOperationException("A escolha não devia usar o servidor."),
            (_, _) => throw new InvalidOperationException("A escolha não devia manter local."),
            (_, _) => throw new InvalidOperationException("A escolha não devia manter local."),
            (_, _) => throw new InvalidOperationException("A escolha não devia manter local."),
            (_, _) => throw new InvalidOperationException("A entrada não devia manter ambas."),
            (id, _) => { kept = id; return Task.CompletedTask; });

        await viewModel.LoadConflictsAsync();
        var item = Assert.Single(viewModel.Conflicts);
        Assert.True(item.CanKeepBoth);
        await viewModel.KeepBothCommand.ExecuteAsync(item);

        Assert.Equal(operation, kept);
        Assert.Empty(viewModel.Conflicts);
    }

    private sealed class EndpointStore : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DesktopServerEndpoint?>(null);
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
