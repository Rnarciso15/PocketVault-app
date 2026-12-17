// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.IO;
using PocketVault.Application.Recovery;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

/// <summary>Apresenta o kit sem o persistir nem o copiar para outro suporte.</summary>
public sealed class RecoveryKitViewModel : ObservableViewModel, IDisposable
{
    private readonly RecoveryKitService _service;
    private readonly Func<IVaultSession?> _session;
    private readonly Action<string> _status;
    private readonly IRecoveryKitRequirementStore? _requirement;
    private readonly IRecoveryKitFileSaver? _fileSaver;
    private readonly IRecoveryKitPrinter? _printer;
    private readonly Func<DateTimeOffset> _now;
    private bool _setupRequired;
    private bool _acknowledged;
    private bool _verifying;
    private string _savedFileName = "";
    private string _fileMessage = "";
    private string _verifyCode = "";
    private RecoveryKitPreparation? _preparation;
    private VaultRecoverySession? _recovery;
    private string _recoveryCode = "";
    private string _confirmation = "";
    private string _password = "";
    private string _newPassword = "";
    private string _newPasswordConfirmation = "";
    private string _inputCode = "";
    private string _message = "";
    private bool _hasKit;
    private bool _recoveryComplete;

    public RecoveryKitViewModel(RecoveryKitService service, Func<IVaultSession?> session, Action<string> status,
        IRecoveryKitRequirementStore? requirement = null, IRecoveryKitFileSaver? fileSaver = null, Func<DateTimeOffset>? now = null, IRecoveryKitPrinter? printer = null)
    {
        _printer = printer;
        _requirement = requirement;
        _fileSaver = fileSaver;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        PrepareCommand = new AsyncRelayCommand(_ => PrepareAsync(), _ => _session()?.IsUnlocked == true && _preparation is null && !string.IsNullOrEmpty(Password));
        ConfirmCommand = new AsyncRelayCommand(_ => ConfirmAsync(), _ => _preparation is not null && (!string.IsNullOrWhiteSpace(Confirmation) || AllGroupsEntered) && Acknowledged && !string.IsNullOrEmpty(Password));
        PrintCommand = new AsyncRelayCommand(_ => PrintAsync(), _ => _preparation is not null && _printer is not null);
        SaveToFileCommand = new AsyncRelayCommand(_ => SaveToFileAsync(), _ => _preparation is not null && _fileSaver is not null);
        VerifyCommand = new AsyncRelayCommand(_ => VerifyAsync(), _ => HasKit && !string.IsNullOrWhiteSpace(VerifyCode) && _session()?.IsUnlocked == true);
        CancelCommand = new AsyncRelayCommand(_ => { ClearPreparation(); return Task.CompletedTask; }, _ => _preparation is not null);
        BeginRecoveryCommand = new AsyncRelayCommand(_ => BeginRecoveryAsync(), _ => !string.IsNullOrWhiteSpace(InputCode) && _recovery is null);
        CompleteRecoveryCommand = new AsyncRelayCommand(_ => CompleteAsync(), _ => _recovery is not null && !string.IsNullOrEmpty(NewPassword) && NewPassword == NewPasswordConfirmation);
        ConfirmRecoveryCommand = new AsyncRelayCommand(_ => ConfirmRecoveryAsync(), _ => _recovery is not null && IsShowingCode && !string.IsNullOrWhiteSpace(Confirmation) && Acknowledged);
        CancelRecoveryCommand = new AsyncRelayCommand(_ => { ClearRecovery(); return Task.CompletedTask; }, _ => _recovery is not null);
    }

