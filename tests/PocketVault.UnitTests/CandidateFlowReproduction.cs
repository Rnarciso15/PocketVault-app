// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Backups;
using PocketVault.Infrastructure.Backups;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.App;
using PocketVault.App.Presentation;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Documents;
using PocketVault.Core.Notes;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Infrastructure.Security;
using PocketVault.Application.Vaults;
using Xunit.Abstractions;

namespace PocketVault.UnitTests;

/// <summary>
/// Os fluxos relatados como avariados, corridos de ponta a ponta contra ficheiros reais.
/// </summary>
/// <remarks>
/// <para>Sem duplos: a pilha do <c>App.xaml.cs</c> (SQLite, AES-GCM, sessão, coordenador, o
/// <c>VaultDocumentGateway</c> verdadeiro) numa pasta temporária; só falta o XAML.</para>
///
/// <para><b>Reiniciar a aplicação</b> é descartar a instalação e construir outra sobre a mesma pasta
/// (separa estado em memória de estado em disco).</para>
/// </remarks>
public sealed class CandidateFlowReproduction(ITestOutputHelper output) : IDisposable
{
    private static readonly byte[] Password = "palavra-passe-do-cofre-descartavel"u8.ToArray();
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".repro", Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Aceitar «ativar Documentos» ativa, importa o ficheiro, e não volta a perguntar — nem na
    /// importação seguinte, nem depois de bloquear, nem depois de reiniciar a aplicação.
    /// </summary>
    [Fact]
    public async Task AcceptingTheActivationImportsTheFileAndNeverAsksAgain()
    {
        await using (var install = await LiveInstall.CreateAsync(_root))
        {
            var page = install.DocumentsPage(out var dialogs, out var picker);
            picker.ImportPath = SyntheticFile("contrato.pdf", 12_000);
            dialogs.Confirm = true;
            dialogs.MasterPassword = "palavra-passe-do-cofre-descartavel";

            await page.RefreshAsync();
            Assert.False(page.IsActivated);

            await page.ImportCommand.ExecuteAsync(null);

            output.WriteLine($"1a importacao : perguntas={dialogs.Confirmations} palavras-passe={dialogs.PasswordPrompts} ativado={page.IsActivated}");
            output.WriteLine($"                estado: {string.Join(" | ", page.Statuses)}");
            Assert.Equal(1, dialogs.Confirmations);
            Assert.Equal(1, dialogs.PasswordPrompts);
            Assert.True(page.IsActivated, "A ativação tem de ficar refletida na página.");
            Assert.Single(page.Items);
            Assert.Equal("contrato.pdf", page.Items[0].FileName);

            picker.ImportPath = SyntheticFile("recibo.pdf", 3_000);
            await page.ImportCommand.ExecuteAsync(null);
            output.WriteLine($"2a importacao : perguntas={dialogs.Confirmations} documentos={page.Items.Count}");
            Assert.Equal(1, dialogs.Confirmations);
            Assert.Equal(2, page.Items.Count);

            await install.LockAsync();
            await install.UnlockAsync(Password);
            var afterUnlock = install.DocumentsPage(out var dialogs2, out _);
            await afterUnlock.RefreshAsync();
            output.WriteLine($"apos unlock   : ativado={afterUnlock.IsActivated} documentos={afterUnlock.Items.Count} perguntas={dialogs2.Confirmations}");
            Assert.True(afterUnlock.IsActivated);
            Assert.Equal(0, dialogs2.Confirmations);
            Assert.Equal(2, afterUnlock.Items.Count);
        }

        await using (var restarted = await LiveInstall.OpenAsync(_root, Password))
        {
            var page = restarted.DocumentsPage(out var dialogs, out _);
            await page.RefreshAsync();
            output.WriteLine($"apos reinicio : ativado={page.IsActivated} documentos={page.Items.Count} perguntas={dialogs.Confirmations} esquema={SchemaVersionOf(restarted.DatabasePath)}");
            Assert.True(page.IsActivated, "A ativação tem de sobreviver a um reinício.");
            Assert.Equal(0, dialogs.Confirmations);
            Assert.Equal(2, page.Items.Count);
            Assert.Equal(2, SchemaVersionOf(restarted.DatabasePath));
        }
    }

