// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Vaults;
using PocketVault.Core.Vaults;
using PocketVault.Core.Documents;
using PocketVault.Sync;
using System.Net.Http;

namespace PocketVault.App;

/// <summary>Raiz de composição do transporte Desktop; nenhum endereço ou bearer fica retido pelo shell.</summary>
internal sealed class DesktopSyncRuntimeFactory
{
    private readonly IVaultRepository _repository;
    private readonly VaultSyncCredentialStore _credentials;
    private readonly IDesktopServerEndpointStore _endpoints;
    private readonly DesktopSyncRegistrationService _registration;
    private readonly IDocumentContentStore _documentContents;
    private readonly VaultDocumentService _documents;
    private readonly PocketVault.Application.Backups.IPostCommitBackupScheduler? _postCommitBackup;

    public DesktopSyncRuntimeFactory(IVaultRepository repository, VaultSyncCredentialStore credentials,
        IDesktopServerEndpointStore endpoints, PocketVault.Application.Accounts.DesktopAccountService account,
        IDocumentContentStore documentContents, VaultDocumentService documents,
        PocketVault.Application.Backups.IPostCommitBackupScheduler? postCommitBackup = null)
    {
        _repository = repository;
        _credentials = credentials;
        _endpoints = endpoints;
        _documentContents = documentContents ?? throw new ArgumentNullException(nameof(documentContents));
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _postCommitBackup = postCommitBackup;
        ArgumentNullException.ThrowIfNull(account);
        // O registo é autorizado pela ligação da conta deste computador (token de dispositivo, já guardado com DPAPI).
        _registration = new DesktopSyncRegistrationService(credentials, account.GetCurrentCredentialAsync,
            async cancellationToken => { _ = await account.LoadAsync(cancellationToken).ConfigureAwait(false); });
    }

    public async Task<DesktopSyncRuntime> CreateAsync(IVaultSession session, CancellationToken cancellationToken = default)
    {
        var endpoint = await _endpoints.LoadAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("O endereço do PocketVault Server não está configurado.");
        var header = await session.RunAsync(token => _repository.ReadHeaderAsync(token), cancellationToken).ConfigureAwait(false);
        var credentials = new SessionSyncCredentialProvider(_credentials, session);
        var client = SyncHttpClientFactory.Create(endpoint.Address, credentials);
        var changes = new SyncRemoteBatchReader(new SyncChangeReader(client));
        var upload = new DocumentContentSyncUploadService(_documentContents, new SyncDocumentContentClient(client));
        var download = new DocumentContentSyncDownloadService(_documentContents, new SyncDocumentContentClient(client));
        var preflight = new DocumentSyncOutboxPreflightService(_repository, _documents, upload);
        var push = new SyncOutboxPushService(_repository, new SyncOutboxSender(_repository, new SyncRecordWriter(client)), preflight, _postCommitBackup);
        var pull = new SyncRemotePullService(_repository, changes,
            new DocumentSyncRemoteContentPreflightService(_documents, download, _documentContents), _postCommitBackup);
        var recovery = new SyncSnapshotRecoveryService(_repository,
            new SyncSnapshotRecoveryDownloadService(new SyncSnapshotReader(client), changes),
            new DocumentSyncRemoteContentPreflightService(_documents, download, _documentContents));
        return new DesktopSyncRuntime(header.VaultId, client, new SyncCycleService(push, pull), recovery);
    }

    public async Task RegisterAsync(IVaultSession session, string displayName, string code,
        CancellationToken cancellationToken = default)
    {
        var endpoint = await _endpoints.LoadAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("O endereço do PocketVault Server não está configurado.");
        using var client = new SyncDesktopRegistrationClient(endpoint.Address);
        await _registration.RegisterAsync(session, client, displayName, code, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Peças de uma única ronda; descartar fecha o transporte e não contém token.</summary>
public sealed class DesktopSyncRuntime : IDisposable
{
    private readonly HttpClient _client;

    // O HttpClient é um detalhe da raiz de composição. A superfície que chega ao shell contém
    // apenas os casos de uso e nunca deixa uma primitiva de rede atravessar a fronteira da App.
    internal DesktopSyncRuntime(Guid vaultId, HttpClient client, SyncCycleService cycle,
        SyncSnapshotRecoveryService recovery)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(cycle);
        ArgumentNullException.ThrowIfNull(recovery);
        VaultId = vaultId;
        _client = client;
        Cycle = cycle;
        Recovery = recovery;
    }

    public Guid VaultId { get; }
    public SyncCycleService Cycle { get; }
    public SyncSnapshotRecoveryService Recovery { get; }
    public void Dispose() => _client.Dispose();
}