    public string RecoveryCode { get => _recoveryCode; private set => Set(ref _recoveryCode, value); }
    public string Confirmation { get => _confirmation; set { if (Set(ref _confirmation, value ?? "")) ConfirmCommand.NotifyCanExecuteChanged(); } }
    public string Password { get => _password; set { if (Set(ref _password, value ?? "")) { PrepareCommand.NotifyCanExecuteChanged(); ConfirmCommand.NotifyCanExecuteChanged(); } } }
    public string NewPassword { get => _newPassword; set { if (Set(ref _newPassword, value ?? "")) CompleteRecoveryCommand.NotifyCanExecuteChanged(); } }
    public string NewPasswordConfirmation { get => _newPasswordConfirmation; set { if (Set(ref _newPasswordConfirmation, value ?? "")) CompleteRecoveryCommand.NotifyCanExecuteChanged(); } }
    public string InputCode { get => _inputCode; set { if (Set(ref _inputCode, value ?? "")) BeginRecoveryCommand.NotifyCanExecuteChanged(); } }
    /// <summary>
    /// Declaração da pessoa («confirmo que guardei o kit»). É uma declaração, não uma prova: o PocketVault não consegue
    /// verificar onde o código ficou guardado nem se esse local é seguro, e a interface não o afirma.
    /// </summary>
    public bool Acknowledged { get => _acknowledged; set { if (Set(ref _acknowledged, value)) { ConfirmCommand.NotifyCanExecuteChanged(); ConfirmRecoveryCommand.NotifyCanExecuteChanged(); } } }
    /// <summary>Verdadeiro enquanto um cofre novo ainda não concluiu o kit: a interface mostra o passo obrigatório e não o deixa fechar.</summary>
    public bool IsSetupRequired { get => _setupRequired; private set { if (Set(ref _setupRequired, value)) { Changed(nameof(CanDismiss)); Changed(nameof(ShowReminder)); } } }
    public bool CanDismiss => !IsSetupRequired;
    public bool CanSaveToFile => _fileSaver is not null;
    public bool CanPrint => _printer is not null;

    /// <summary>Aviso mostrado ao lado do botão: imprimir é opcional e o que acontece depois do diálogo já não é da aplicação.</summary>
    public const string PrintWarning = "Imprimir envia o código para a fila de impressão do Windows. Usa uma impressora tua e local; evita impressoras partilhadas ou na nuvem, e não guardes a impressão em PDF.";

    // Verificação curta mas real: três dos 13 grupos do código, sorteados com CSPRNG a cada tentativa. A ativação continua a
    // passar pelo mesmo percurso criptográfico (ConfirmPreparationAsync com o código completo, que o cofre verifica).
    private const int GroupCount = 13;
    private const int GroupsAsked = 3;
    private int[] _positions = [];
    private readonly string[] _groupInputs = ["", "", ""];
    private string _printMessage = "";

    /// <summary>Os grupos pedidos agora, por ordem crescente e a partir de 1 (nunca inclui o prefixo PVKR1).</summary>
    public IReadOnlyList<int> VerificationPositions => _positions;
    public string VerificationPrompt => _positions.Length == 0 ? "" : $"Para confirmar que o copiaste bem, escreve os grupos {_positions[0]}, {_positions[1]} e {_positions[2]} (de {GroupCount}).";
    public string GroupInput1 { get => _groupInputs[0]; set => SetGroup(0, value); }
    public string GroupInput2 { get => _groupInputs[1]; set => SetGroup(1, value); }
    public string GroupInput3 { get => _groupInputs[2]; set => SetGroup(2, value); }
    public bool AllGroupsEntered => _positions.Length == GroupsAsked && _groupInputs.All(g => Normalise(g).Length == 4);
    public string PrintMessage { get => _printMessage; private set => Set(ref _printMessage, value); }
    public AsyncRelayCommand PrintCommand { get; }

