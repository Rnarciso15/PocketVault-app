// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Collections.ObjectModel;
using PocketVault.Application.Accounts;
using PocketVault.Application.Sharing;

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
    private string _message = "A partilha direta entre contas é opcional e exige a conta ligada.";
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
            confirm: _ => _dialogs.ConfirmAsync("Bloquear este remetente apaga os convites dele que estão pendentes e impede novas partilhas. Continuar?", "Bloquear remetente", "Bloquear"));
        UnblockCommand = new AsyncRelayCommand((p, ct) => Run(() => _sharing.UnblockSenderAsync(((BlockedSenderRow)p!).AccountId, ct), ct), _ => CanUse);
        ViewCommand = new AsyncRelayCommand((p, ct) => ViewAsync(p as ReceivedShareRow, ct), _ => CanUse);
        HideCommand = new AsyncRelayCommand(_ => { Viewed = null; return Task.CompletedTask; });
        VerifySenderCommand = new AsyncRelayCommand((p, ct) => VerifySenderAsync(p as ReceivedShareRow, ct), _ => CanUse);
        RotateCommand = new AsyncRelayCommand((_, ct) => RotateAsync(ct), _ => !IsBusy && _isUnlocked() && _identityUnrecoverable,
            confirm: _ => _dialogs.ConfirmAsync("Criar uma nova identidade revoga as partilhas que enviaste e obriga os contactos a verificar-te de novo. Continuar?", "Nova identidade de partilha", "Criar"));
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
        ContactTrust.Verified => "Identidade verificada.",
        ContactTrust.Changed => "A identidade desta pessoa mudou desde a última verificação. Novas partilhas ficam bloqueadas até verificares de novo o número de segurança por outro canal.",
        ContactTrust.Unverified => "Antes da primeira partilha tens de verificar a identidade desta pessoa. O servidor não prova quem ela é.",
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
        catch (AccountCredentialRejectedException) { Message = "A ligação da conta expirou. Liga de novo a conta."; return false; }
        catch (AccountGatewayUnavailableException) { Message = "O serviço não está disponível. Tenta de novo mais tarde."; return false; }
        catch (PocketVault.Core.Vaults.VaultLockedException) { Message = "O cofre está bloqueado."; return false; }
        finally { IsBusy = false; NotifyCommands(); }
    }

    private static string Describe(string code) => code switch
    {
        "sharing-disabled" => "A partilha entre contas não está ativa neste servidor.",
        "invalid-code" => "O código de contacto não é válido.",
        "self" => "Esse código é o teu. Escolhe outra pessoa.",
        "contact-unavailable" => "Não foi possível encontrar essa pessoa.",
        "identity-mismatch" => "A identidade devolvida não corresponde ao código. Não foi confiada.",
        "contact-unverified" => "Verifica primeiro a identidade desta pessoa.",
        "identity-changed" => "A identidade desta pessoa mudou: verifica-a de novo antes de continuar.",
        "keys-outdated" => "As chaves mudaram desde o envio. Pede uma nova partilha.",
        "share-expired" => "Esta partilha expirou.",
        "share-invalid" => "Esta partilha não pôde ser aberta com segurança.",
        "storage-quota-exceeded" => "Sem espaço na quota da tua conta.",
        "sent-limit-reached" => "Atingiste o limite de partilhas ativas enviadas.",
        "recipient-unavailable" => "Esta pessoa não pode receber partilhas neste momento.",
        "account-not-linked" => "Liga primeiro a conta.",
        "identity-unavailable" => "A identidade de partilha não está disponível.",
        "key-version-conflict" => "A identidade mudou noutro dispositivo. Atualiza e tenta de novo.",
        _ => "Não foi possível concluir a ação."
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
            if (NeedsConsent) { Message = "Autoriza a partilha entre contas neste dispositivo para a usar."; return; }
            var state = await _sharing.EnsureIdentityAsync(ct).ConfigureAwait(true);
            _identityUnrecoverable = state == SharingIdentityState.Unrecoverable;
            Changed(nameof(NeedsRotation));
            if (_identityUnrecoverable) { Message = "Não foi possível recuperar a identidade de partilha neste cofre. Podes criar uma nova; as partilhas enviadas com a anterior serão revogadas."; return; }
            OwnCode = _sharing.OwnContactCode();
            await LoadListsAsync(ct).ConfigureAwait(true);
            Message = "Partilha pronta. Só partilhas diretas entre contas individuais; sem grupos.";
        }, ct).ConfigureAwait(true);
    }

    private async Task LoadListsAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        string StateOf(bool revoked, DateTimeOffset? expires, bool accepted) => revoked ? "Revogada" : expires <= now ? "Expirada" : accepted ? "Aceite" : "Pendente";
        string Expiry(DateTimeOffset? expires) => expires is { } e ? e.ToLocalTime().ToString("d", System.Globalization.CultureInfo.GetCultureInfo("pt-PT")) : "sem expiração";
        var received = await _sharing.ListReceivedAsync(ct).ConfigureAwait(true);
        var sent = await _sharing.ListSentAsync(ct).ConfigureAwait(true);
        var blocked = await _sharing.ListBlockedAsync(ct).ConfigureAwait(true);
        Received.Clear(); Sent.Clear(); Blocked.Clear();
        foreach (var share in received)
        {
            var state = StateOf(false, share.ExpiresUtc, share.AcceptedUtc is not null);
            Received.Add(new ReceivedShareRow(share, $"Conta {Short(share.Envelope.OwnerAccountId)}", state, Expiry(share.ExpiresUtc), state == "Pendente", state == "Aceite"));
        }
        foreach (var share in sent)
        {
            var state = StateOf(share.State == "revoked", share.ExpiresUtc, share.AcceptedUtc is not null);
            Sent.Add(new SentShareRow(share, $"Conta {Short(share.RecipientAccountId)}", state, Expiry(share.ExpiresUtc), state is "Pendente" or "Aceite"));
        }
        foreach (var id in blocked) Blocked.Add(new BlockedSenderRow(id, $"Conta {Short(id)}"));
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
            Message = Status.State == DesktopAccountState.Online ? "Partilha autorizada neste dispositivo." : "Não foi possível autorizar a partilha.";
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
        if (entry is null) { Message = "Seleciona primeiro a credencial a partilhar (em Entradas)."; return; }
        var contact = Contact;
        if (!await _dialogs.ConfirmAsync($"Vais partilhar «{entry.Name}» (utilizador e palavra-passe) com a conta {Short(contact.Identity.AccountId)}. A pessoa poderá ver e usar a credencial. Podes revogar a partilha, mas não podes apagar cópias que a pessoa já tenha feito.", "Partilhar credencial", "Partilhar").ConfigureAwait(true)) return;
        await GuardAsync(async () =>
        {
            await _sharing.ShareCredentialAsync(entry, contact, 30, ct).ConfigureAwait(true);
            Message = "Partilha enviada (expira em 30 dias). Fica pendente até a pessoa a aceitar.";
            await LoadListsAsync(ct).ConfigureAwait(true);
        }, ct).ConfigureAwait(true);
    }

    private async Task AcceptAsync(ReceivedShareRow? row, CancellationToken ct)
    {
        if (row is null) return;
        await GuardAsync(async () =>
        {
            var sender = await _sharing.LookupSenderAsync(row.SenderId, ct).ConfigureAwait(true);
            if (sender.Trust != ContactTrust.Verified) { Message = sender.Trust == ContactTrust.Changed ? Describe("identity-changed") : "Verifica o remetente antes de aceitar (número de segurança ou código)."; Contact = sender; return; }
            await _sharing.AcceptAsync(row.ShareId, ct).ConfigureAwait(true);
            await LoadListsAsync(ct).ConfigureAwait(true);
        }, ct).ConfigureAwait(true);
    }

    private async Task VerifySenderAsync(ReceivedShareRow? row, CancellationToken ct)
    {
        if (row is null) return;
        await GuardAsync(async () => { Contact = await _sharing.LookupSenderAsync(row.SenderId, ct).ConfigureAwait(true); ConfirmChecked = false; Message = "Compara o número de segurança com a pessoa, por outro canal."; }, ct).ConfigureAwait(true);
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
        Message = "A partilha direta entre contas é opcional e exige a conta ligada.";
        NotifyCommands();
    }
}
