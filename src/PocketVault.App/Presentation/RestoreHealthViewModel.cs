// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using System.Collections.ObjectModel;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>De onde vem a marca de restauro incompleto. Interface porque o serviço concreto precisa de sessão, coordenador e base de dados.</summary>
public interface IRestoreHealthGateway
{
    Task<VaultRestoreHealth?> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Recalcula. Só escreve quando alguma coisa se resolveu.</summary>
    Task<VaultRestoreHealth?> RecalculateAsync(CancellationToken cancellationToken = default);
}

/// <summary>O aviso que fica depois de um restauro parcial, sem botão para desaparecer.</summary>
/// <remarks>
/// Aparece depois do desbloqueio e é <b>recalculado</b>, nunca limpo: só sai quando o conteúdo aparecer ou o documento for
/// apagado (esconder o aviso deixaria o cofre a referenciar ficheiros ausentes com o alarme desligado). Duas linhas e uma ação.
/// </remarks>
public sealed class RestoreHealthViewModel : ObservableViewModel
{
    private readonly IRestoreHealthGateway _gateway;
    private readonly IUiDialogService _dialogs;
    private readonly Action<string> _status;
    private VaultRestoreHealth? _health;
    private int _generation;

    public RestoreHealthViewModel(IRestoreHealthGateway gateway, IUiDialogService dialogs, Action<string> status)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        ShowMissingCommand = new AsyncRelayCommand(_ => ShowMissingAsync(), _ => IsIncomplete);
    }

    public ObservableCollection<MissingDocument> Missing { get; } = [];

    public bool IsIncomplete => _health is { } health && health.MissingDocuments.Count > 0;

    public int MissingCount => _health?.MissingDocuments.Count ?? 0;

    public string Headline => MissingCount == 1
        ? Loc.Get("RestoreHealth_RestauroIncompletoFalta1Documento")
        : Loc.Get("RestoreHealth_RestauroIncompletoFaltam0Documentos", MissingCount);

    public string Detail => Loc.Get("RestoreHealth_OsFicheirosDestesDocumentosNao");

    public AsyncRelayCommand ShowMissingCommand { get; }

    /// <summary>Corre ao desbloquear. Recalcula primeiro, mostra o que sobrar.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        var generation = Interlocked.Increment(ref _generation);
        try
        {
            var health = await _gateway.RecalculateAsync(cancellationToken);
            if (generation == Volatile.Read(ref _generation)) Apply(health);
        }
        catch (OperationCanceledException) { }
        catch (VaultLockedException) { }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or VaultFormatException)
        {
            if (generation != Volatile.Read(ref _generation)) return;
            _status(Loc.Get("RestoreHealth_NaoFoiPossivelVerificarO"));
        }
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _health = null;
        Missing.Clear();
        Notify();
    }

    private async Task ShowMissingAsync()
    {
        if (_health is null) return;
        await _dialogs.ShowMissingDocumentsAsync(_health.MissingDocuments, _health.BackupId, _health.RestoredUtc);
    }

    private void Apply(VaultRestoreHealth? health)
    {
        _health = health;
        Missing.Clear();
        foreach (var missing in health?.MissingDocuments ?? []) Missing.Add(missing);
        Notify();
    }

    private void Notify()
    {
        Changed(nameof(IsIncomplete));
        Changed(nameof(MissingCount));
        Changed(nameof(Headline));
        ShowMissingCommand.NotifyCanExecuteChanged();
    }
}