    private void SetGroup(int index, string? value)
    {
        value ??= "";
        if (_groupInputs[index] == value) return;
        _groupInputs[index] = value;
        Changed(index switch { 0 => nameof(GroupInput1), 1 => nameof(GroupInput2), _ => nameof(GroupInput3) });
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private static string Normalise(string text)
    {
        var buffer = new StringBuilder(4);
        foreach (var c in text) if (c is not ('-' or ' ' or '\t')) buffer.Append(char.ToUpperInvariant(c));
        return buffer.ToString();
    }

    /// <summary>Sorteia três posições distintas entre 1 e 13, sem enviesamento de módulo (<see cref="RandomNumberGenerator.GetInt32(int,int)"/>).</summary>
    private void DrawPositions()
    {
        var chosen = new SortedSet<int>();
        while (chosen.Count < GroupsAsked) chosen.Add(RandomNumberGenerator.GetInt32(1, GroupCount + 1));
        _positions = [.. chosen];
        for (var i = 0; i < _groupInputs.Length; i++) _groupInputs[i] = "";
        Changed(nameof(VerificationPositions)); Changed(nameof(VerificationPrompt));
        Changed(nameof(GroupInput1)); Changed(nameof(GroupInput2)); Changed(nameof(GroupInput3));
    }

    private bool GroupsMatch(string code)
    {
        // PVKR1-XXXX-...: o primeiro bloco é o prefixo; os grupos contam-se a partir de 1 depois dele.
        var parts = code.Split('-');
        if (parts.Length != GroupCount + 1) return false;
        var ok = true;
        for (var i = 0; i < GroupsAsked; i++)
        {
            var expected = Encoding.UTF8.GetBytes(Normalise(parts[_positions[i]]));
            var given = Encoding.UTF8.GetBytes(Normalise(_groupInputs[i]));
            ok &= CryptographicOperations.FixedTimeEquals(expected, given);
            CryptographicOperations.ZeroMemory(expected); CryptographicOperations.ZeroMemory(given);
        }
        return ok;
    }
    /// <summary>Só o nome do ficheiro (nunca a pasta completa) para a interface; o caminho não é guardado.</summary>
    public string SavedFileName { get => _savedFileName; private set { if (Set(ref _savedFileName, value)) Changed(nameof(HasSavedFile)); } }
    public bool HasSavedFile => SavedFileName.Length != 0;
    public string FileMessage { get => _fileMessage; private set => Set(ref _fileMessage, value); }
    public string VerifyCode { get => _verifyCode; set { if (Set(ref _verifyCode, value ?? "")) VerifyCommand.NotifyCanExecuteChanged(); } }
    public bool IsVerifying { get => _verifying; private set => Set(ref _verifying, value); }
    /// <summary>Diagnóstico sem segredos: só o nome do tipo da última exceção engolida (nunca a mensagem, que pode citar caminhos).</summary>
    public string LastFailure { get; private set; } = "";
    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool HasKit { get => _hasKit; private set { if (Set(ref _hasKit, value)) Changed(nameof(ShowReminder)); } }

    private bool _reminderDismissed;

    /// <summary>
    /// Aviso discreto para um cofre que já existia e continua sem kit: aparece em cada sessão até haver kit, nunca bloqueia nada e
    /// «Agora não» só o esconde até ao próximo desbloqueio. Nunca aparece durante o passo obrigatório de um cofre novo.
    /// </summary>
    public bool ShowReminder => _requirement is not null && !HasKit && !IsSetupRequired && !_reminderDismissed && _session()?.IsUnlocked == true;

    public void DismissReminder() { _reminderDismissed = true; Changed(nameof(ShowReminder)); }
    public bool IsPreparing => _preparation is not null && RecoveryCode.Length == 0;
    public bool IsShowingCode => RecoveryCode.Length != 0;
    public bool IsRecovering => _recovery is not null;
    public bool IsSettingNewPassword => IsRecovering && !IsShowingCode;
    public bool IsRecoveryComplete { get => _recoveryComplete; private set => Set(ref _recoveryComplete, value); }
    public bool ShowRecoveryCodeEntry => !IsRecovering && !IsRecoveryComplete;

    public AsyncRelayCommand SaveToFileCommand { get; }
    public AsyncRelayCommand VerifyCommand { get; }
    public AsyncRelayCommand PrepareCommand { get; }
    public AsyncRelayCommand ConfirmCommand { get; }
    public AsyncRelayCommand CancelCommand { get; }
    public AsyncRelayCommand BeginRecoveryCommand { get; }
    public AsyncRelayCommand CompleteRecoveryCommand { get; }
    public AsyncRelayCommand ConfirmRecoveryCommand { get; }
    public AsyncRelayCommand CancelRecoveryCommand { get; }

    public async Task RefreshAsync()
    {
        try { HasKit = (await _service.ReadStateAsync()).Kit is not null; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Message = "Não foi possível ler o estado do kit."; }
        NotifyCommands();
    }

    public void NotifySessionChanged() { _reminderDismissed = false; Changed(nameof(ShowReminder)); NotifyCommands(); }

    /// <summary>
    /// Chamado depois de um desbloqueio: um cofre novo (ou cuja marca de «kit pendente» ainda existe) sem kit ativo exige o
    /// passo do kit. Um cofre que já tem kit limpa a marca. Um cofre antigo sem marca nunca é bloqueado por aqui.
    /// </summary>
    public void EvaluateSetupRequirement(bool vaultCreatedThisSession)
    {
        // Sem armazenamento da marca (nenhum ecrã o liga, p.ex. testes de outras páginas) o passo não existe; a composição real passa-o sempre.
        if (_requirement is null) return;
        if (HasKit) { SafeClear(); IsSetupRequired = false; return; }
        var pending = vaultCreatedThisSession;
        try { pending |= _requirement?.IsPending() == true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (!pending) { IsSetupRequired = false; return; }
        // Se a marca não puder ser gravada, o passo continua obrigatório nesta sessão; só não regressa depois de fechar a aplicação.
        try { _requirement?.MarkPending(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        IsSetupRequired = true;
        Message = "Antes de usares o cofre, cria e guarda o kit de recuperação.";
        NotifyCommands();
    }

    private void SafeClear()
    {
        try { _requirement?.Clear(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task PrepareAsync()
    {
        byte[]? password = null;
        try
        {
            password = Encoding.UTF8.GetBytes(Password);
            _preparation = await _service.BeginPreparationAsync(_session() ?? throw new VaultLockedException(), password);
            RecoveryCode = _preparation.RecoveryCode;
            DrawPositions();
            Message = "Guarda este código fora do PocketVault. Depois confirma-o para ativar o kit.";
            Changed(nameof(IsPreparing)); Changed(nameof(IsShowingCode));
            _status("O código de recuperação está visível apenas durante esta preparação.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Message = "Não foi possível preparar o kit. Confirma a palavra-passe e se o cofre é local."; ClearPreparation(); }
        finally { if (password is not null) CryptographicOperations.ZeroMemory(password); Password = ""; }
        NotifyCommands();
    }

    private async Task ConfirmAsync()
    {
        byte[]? password = null;
        try
        {
            password = Encoding.UTF8.GetBytes(Password);
            var preparation = _preparation ?? throw new InvalidOperationException();
            var useGroups = string.IsNullOrWhiteSpace(Confirmation);
            if (useGroups && !GroupsMatch(preparation.RecoveryCode))
            {
                // Não diz qual dos grupos falhou nem qual é o certo; as posições mudam para não se poder ir tentando um a um.
                DrawPositions();
                Message = "Os grupos não coincidem com o código. Confirma que o copiaste sem erros e escreve os novos grupos pedidos.";
                return;
            }
            var proof = useGroups ? preparation.RecoveryCode : Confirmation;
            var confirmed = await _service.ConfirmPreparationAsync(preparation, GetAccessSession(), proof.AsMemory(), password);
            if (!confirmed) { Message = "O código não coincide. Introduz o código apresentado."; return; }
            HasKit = true; Message = "Kit de recuperação ativado. Guarda-o fora deste dispositivo.";
            SafeClear(); IsSetupRequired = false;
            ClearPreparation();
        }
        catch (VaultLockedException) when (_session()?.IsUnlocked == true)
        {
            // A preparação caducou (10 minutos): já não pode ser confirmada e o código mostrado nunca chegou a ser ativado.
            Message = "O tempo para confirmar este código acabou. Gera um código novo e descarta o anterior: nunca foi ativado.";
            ClearPreparation();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastFailure = ex.GetType().Name;
            // Password errada, falha de disco ou outra causa recuperável: o código mostrado continua válido e o cofre manteve o estado
            // anterior. Deitá-lo fora obrigava a gerar outro e deixava um ficheiro já guardado com um código que nunca seria ativado.
            Message = "Não foi possível ativar o kit. O cofre manteve o estado anterior. Confirma a palavra-passe principal e tenta outra vez, ou gera outro código. (Diagnóstico: " + LastFailure + ")";
        }
        finally { if (password is not null) CryptographicOperations.ZeroMemory(password); Password = ""; }
        NotifyCommands();
    }

    // O serviço aceita IVaultSession; este acesso apenas confirma que a sessão viva ainda existe.
    private IVaultSession GetAccessSession() => _session() ?? throw new VaultLockedException();

    private async Task BeginRecoveryAsync()
    {
        try
        {
            _recovery = await _service.BeginRecoveryAsync(InputCode.AsMemory());
            InputCode = ""; Message = "Define uma nova palavra-passe principal. A recuperação não abre o cofre nesta sessão.";
            Changed(nameof(IsRecovering));
            Changed(nameof(IsSettingNewPassword));
            Changed(nameof(ShowRecoveryCodeEntry));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { InputCode = ""; Message = "Não foi possível recuperar. Confirma o código e usa uma cópia compatível do cofre."; }
        NotifyCommands();
    }

    private async Task CompleteAsync()
    {
        byte[]? password = null;
        try
        {
            if (NewPassword != NewPasswordConfirmation) { Message = "As palavras-passe não coincidem."; return; }
            password = Encoding.UTF8.GetBytes(NewPassword);
            _preparation = await _service.PrepareCompletionAsync(_recovery ?? throw new VaultLockedException(), password);
            RecoveryCode = _preparation.RecoveryCode;
            Message = "Guarda o novo código fora do PocketVault e confirma-o para concluir.";
            Changed(nameof(IsShowingCode));
            Changed(nameof(IsSettingNewPassword));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Message = "Não foi possível preparar a nova palavra-passe."; ClearRecovery(); }
        finally { if (password is not null) CryptographicOperations.ZeroMemory(password); NewPassword = ""; NewPasswordConfirmation = ""; }
        NotifyCommands();
    }

    private async Task ConfirmRecoveryAsync()
    {
        try
        {
            var done = await _service.CompleteRecoveryAsync(_recovery ?? throw new VaultLockedException(),
                _preparation ?? throw new VaultLockedException(), Confirmation.AsMemory());
            if (!done) { Message = "O código não coincide. Introduz o código apresentado."; return; }
            HasKit = true; SafeClear(); IsSetupRequired = false;
            Message = "Palavra-passe e kit atualizados. Desbloqueia com a nova palavra-passe e volta a inscrever os fatores de segurança.";
            ClearPreparation(); ClearRecovery();
            IsRecoveryComplete = true;
            Changed(nameof(IsRecoveryComplete));
            Changed(nameof(ShowRecoveryCodeEntry));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Message = "Não foi possível concluir a recuperação. O estado atual do cofre foi preservado."; ClearPreparation(); ClearRecovery(); }
        finally { NotifyCommands(); }
    }

    private void ClearPreparation()
    {
        _preparation?.Dispose(); _preparation = null; RecoveryCode = ""; Confirmation = "";
        _positions = []; for (var i = 0; i < _groupInputs.Length; i++) _groupInputs[i] = "";
        Changed(nameof(VerificationPositions)); Changed(nameof(VerificationPrompt)); Changed(nameof(GroupInput1)); Changed(nameof(GroupInput2)); Changed(nameof(GroupInput3));
        Acknowledged = false; SavedFileName = ""; FileMessage = ""; PrintMessage = "";
        Changed(nameof(IsPreparing)); Changed(nameof(IsShowingCode)); NotifyCommands();
    }
    private void ClearRecovery()
    {
        _recovery?.Dispose(); _recovery = null; InputCode = ""; NewPassword = ""; NewPasswordConfirmation = "";
        Changed(nameof(IsRecovering)); Changed(nameof(IsSettingNewPassword)); Changed(nameof(ShowRecoveryCodeEntry)); NotifyCommands();
    }
    public void ClearSensitiveState() { ClearPreparation(); ClearRecovery(); Password = ""; VerifyCode = ""; IsRecoveryComplete = false; Changed(nameof(IsRecoveryComplete)); Changed(nameof(ShowRecoveryCodeEntry)); }
    private void NotifyCommands()
    {
        PrepareCommand.NotifyCanExecuteChanged(); ConfirmCommand.NotifyCanExecuteChanged(); CancelCommand.NotifyCanExecuteChanged();
        BeginRecoveryCommand.NotifyCanExecuteChanged(); CompleteRecoveryCommand.NotifyCanExecuteChanged(); CancelRecoveryCommand.NotifyCanExecuteChanged();
        ConfirmRecoveryCommand.NotifyCanExecuteChanged(); SaveToFileCommand.NotifyCanExecuteChanged(); VerifyCommand.NotifyCanExecuteChanged(); PrintCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Guarda o kit num ficheiro escolhido. Falhar ou cancelar nunca fecha o passo: a pessoa pode repetir, escolher outro local ou transcrever à mão.</summary>
    private async Task SaveToFileAsync()
    {
        if (_preparation is null || _fileSaver is null) return;
        try
        {
            var result = await _fileSaver.SaveAsync(RecoveryKitDocument.Build(_preparation.RecoveryCode, _now()));
            switch (result.Outcome)
            {
                case RecoveryKitFileOutcome.Saved:
                    SavedFileName = System.IO.Path.GetFileName(result.Path ?? "");
                    FileMessage = "Ficheiro gravado e lido de volta com êxito. Confirma que o mantiveste fora deste computador; o PocketVault não consegue verificar onde ele está.";
                    break;
                case RecoveryKitFileOutcome.Cancelled:
                    FileMessage = "Não foi guardado nenhum ficheiro. Podes tentar de novo ou transcrever o código à mão.";
                    break;
                default:
                    SavedFileName = "";
                    FileMessage = result.Message ?? "Não foi possível guardar o ficheiro. Tenta outro local.";
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { SavedFileName = ""; FileMessage = "Não foi possível guardar o ficheiro. Tenta outro local ou transcreve o código à mão."; }
    }

    /// <summary>Imprime o kit pelo diálogo do Windows. Cancelar ou falhar não fecha o passo; nada é gravado pela aplicação.</summary>
    private async Task PrintAsync()
    {
        if (_preparation is null || _printer is null) return;
        try
        {
            var result = await _printer.PrintAsync(RecoveryKitDocument.Build(_preparation.RecoveryCode, _now()));
            PrintMessage = result.Outcome switch
            {
                RecoveryKitPrintOutcome.Printed => "Enviado para a impressora. Guarda o papel fora deste computador e destrói qualquer cópia que não precises.",
                RecoveryKitPrintOutcome.Cancelled => "Nada foi impresso. Podes tentar de novo ou guardar o código num ficheiro.",
                _ => result.Message ?? "Não foi possível imprimir. Podes guardar o código num ficheiro ou escrevê-lo à mão.",
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { PrintMessage = "Não foi possível imprimir. Podes guardar o código num ficheiro ou escrevê-lo à mão."; }
    }

    /// <summary>Confirma que o código guardado ainda abre o kit ativo. Não altera o cofre nem substitui chaves.</summary>
    private async Task VerifyAsync()
    {
        IsVerifying = true;
        try
        {
            var session = _session() ?? throw new VaultLockedException();
            var ok = await _service.VerifyActiveKitAsync(session, VerifyCode.AsMemory());
            Message = ok
                ? "O código corresponde ao kit ativo deste cofre. Não foi alterado nada."
                : "O código não corresponde ao kit ativo. Confirma que copiaste o código completo; se perdeste o kit, renova-o abaixo.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Message = "Não foi possível verificar o kit agora. O cofre não foi alterado."; }
        finally { VerifyCode = ""; IsVerifying = false; }
    }
    public void Dispose() => ClearSensitiveState();
}
