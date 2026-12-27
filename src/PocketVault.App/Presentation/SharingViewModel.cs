// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using PocketVault.Application.Accounts;
using PocketVault.Application.Sharing;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public sealed record ReceivedShareRow(RemoteReceivedShare Share, string From, string State, string Expires, bool IsPending, bool IsAccepted)
{
    public Guid ShareId => Share.Envelope.ShareId;
    public Guid SenderId => Share.Envelope.OwnerAccountId;
}

public sealed record SentShareRow(RemoteSentShare Share, string To, string State, string Expires, bool CanRevoke)
{
    public Guid ShareId => Share.ShareId;
}

public sealed record BlockedSenderRow(Guid AccountId, string Label);

/// <summary>
/// Partilha direta de credenciais entre contas (ADR-0100): partilhar, recebidos, enviados, aceitar, rejeitar, revogar, verificar,
/// bloquear. Sem grupos, famílias nem edição colaborativa. Toda a criptografia está no <see cref="DesktopSharingService"/>; esta classe
/// só apresenta estado e erros sanitizados (nunca conteúdo, chaves nem códigos nos registos). Fica inerte sem conta ligada com o âmbito próprio.
/// </summary>
public sealed class SharingViewModel : ObservableViewModel
{
    private readonly DesktopSharingService _sharing;
    private readonly DesktopAccountService _accounts;
    private readonly Func<SharedCredential?> _selectedEntry;
    private readonly IUiDialogService _dialogs;
    private readonly Func<bool> _isUnlocked;
    private DesktopAccountStatus _status = new(DesktopAccountState.NotLinked, null, null);
    private string _message = Loc.Get("Sharing_APartilhaDiretaEntreContas");
    private string _ownCode = "";
    private string _contactCode = "";
    private ContactInfo? _contact;
    private bool _confirmChecked;
    private SharedCredential? _viewed;
    private bool _isBusy;
    private bool _identityUnrecoverable;