    /// <summary>A password errada não ativa nada, di-lo em diálogo, e o cofre fica onde estava.</summary>
    [Fact]
    public async Task AWrongMasterPasswordLeavesTheVaultOnSchemaOneAndSaysSoInADialog()
    {
        await using var install = await LiveInstall.CreateAsync(_root);
        var page = install.DocumentsPage(out var dialogs, out var picker);
        picker.ImportPath = SyntheticFile("contrato.pdf", 4_000);
        dialogs.Confirm = true;
        dialogs.MasterPassword = "esta-nao-e-a-palavra-passe";

        await page.ImportCommand.ExecuteAsync(null);

        output.WriteLine($"palavra-passe errada: dialogos={dialogs.Informations} mensagem: {dialogs.LastInformMessage}");
        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("palavra-passe principal não está certa", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.False(page.IsActivated);
        Assert.Empty(page.Items);
        Assert.Equal(1, SchemaVersionOf(install.DatabasePath));
    }

    /// <summary>
    /// O bloqueio automático a disparar com o diálogo da password aberto: dito, e não engolido.
    /// </summary>
    /// <remarks>
    /// Contra o cofre verdadeiro: a sessão é mesmo bloqueada com o pedido da password pendente, como o `DispatcherTimer` faz.
    /// </remarks>
    [Fact]
    public async Task ALockWhileThePasswordDialogIsOpenIsReportedAndNotSwallowed()
    {
        await using var install = await LiveInstall.CreateAsync(_root);
        var page = install.DocumentsPage(out var dialogs, out var picker);
        picker.ImportPath = SyntheticFile("contrato.pdf", 4_000);
        dialogs.Confirm = true;
        dialogs.MasterPassword = "palavra-passe-do-cofre-descartavel";
        dialogs.WhileAskingForPassword = install.LockAsync;

        await page.ImportCommand.ExecuteAsync(null);

        output.WriteLine($"auto-lock      : dialogos={dialogs.Informations} mensagem: {dialogs.LastInformMessage}");
        Assert.Equal(1, dialogs.Informations);
        Assert.Contains("bloqueado durante a operação", dialogs.LastInformMessage!, StringComparison.Ordinal);
        Assert.Equal(1, dialogs.PasswordPrompts);
        Assert.Equal(1, SchemaVersionOf(install.DatabasePath));
    }

    /// <summary>Recusar a pergunta não ativa, não importa, e não pede password nenhuma.</summary>
    [Fact]
    public async Task DecliningTheActivationImportsNothing()
    {
        await using var install = await LiveInstall.CreateAsync(_root);
        var page = install.DocumentsPage(out var dialogs, out var picker);
        picker.ImportPath = SyntheticFile("contrato.pdf", 4_000);
        dialogs.Confirm = false;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal(0, dialogs.PasswordPrompts);
        Assert.False(page.IsActivated);
        Assert.Empty(page.Items);
        Assert.Equal(1, SchemaVersionOf(install.DatabasePath));
    }

    /// <summary>Cancelar o pedido da password é igual a recusar: nada acontece.</summary>
    [Fact]
    public async Task CancellingThePasswordPromptChangesNothing()
    {
        await using var install = await LiveInstall.CreateAsync(_root);
        var page = install.DocumentsPage(out var dialogs, out var picker);
        picker.ImportPath = SyntheticFile("contrato.pdf", 4_000);
        dialogs.Confirm = true;
        dialogs.MasterPassword = null;

        await page.ImportCommand.ExecuteAsync(null);

        Assert.False(page.IsActivated);
        Assert.Empty(page.Items);
        Assert.Equal(1, SchemaVersionOf(install.DatabasePath));
    }

    /// <summary>Um cofre sem TOTP inscrito não pede código. É esta a resposta ao «não pediu».</summary>
    [Fact]
    public async Task AVaultWithoutTotpDoesNotAskForACode()
    {
        await using var install = await LiveInstall.CreateAsync(_root);
        Assert.False(await install.Totp.IsEnrolledAsync(install.Session));
        Assert.False(await install.Totp.IsVerificationRequiredAsync(install.Session));
    }

    /// <summary>
    /// Um cofre <b>com</b> TOTP pede código num processo novo, e a confiança local não o mascara.
    /// </summary>
    /// <remarks>
    /// A confiança que dispensa o código vive num <c>InMemoryDeviceTrustStore</c> com nonce por processo: um serviço novo não confia em ninguém.
    /// </remarks>
    [Fact]
    public async Task AVaultWithTotpAsksAgainAfterARestart()
    {
        await using (var install = await LiveInstall.CreateAsync(_root))
        {
            var enrolment = await install.Totp.BeginEnrolmentAsync(install.Session);
            var code = Totp.Compute(enrolment.Secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), enrolment.Parameters);
            Assert.True(await install.Totp.ConfirmEnrolmentAsync(install.Session, enrolment, code));
            Assert.False(await install.Totp.IsVerificationRequiredAsync(install.Session),
                "Acabou de confirmar: nesta sessão já está verificado.");
        }

        await using (var restarted = await LiveInstall.OpenAsync(_root, Password))
        {
            Assert.True(await restarted.Totp.IsEnrolledAsync(restarted.Session), "O segredo tem de estar no cofre.");
            Assert.True(await restarted.Totp.IsVerificationRequiredAsync(restarted.Session),
                "Um processo novo não pode herdar a confiança do anterior.");
            output.WriteLine("TOTP          : inscrito, e pede codigo outra vez depois de reiniciar");
        }
    }