    public SharingViewModel(DesktopSharingService sharing, DesktopAccountService accounts, Func<SharedCredential?> selectedEntry, IUiDialogService dialogs, Func<bool> isUnlocked)
    {
        _sharing = sharing; _accounts = accounts; _selectedEntry = selectedEntry; _dialogs = dialogs; _isUnlocked = isUnlocked;
        RefreshCommand = new AsyncRelayCommand((_, ct) => RefreshAsync(ct), _ => !IsBusy && _isUnlocked());
        AuthorizeCommand = new AsyncRelayCommand((_, ct) => AuthorizeAsync(ct), _ => !IsBusy && _accounts is not null);
        FindContactCommand = new AsyncRelayCommand((_, ct) => FindContactAsync(ct), _ => CanUse && ContactCode.Length > 0);
        ConfirmContactCommand = new AsyncRelayCommand((_, ct) => ConfirmContactAsync(ct), _ => CanUse && Contact is not null && ConfirmChecked);
        ShareSelectedCommand = new AsyncRelayCommand((_, ct) => ShareSelectedAsync(ct), _ => CanUse && Contact?.Trust == ContactTrust.Verified);
        AcceptCommand = new AsyncRelayCommand((p, ct) => AcceptAsync(p as ReceivedShareRow, ct), _ => CanUse);
        DeclineCommand = new AsyncRelayCommand((p, ct) => Run(() => _sharing.DeclineAsync(((ReceivedShareRow)p!).ShareId, ct), ct), _ => CanUse);
        RevokeCommand = new AsyncRelayCommand((p, ct) => Run(() => _sharing.RevokeAsync(((SentShareRow)p!).ShareId, ct), ct), _ => CanUse);
        BlockCommand = new AsyncRelayCommand((p, ct) => Run(() => _sharing.BlockSenderAsync(((ReceivedShareRow)p!).SenderId, ct), ct), _ => CanUse,
            confirm: _ => _dialogs.ConfirmAsync(Loc.Get("Sharing_BloquearEsteRemetenteApagaOs"), Loc.Get("Sharing_BloquearRemetente"), Loc.Get("Main_Bloquear")));
        UnblockCommand = new AsyncRelayCommand((p, ct) => Run(() => _sharing.UnblockSenderAsync(((BlockedSenderRow)p!).AccountId, ct), ct), _ => CanUse);
        ViewCommand = new AsyncRelayCommand((p, ct) => ViewAsync(p as ReceivedShareRow, ct), _ => CanUse);
        HideCommand = new AsyncRelayCommand(_ => { Viewed = null; return Task.CompletedTask; });
        VerifySenderCommand = new AsyncRelayCommand((p, ct) => VerifySenderAsync(p as ReceivedShareRow, ct), _ => CanUse);
        RotateCommand = new AsyncRelayCommand((_, ct) => RotateAsync(ct), _ => !IsBusy && _isUnlocked() && _identityUnrecoverable,
            confirm: _ => _dialogs.ConfirmAsync(Loc.Get("Sharing_CriarUmaNovaIdentidadeRevoga"), Loc.Get("Sharing_NovaIdentidadeDePartilha"), Loc.Get("Sharing_Criar")));
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand AuthorizeCommand { get; }
    public AsyncRelayCommand FindContactCommand { get; }
    public AsyncRelayCommand ConfirmContactCommand { get; }
    public AsyncRelayCommand ShareSelectedCommand { get; }
    public AsyncRelayCommand AcceptCommand { get; }
    public AsyncRelayCommand DeclineCommand { get; }
    public AsyncRelayCommand RevokeCommand { get; }
    public AsyncRelayCommand BlockCommand { get; }
    public AsyncRelayCommand UnblockCommand { get; }
    public AsyncRelayCommand ViewCommand { get; }
    public AsyncRelayCommand HideCommand { get; }
    public AsyncRelayCommand VerifySenderCommand { get; }
    public AsyncRelayCommand RotateCommand { get; }

    public ObservableCollection<ReceivedShareRow> Received { get; } = [];
    public ObservableCollection<SentShareRow> Sent { get; } = [];
    public ObservableCollection<BlockedSenderRow> Blocked { get; } = [];

    public string Message { get => _message; private set => Set(ref _message, value); }
    public string OwnCode { get => _ownCode; private set { if (Set(ref _ownCode, value)) Changed(nameof(HasOwnCode)); } }
    public bool HasOwnCode => OwnCode.Length > 0;
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) Changed(nameof(CanUse)); } }
    public bool IsLinked => _status.State == DesktopAccountState.Online && _status.Profile is not null;
    public bool CanUse => !IsBusy && _sharing.IsReady;
    public bool NeedsConsent => _accounts is not null && !(IsLinked && _status.Profile!.CanShare);
    public bool NeedsRotation => _identityUnrecoverable;
    public string ContactCode { get => _contactCode; set { if (Set(ref _contactCode, value.Trim())) Changed(nameof(CanFind)); } }
    public bool CanFind => ContactCode.Length > 0;
    public ContactInfo? Contact { get => _contact; private set { if (Set(ref _contact, value)) { Changed(nameof(HasContact)); Changed(nameof(ContactStatus)); Changed(nameof(SafetyNumber)); Changed(nameof(NeedsVerification)); Changed(nameof(ContactChanged)); } } }
    public bool HasContact => Contact is not null;
    public string SafetyNumber => Contact?.SafetyNumber ?? "";
    public bool NeedsVerification => Contact is { Trust: not ContactTrust.Verified };
    public bool ContactChanged => Contact is { Trust: ContactTrust.Changed };
    public string ContactStatus => Contact?.Trust switch
    {
        ContactTrust.Verified => Loc.Get("Sharing_IdentidadeVerificada"),
        ContactTrust.Changed => Loc.Get("Sharing_AIdentidadeDestaPessoaMudou"),
        ContactTrust.Unverified => Loc.Get("Sharing_AntesDaPrimeiraPartilhaTens"),
        _ => ""
    };
    public bool ConfirmChecked { get => _confirmChecked; set => Set(ref _confirmChecked, value); }
    public SharedCredential? Viewed { get => _viewed; private set { if (Set(ref _viewed, value)) Changed(nameof(HasViewed)); } }
    public bool HasViewed => Viewed is not null;

    public DesktopAccountStatus Status { get => _status; private set { _status = value; Changed(); Changed(nameof(IsLinked)); Changed(nameof(NeedsConsent)); } }

    private static string Short(Guid id) => id.ToString("N")[..8] + "…";

    private async Task<bool> GuardAsync(Func<Task> work, CancellationToken ct)
    {
        IsBusy = true;
        try { await work().ConfigureAwait(true); return true; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (SharingException error) { Message = Describe(error.Code); return false; }
        catch (AccountCredentialRejectedException) { Message = Loc.Get("Sharing_ALigacaoDaContaExpirou"); return false; }
        catch (AccountGatewayUnavailableException) { Message = Loc.Get("Sharing_OServicoNaoEstaDisponivel"); return false; }
        catch (PocketVault.Core.Vaults.VaultLockedException) { Message = Loc.Get("Sharing_OCofreEstaBloqueado"); return false; }
        finally { IsBusy = false; NotifyCommands(); }
    }

    private static string Describe(string code) => code switch
    {
        "sharing-disabled" => Loc.Get("Sharing_APartilhaEntreContasNao"),
        "vault-not-account" => Loc.Get("Sharing_OCofreAbertoNaoEOda"),
        "invalid-code" => Loc.Get("Sharing_OCodigoDeContactoNao"),
        "self" => Loc.Get("Sharing_EsseCodigoEOTeu"),
        "contact-unavailable" => Loc.Get("Sharing_NaoFoiPossivelEncontrarEssa"),
        "identity-mismatch" => Loc.Get("Sharing_AIdentidadeDevolvidaNaoCorresponde"),
        "contact-unverified" => Loc.Get("Sharing_VerificaPrimeiroAIdentidadeDesta"),
        "identity-changed" => Loc.Get("Sharing_AIdentidadeDestaPessoaMudou2"),
        "keys-outdated" => Loc.Get("Sharing_AsChavesMudaramDesdeO"),
        "share-expired" => Loc.Get("Sharing_EstaPartilhaExpirou"),
        "share-invalid" => Loc.Get("Sharing_EstaPartilhaNaoPodeSer"),
        "storage-quota-exceeded" => Loc.Get("Sharing_SemEspacoNaQuotaDa"),
        "sent-limit-reached" => Loc.Get("Sharing_AtingisteOLimiteDePartilhas"),
        "recipient-unavailable" => Loc.Get("Sharing_EstaPessoaNaoPodeReceber"),
        "account-not-linked" => Loc.Get("Sharing_LigaPrimeiroAConta"),
        "identity-unavailable" => Loc.Get("Sharing_AIdentidadeDePartilhaNao"),
        "key-version-conflict" => Loc.Get("Sharing_AIdentidadeMudouNoutroDispositivo"),
        _ => Loc.Get("Sharing_NaoFoiPossivelConcluirA")
    };

    private void NotifyCommands()
    {
        Changed(nameof(CanUse));
        foreach (var command in new[] { RefreshCommand, AuthorizeCommand, FindContactCommand, ConfirmContactCommand, ShareSelectedCommand, AcceptCommand, DeclineCommand, RevokeCommand, BlockCommand, UnblockCommand, ViewCommand, VerifySenderCommand, RotateCommand })
            command.NotifyCanExecuteChanged();
    }

    private LoadingGate? _listGate;
    private LoadingGate ListLoading => _listGate ??= new LoadingGate(() => Changed(nameof(ShowListSkeleton)));
    /// <summary>Esqueleto das listas de partilhas enquanto a leitura passa de ~150 ms.</summary>
    public bool ShowListSkeleton => ListLoading.IsVisible && Received.Count == 0 && Sent.Count == 0;

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (!_isUnlocked()) return;
        using var skeleton = ListLoading.Begin();
        await GuardAsync(async () =>
        {
            Status = await _accounts.LoadAsync(ct).ConfigureAwait(true);
            if (NeedsConsent) { Message = Loc.Get("Sharing_AutorizaAPartilhaEntreContas"); return; }
            var state = await _sharing.EnsureIdentityAsync(ct).ConfigureAwait(true);
            _identityUnrecoverable = state == SharingIdentityState.Unrecoverable;
            Changed(nameof(NeedsRotation));
            if (_identityUnrecoverable) { Message = Loc.Get("Sharing_NaoFoiPossivelRecuperarA"); return; }
            OwnCode = _sharing.OwnContactCode();
            await LoadListsAsync(ct).ConfigureAwait(true);
            Message = Loc.Get("Sharing_PartilhaProntaSoPartilhasDiretas");
        }, ct).ConfigureAwait(true);
    }

    private async Task LoadListsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        string StateOf(bool revoked, DateTimeOffset? expires, bool accepted) => revoked ? Loc.Get("Sharing_Revogada") : expires <= now ? Loc.Get("Sharing_Expirada") : accepted ? Loc.Get("Sharing_Aceite") : Loc.Get("Sharing_Pendente");
        // Os botões decidem-se pelos dados, nunca pelo texto traduzido do estado.
        bool Open(DateTimeOffset? expires) => expires is null || expires > now;
        string Expiry(DateTimeOffset? expires) => expires is { } e ? e.ToLocalTime().ToString("d", System.Globalization.CultureInfo.GetCultureInfo("pt-PT")) : Loc.Get("Sharing_SemExpiracao");
        var received = await _sharing.ListReceivedAsync(ct).ConfigureAwait(true);
        var sent = await _sharing.ListSentAsync(ct).ConfigureAwait(true);
        var blocked = await _sharing.ListBlockedAsync(ct).ConfigureAwait(true);
        Received.Clear(); Sent.Clear(); Blocked.Clear();
        foreach (var share in received)
        {
            var state = StateOf(false, share.ExpiresUtc, share.AcceptedUtc is not null);
            Received.Add(new ReceivedShareRow(share, Loc.Get("Sharing_Conta0", Short(share.Envelope.OwnerAccountId)), state, Expiry(share.ExpiresUtc), Open(share.ExpiresUtc) && share.AcceptedUtc is null, Open(share.ExpiresUtc) && share.AcceptedUtc is not null));
        }
        foreach (var share in sent)
        {
            var state = StateOf(share.State == "revoked", share.ExpiresUtc, share.AcceptedUtc is not null);
            Sent.Add(new SentShareRow(share, Loc.Get("Sharing_Conta0", Short(share.RecipientAccountId)), state, Expiry(share.ExpiresUtc), share.State != "revoked" && Open(share.ExpiresUtc)));
        }
        foreach (var id in blocked) Blocked.Add(new BlockedSenderRow(id, Loc.Get("Sharing_Conta0", Short(id))));
    }

    private async Task Run(Func<Task<bool>> action, CancellationToken ct)
    {
        await GuardAsync(async () => { await action().ConfigureAwait(true); await LoadListsAsync(ct).ConfigureAwait(true); }, ct).ConfigureAwait(true);
    }

    private async Task AuthorizeAsync(CancellationToken ct)
    {
        await GuardAsync(async () =>
        {
            var current = await _accounts.LoadAsync(ct).ConfigureAwait(true);
            Status = await _accounts.LinkWithSharingAsync(Environment.MachineName, current.Profile?.CanWriteProfilePhoto == true, ct).ConfigureAwait(true);
            Message = Status.State == DesktopAccountState.Online ? Loc.Get("Sharing_PartilhaAutorizadaNesteDispositivo") : Loc.Get("Sharing_NaoFoiPossivelAutorizarA");
        }, ct).ConfigureAwait(true);
        if (IsLinked && !NeedsConsent) await RefreshAsync(ct).ConfigureAwait(true);
    }

    private async Task FindContactAsync(CancellationToken ct)
    {
        Contact = null; ConfirmChecked = false;
        await GuardAsync(async () => { Contact = await _sharing.LookupContactAsync(ContactCode, ct).ConfigureAwait(true); Message = ""; }, ct).ConfigureAwait(true);
    }

    private async Task ConfirmContactAsync(CancellationToken ct)
    {
        if (Contact is null) return;
        await GuardAsync(async () =>
        {
            await _sharing.ConfirmContactAsync(Contact.Identity, ct).ConfigureAwait(true);
            Contact = await _sharing.LookupSenderAsync(Contact.Identity.AccountId, ct).ConfigureAwait(true);
            ConfirmChecked = false;
        }, ct).ConfigureAwait(true);
    }

    private async Task ShareSelectedAsync(CancellationToken ct)
    {
        if (Contact is null) return;
        var entry = _selectedEntry();
        if (entry is null) { Message = Loc.Get("Sharing_SelecionaPrimeiroACredencialA"); return; }
        var contact = Contact;
        if (!await _dialogs.ConfirmAsync(Loc.Get("Sharing_VaisPartilhar0UtilizadorE", entry.Name, Short(contact.Identity.AccountId)), Loc.Get("Sharing_PartilharCredencial"), Loc.Get("Sharing_Partilhar")).ConfigureAwait(true)) return;
        await GuardAsync(async () =>
        {
            await _sharing.ShareCredentialAsync(entry, contact, 30, ct).ConfigureAwait(true);
            Message = Loc.Get("Sharing_PartilhaEnviadaExpiraEm30");
            await LoadListsAsync(ct).ConfigureAwait(true);
        }, ct).ConfigureAwait(true);
    }

    private async Task AcceptAsync(ReceivedShareRow? row, CancellationToken ct)
    {
        if (row is null) return;
        await GuardAsync(async () =>
        {
            var sender = await _sharing.LookupSenderAsync(row.SenderId, ct).ConfigureAwait(true);
            if (sender.Trust != ContactTrust.Verified) { Message = sender.Trust == ContactTrust.Changed ? Describe("identity-changed") : Loc.Get("Sharing_VerificaORemetenteAntesDe"); Contact = sender; return; }
            await _sharing.AcceptAsync(row.ShareId, ct).ConfigureAwait(true);
            await LoadListsAsync(ct).ConfigureAwait(true);
        }, ct).ConfigureAwait(true);
    }

    private async Task VerifySenderAsync(ReceivedShareRow? row, CancellationToken ct)
    {
        if (row is null) return;
        await GuardAsync(async () => { Contact = await _sharing.LookupSenderAsync(row.SenderId, ct).ConfigureAwait(true); ConfirmChecked = false; Message = Loc.Get("Sharing_ComparaONumeroDeSeguranca"); }, ct).ConfigureAwait(true);
    }

    private async Task ViewAsync(ReceivedShareRow? row, CancellationToken ct)
    {
        if (row is null) return;
        await GuardAsync(async () => { Viewed = await _sharing.OpenAsync(row.Share, ct).ConfigureAwait(true); }, ct).ConfigureAwait(true);
    }

    private async Task RotateAsync(CancellationToken ct) =>
        await GuardAsync(async () =>
        {
            await _sharing.RotateIdentityAsync(ct).ConfigureAwait(true);
            _identityUnrecoverable = false; Changed(nameof(NeedsRotation));
            OwnCode = _sharing.OwnContactCode();
            await LoadListsAsync(ct).ConfigureAwait(true);
        }, ct).ConfigureAwait(true);

    /// <summary>Ao bloquear o cofre: as privadas, as listas e qualquer credencial aberta deixam de existir em memória.</summary>
    public void Lock()
    {
        _sharing.Lock();
        Viewed = null; Contact = null; ConfirmChecked = false; ContactCode = ""; OwnCode = "";
        Received.Clear(); Sent.Clear(); Blocked.Clear();
        _identityUnrecoverable = false;
        Message = Loc.Get("Sharing_APartilhaDiretaEntreContas");
        NotifyCommands();
    }
}