    /// <summary>As notas sobrevivem a bloquear, desbloquear e reiniciar.</summary>
    [Fact]
    public async Task NotesSurviveLockUnlockAndRestart()
    {
        await using (var install = await LiveInstall.CreateAsync(_root))
        {
            await install.Notes.CreateNoteAsync(install.Session,
                new Note(Guid.Empty, "reunião", "corpo **sintético**", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
            Assert.Single(await install.Notes.ReadNotesAsync(install.Session));

            await install.LockAsync();
            await install.UnlockAsync(Password);
            Assert.Single(await install.Notes.ReadNotesAsync(install.Session));
        }

        await using (var restarted = await LiveInstall.OpenAsync(_root, Password))
        {
            var notes = await restarted.Notes.ReadNotesAsync(restarted.Session);
            output.WriteLine($"notas         : {notes.Count} depois de reiniciar, titulo «{notes[0].Title}»");
            Assert.Single(notes);
            Assert.Equal("reunião", notes[0].Title);
            Assert.Equal("corpo **sintético**", notes[0].Content);
        }
    }

    /// <summary>Um cofre sem notas lê-se como vazio, e isso não é uma falha de carregamento.</summary>
    [Fact]
    public async Task AVaultWithNoNotesReadsAsEmptyAndNotAsAnError()
    {
        await using var install = await LiveInstall.CreateAsync(_root);
        Assert.Empty(await install.Notes.ReadNotesAsync(install.Session));
    }

    /// <summary>
    /// Restaurar pela página, com o bloqueio verdadeiro pelo meio, e as entradas a aterrar.
    /// </summary>
    /// <remarks>
    /// <para>Um `.pvbak` de um cofre esquema 1 restaurado para um cofre descartável com outra password, pela
    /// `BackupsViewModel` e pelo `VaultRestoreService` reais, com um `lockVault` que, como o `ShellViewModel`,
    /// bloqueia <b>e</b> limpa esta página.</para>
    ///
    /// <para>O defeito vivia na junta (limpar a página cancelava o token que o serviço recebia a seguir); um
    /// duplo de bloqueio que não faz nada não o encontrava.</para>
    /// </remarks>
    [Fact]
    public async Task ABackupRestoresThroughThePageWithTheRealLockInTheMiddle()
    {
        var penPassword = "palavra-passe-do-cofre-real"u8.ToArray();
        string backupName;

        await using (var pen = await LiveInstall.CreateAsync(Path.Combine(_root, "pen"), penPassword))
        {
            await pen.AddEntryAsync("conta-um");
            await pen.AddEntryAsync("conta-dois");
            await pen.AddEntryAsync("conta-tres");
            backupName = (await new PocketVault.Infrastructure.Backups.SqliteBackupService(pen.DatabasePath, pen.BackupDirectory).CreateAsync()).FileName;
            Directory.CreateDirectory(Path.Combine(_root, "descartavel", "backups"));
            File.Copy(Path.Combine(pen.BackupDirectory, backupName),
                Path.Combine(Path.Combine(_root, "descartavel", "backups"), backupName));
        }

        await using var throwaway = await LiveInstall.CreateAsync(Path.Combine(_root, "descartavel"), Password);
        await throwaway.AddEntryAsync("lixo-do-cofre-descartavel");

        var dialogs = new FeaturePresentationTests.TestDialogs { Confirm = true, MasterPassword = "palavra-passe-do-cofre-real" };
        var page = throwaway.BackupsPage(dialogs);

        await page.RefreshAsync();
        Assert.Contains(page.Items, item => item.FileName == backupName);
        page.Select(backupName);

        await page.RestoreCommand.ExecuteAsync(null);

        output.WriteLine($"restauro pela pagina: {page.LastStatus}");
        Assert.DoesNotContain("cancelado", page.LastStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("restaurada", page.LastStatus, StringComparison.OrdinalIgnoreCase);
        Assert.False(throwaway.IsUnlocked, "O restauro bloqueia o cofre no fim.");

        // A prova: o cofre que aterrou abre com a password da cópia e traz as entradas dela.
        await throwaway.UnlockAsync(penPassword);
        var names = await throwaway.ReadEntryNamesAsync();
        output.WriteLine($"entradas apos restauro: {string.Join(", ", names)}");
        Assert.Equal(["conta-dois", "conta-tres", "conta-um"], names.Order());
        Assert.DoesNotContain("lixo-do-cofre-descartavel", names);

        // E ficou a cópia dos dados anteriores, que é a promessa do diálogo de confirmação.
        Assert.Contains(Directory.GetFiles(throwaway.BackupDirectory, "pre-restore-*.pvbak"), _ => true);
    }

    private string SyntheticFile(string name, int bytes)
    {
        var directory = Path.Combine(_root, "origem");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        var payload = new byte[bytes];
        RandomNumberGenerator.Fill(payload);
        File.WriteAllBytes(path, payload);
        return path;
    }

    private static long SchemaVersionOf(string databasePath)
    {
        SqliteConnection.ClearAllPools();
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT schema_version FROM vault_header;";
        return Convert.ToInt64(command.ExecuteScalar());
    }

    /// <summary>A pilha do <c>App.xaml.cs</c> apontada a uma pasta.</summary>
    private sealed class LiveInstall : IAsyncDisposable
    {
        private static readonly ICryptoService Crypto = new AesGcmCryptoService();
        private static readonly IKeyDerivationService Derivation = new CheapDerivation();

        private readonly PocketVault.Application.Lifecycle.ApplicationOperationCoordinator _operations = new();
        private readonly VaultSessionManager _sessions;
        private readonly SessionDocumentService _documentService;
        private readonly TemporaryOpenStore _temporary;
        private readonly MfaVaultService _mfa;
        private readonly SessionVaultService _entries;

        public string DatabasePath { get; }
        public string ContentRoot { get; }
        public string BackupDirectory { get; }
        public IVaultSession Session { get; private set; } = null!;
        public bool IsUnlocked => _sessions.Current?.IsUnlocked == true;
        public SessionTotpService Totp { get; }
        public SessionNoteService Notes { get; }

        private LiveInstall(string root)
        {
            var data = Path.Combine(root, "data");
            Directory.CreateDirectory(data);
            DatabasePath = Path.Combine(data, "vault.db");
            ContentRoot = Path.Combine(data, "documents");
            BackupDirectory = Path.Combine(root, "backups");
            Directory.CreateDirectory(BackupDirectory);

            var repository = new SqliteVaultRepository(DatabasePath);
            var recovery = new RecoveryKeyService();
            var security = new VaultSecurityService(repository, Derivation, Crypto, new MfaKeyDerivationService(), recovery);
            var vaults = new VaultService(repository, Derivation, Crypto);
            _mfa = new MfaVaultService(vaults, repository, Derivation, security, recovery);
            _sessions = new VaultSessionManager(vaults);
            _entries = new SessionVaultService(vaults, _operations);
            Totp = new SessionTotpService(repository, security, new SystemClock());
            Notes = new SessionNoteService(new VaultNoteService(repository, Crypto), _operations);
            _temporary = new TemporaryOpenStore(Path.Combine(data, ".open"));
            _documentService = new SessionDocumentService(
                new VaultDocumentService(repository, new DocumentContentStore(ContentRoot, Crypto), Crypto, new PocketVault.Infrastructure.Documents.FileDocumentExportWriter()),
                DocumentActivationFactory.Create(repository, Derivation, Crypto, ContentRoot), _operations);
        }

        public static async Task<LiveInstall> CreateAsync(string root) => await CreateAsync(root, Password);

        public static async Task<LiveInstall> CreateAsync(string root, byte[] password)
        {
            var install = new LiveInstall(root);
            await install._mfa.CreateWithRecoveryAsync(password);
            await install.UnlockAsync(password);
            return install;
        }

        public Task AddEntryAsync(string name) =>
            _entries.CreateEntryAsync(Session,
                new LoginEntry(Guid.NewGuid(), name, "utilizador", "segredo-sintetico", "", "", null, [], false, 0));

        public async Task<string[]> ReadEntryNamesAsync() =>
            [.. (await _entries.ReadEntriesAsync(Session)).Select(entry => entry.Name)];

        /// <summary>A página de cópias verdadeira, com o bloqueio que o shell faz.</summary>
        public BackupsPageHarness BackupsPage(FeaturePresentationTests.TestDialogs dialogs)
        {
            var backups = new PocketVault.Infrastructure.Backups.SqliteBackupService(DatabasePath, BackupDirectory);
            var coordinator = new VaultRestoreCoordinator(
                new PocketVault.Infrastructure.Backups.VaultRestoreService(DatabasePath, ContentRoot, BackupDirectory, Derivation, Crypto),
                BackupDirectory);
            return new BackupsPageHarness(backups, coordinator, dialogs, () => IsUnlocked, LockAsync);
        }

        public static async Task<LiveInstall> OpenAsync(string root, byte[] password)
        {
            var install = new LiveInstall(root);
            await install.UnlockAsync(password);
            return install;
        }

        public async Task UnlockAsync(byte[] password) => Session = await _sessions.UnlockAsync(password);
        public Task LockAsync() => _sessions.LockAsync();

        /// <summary>A página de Documentos ligada ao cofre verdadeiro.</summary>
        public TestPage DocumentsPage(out FeaturePresentationTests.TestDialogs dialogs, out RecordingPicker picker)
        {
            dialogs = new FeaturePresentationTests.TestDialogs();
            picker = new RecordingPicker();
            return new TestPage(new VaultDocumentGateway(_documentService, _temporary, new NoLauncher(), () => Session),
                picker, dialogs);
        }

        public async ValueTask DisposeAsync()
        {
            await _sessions.DisposeAsync();
            SqliteConnection.ClearAllPools();
        }
    }

    internal sealed class TestPage
    {
        private readonly List<string> _statuses = [];
        private readonly DocumentsViewModel _page;

        public TestPage(IDocumentGateway gateway, IDocumentFilePicker picker, IUiDialogService dialogs) =>
            _page = new DocumentsViewModel(gateway, picker, dialogs, _statuses.Add, () => true);

        public IReadOnlyList<string> Statuses => _statuses;
        public bool IsActivated => _page.IsActivated;
        public System.Collections.ObjectModel.ObservableCollection<DocumentListItem> Items => _page.Items;
        public AsyncRelayCommand ImportCommand => _page.ImportCommand;
        public Task RefreshAsync() => _page.RefreshAsync();
    }

    /// <summary>
    /// A página de cópias verdadeira, com o bloqueio que o shell faz de facto.
    /// </summary>
    /// <remarks>
    /// O `lockVault` chama `Clear()` <b>e</b> bloqueia a sessão, como `ShellViewModel.LockAsync`.
    /// </remarks>
    internal sealed class BackupsPageHarness
    {
        private readonly List<string> _statuses = [];
        private readonly BackupsViewModel _page;

        public BackupsPageHarness(PocketVault.Core.Backups.IBackupService backups, IVaultRestoreCoordinator restore,
            IUiDialogService dialogs, Func<bool> unlocked, Func<Task> lockSession)
        {
            SynchronizationContext.SetSynchronizationContext(new InlineContext());
            _page = new BackupsViewModel(backups, unlocked, async () => { _page!.Clear(); await lockSession(); },
                dialogs, _statuses.Add, restore);
        }

        public System.Collections.ObjectModel.ObservableCollection<PocketVault.Core.Backups.BackupDescriptor> Items => _page.Items;
        public AsyncRelayCommand RestoreCommand => _page.RestoreCommand;
        public string LastStatus => _statuses.Count == 0 ? "" : _statuses[^1];
        public IReadOnlyList<string> Statuses => _statuses;
        public Task RefreshAsync() => _page.RefreshAsync();
        public void Select(string fileName) => _page.Selected = Items.Single(item => item.FileName == fileName);

        /// <summary>`Progress&lt;T&gt;` capta o contexto de quem o cria; sem um, os relatórios
        /// chegariam depois das asserções.</summary>
        private sealed class InlineContext : SynchronizationContext
        {
            public override void Post(SendOrPostCallback callback, object? state) => callback(state);
            public override void Send(SendOrPostCallback callback, object? state) => callback(state);
        }
    }

    internal sealed class RecordingPicker : IDocumentFilePicker
    {
        public string? ImportPath;
        public readonly string? ExportPath = null;
        public string? PickToImport(string title) => ImportPath;
        public string? PickExportDestination(string suggestedName) => ExportPath;
    }

    private sealed class NoLauncher : IExternalFileLauncher
    {
        public void Open(string path) => throw new InvalidOperationException("Nenhum teste abre nada fora.");
    }

    private sealed class CheapDerivation : IKeyDerivationService
    {
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            var material = new byte[password.Length + salt.Length];
            password.CopyTo(material);
            salt.CopyTo(material.AsSpan(password.Length));
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, material, outputLength, salt.ToArray(), "testes"u8.ToArray());
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
