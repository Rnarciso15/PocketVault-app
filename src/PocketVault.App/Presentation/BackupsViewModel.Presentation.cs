// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using System.IO;
using PocketVault.Core.Backups;
using PocketVault.Application.Backups;
using System.Windows.Threading;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Uma linha da lista de backups, já dita em português: a data por extenso e o tamanho.</summary>
public sealed record BackupRow(BackupDescriptor Backup, string Title, string Subtitle, string AccessibleName);

/// <summary>O que a página Backups mostra. Só apresentação: criar, listar e restaurar continuam no ficheiro principal.</summary>
/// <remarks>
/// «Criar backup» cria sempre um <c>.pvbak-full</c> (<c>vault.db</c> mais os ficheiros cifrados dos documentos) na pasta
/// <c>backups</c> de <c>%LOCALAPPDATA%\PocketVault</c> (ADR-0068); os <c>.pvbak</c> rápidos, só da base de dados, continuam
/// a aparecer na lista. A lista não é virtualizada: a retenção deixa menos de vinte linhas.
/// </remarks>
public sealed partial class BackupsViewModel
{
    private static string[] Weekdays => [Loc.Get("BackupsPresentation_Domingo"), Loc.Get("BackupsPresentation_Segunda"), Loc.Get("BackupsPresentation_Terca"), Loc.Get("BackupsPresentation_Quarta"), Loc.Get("BackupsPresentation_Quinta"), Loc.Get("BackupsPresentation_Sexta"), Loc.Get("BackupsPresentation_Sabado")];
    private static string[] Months => [Loc.Get("BackupsPresentation_Jan"), Loc.Get("BackupsPresentation_Fev"), Loc.Get("BackupsPresentation_Mar"), Loc.Get("BackupsPresentation_Abr"), Loc.Get("BackupsPresentation_Mai"), Loc.Get("BackupsPresentation_Jun"), Loc.Get("BackupsPresentation_Jul"), Loc.Get("BackupsPresentation_Ago"), Loc.Get("BackupsPresentation_Set"), Loc.Get("BackupsPresentation_Out"), Loc.Get("BackupsPresentation_Nov"), Loc.Get("BackupsPresentation_Dez")];

    private string? _createError;
    private string? _createWarning;
    private string? _sizeNote;
    private bool _isCreating;
    private double _createProgress;
    private string _createProgressText = "";
    private long _createTotalBytes;
    private string _createLabel = Loc.Get("BackupsPresentation_OBackup");

    /// <summary>A partir de que tamanho estimado o botão pergunta antes de começar; abaixo disto a pergunta seria só ruído.</summary>
    public const long LargeBackupBytes = 512L * 1024 * 1024;

    /// <summary>True enquanto o backup completo está a ser escrito: mostra o progresso e o Cancelar.</summary>
    public bool IsCreating { get => _isCreating; private set { if (Set(ref _isCreating, value)) CancelCreateCommand?.NotifyCanExecuteChanged(); } }

    /// <summary>De 0 a 1, sempre a subir. Só avança com bytes realmente escritos.</summary>
    public double CreateProgress { get => _createProgress; private set => Set(ref _createProgress, value); }

    public string CreateProgressText { get => _createProgressText; private set => Set(ref _createProgressText, value); }

    /// <summary>Aviso persistente: o backup foi feito, mas faltavam ficheiros de documentos no disco.</summary>
    public string? CreateWarning { get => _createWarning; private set { Set(ref _createWarning, value); Changed(nameof(HasCreateWarning)); } }
    public bool HasCreateWarning => !string.IsNullOrEmpty(CreateWarning);

    /// <summary>«Um backup novo ocupa cerca de 12 MB, com 3 documentos.» Sai da estimativa em disco.</summary>
    public string? SizeNote { get => _sizeNote; private set { Set(ref _sizeNote, value); Changed(nameof(HasSizeNote)); } }
    public bool HasSizeNote => !string.IsNullOrEmpty(SizeNote);

    public IReadOnlyList<BackupRow> Rows => [.. Items.Select((backup, index) => Row(backup, index == 0))];

    public bool HasLatest => Items.Count > 0;

    /// <summary>«Último backup há 2 dias», ou o convite a criar o primeiro.</summary>
    public string LatestTitle => Newest is { } newest ? Loc.Get("BackupsPresentation_UltimoBackup0", Relative(newest.CreatedUtc, _now())) : Loc.Get("BackupsPresentation_AindaNaoHaBackups");

    public string LatestDetail => Newest is { } newest
        ? Loc.Get("BackupsPresentation_0GuardadoNesteComputador", LongDate(newest.CreatedUtc))
        : Loc.Get("BackupsPresentation_CriaOPrimeiroFicaGuardado");

    /// <summary>A pasta dos documentos, relativa ao PocketVault, para dizer o que fica de fora.</summary>
    public string DocumentsFolder => Path.GetRelativePath(AppDataVaultPaths.Root, AppDataVaultPaths.ResolveUnderRoot("data", "documents"));

    /// <summary>A última criação que falhou. Sai quando a seguinte corre bem ou a lista é refeita.</summary>
    public string? CreateError { get => _createError; private set { Set(ref _createError, value); Changed(nameof(HasCreateError)); } }
    public bool HasCreateError => !string.IsNullOrEmpty(CreateError);

    /// <summary>Só na primeira carga: numa atualização a lista que está à vista fica.</summary>
    public bool ShowInitialLoading => IsLoadingVisible && !HasItems;

    /// <summary>Restaurar a partir de uma linha: escolhe-a e segue pelo caminho de sempre, com a confirmação.</summary>
    public AsyncRelayCommand RestoreItemCommand { get; private set; } = null!;

    /// <summary>Apagar um backup antigo, depois de uma confirmação. Não toca no cofre nem nos outros backups.</summary>
    public AsyncRelayCommand DeleteItemCommand { get; private set; } = null!;

    private async Task DeleteRowAsync(BackupRow row)
    {
        if (!_unlocked() || !BeginBusy()) return;
        try
        {
            var confirmed = await _dialogs.ConfirmAsync(
                Loc.Get("BackupsPresentation_EsteBackupEApagadoDeste"),
                title: Loc.Get("BackupsPresentation_ApagarOBackupDe0", LongDate(row.Backup.CreatedUtc).ToLowerInvariant()),
                confirmLabel: Loc.Get("Documents_Apagar"));
            if (!confirmed) return;
            await _service.DeleteAsync(row.Backup.FileName);
            _status(Loc.Get("BackupsPresentation_BackupApagado"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { _status(Loc.Get("BackupsPresentation_NaoFoiPossivelApagarO")); }
        finally { EndBusy(); }
        await RefreshAsync();
    }

    private async Task<FullBackupSummary?> CreateFullAsync(IFullBackupCreation full, CancellationToken cancellationToken, string? externalDestination = null)
    {
        var external = externalDestination is not null;
        var estimate = await full.EstimateAsync(cancellationToken);
        if (estimate.TotalBytes >= LargeBackupBytes && !await _dialogs.ConfirmAsync(
            Loc.Get("BackupsPresentation_LargeCopy", DocumentAppearances.Size(estimate.TotalBytes), Documents(estimate.DocumentFiles), external ? Loc.Get("BackupsPresentation_ExternalFolderChosen") : Loc.Get("BackupsPresentation_BackupsFolder")),
            title: external ? Loc.Get("BackupsPresentation_CriarUmaCopiaExternaGrande") : Loc.Get("BackupsPresentation_CriarUmBackupGrande"),
            confirmLabel: external ? Loc.Get("BackupsPresentation_CriarCopia") : Loc.Get("Backups_CriarBackup")))
        {
            _status(external ? Loc.Get("BackupsPresentation_CopiaExternaNaoCriada") : Loc.Get("BackupsPresentation_BackupNaoCriado"));
            return null;
        }

        BeginCreateProgress(estimate.TotalBytes, external);
        var progress = new UiProgress(ReportCreateProgress);
        var summary = external
            ? await full.CreateExternalAsync(externalDestination!, progress, cancellationToken)
            : await full.CreateAsync(progress, cancellationToken);
        if (!_unlocked()) return summary;

        CreateError = null;
        CreateWarning = summary.DocumentsMissing > 0
            ? Loc.Get("BackupsPresentation_MissingFilesWarning", Documents(summary.DocumentsMissing), Loc.Get(summary.DocumentsMissing == 1 ? "BackupsPresentation_WasFound" : "BackupsPresentation_WereFound"))
            : null;
        EndCreateProgress();
        if (!external) await RefreshCoreAsync(cancellationToken);

        var size = DocumentAppearances.Size(summary.Descriptor.Length);
        var copyName = external ? Loc.Get("BackupsPresentation_CopiaExternaCompletaCriada") : Loc.Get("BackupsPresentation_BackupCompletoCriado");
        _status(summary.DocumentsMissing > 0
            ? Loc.Get("BackupsPresentation_01MasFaltam2", copyName, size, Documents(summary.DocumentsMissing))
            : summary.DocumentsIncluded > 0
                ? $"✓ {copyName} ({size}, {Documents(summary.DocumentsIncluded)})."
                : $"✓ {copyName} ({size}).");
        if (!external) BackupCreated?.Invoke(this, EventArgs.Empty);
        return summary;
    }

    private void BeginCreateProgress(long totalBytes, bool external = false)
    {
        _createTotalBytes = totalBytes;
        _createLabel = external ? Loc.Get("BackupsPresentation_ACopiaExterna") : Loc.Get("BackupsPresentation_OBackup");
        CreateProgress = 0;
        CreateProgressText = Loc.Get("BackupsPresentation_ACriar00", _createLabel);
        IsCreating = true;
    }

    private void ReportCreateProgress(long bytesWritten)
    {
        if (!IsCreating) return;
        var fraction = _createTotalBytes > 0 ? Math.Clamp(bytesWritten / (double)_createTotalBytes, 0, 1) : 0;
        // Nunca recua, e só se mexe quando a percentagem inteira muda: o relatório chega a cada
        // 64 KB e a interface não precisa de mais do que isso.
        fraction = Math.Max(fraction, CreateProgress);
        var percent = (int)Math.Floor(fraction * 100);
        if (percent == (int)Math.Floor(CreateProgress * 100) && fraction < 1) return;
        CreateProgress = fraction;
        CreateProgressText = Loc.Get("BackupsPresentation_ACriar01", _createLabel, percent);
    }

    private void EndCreateProgress()
    {
        IsCreating = false;
        CreateProgress = 0;
        CreateProgressText = "";
        _createTotalBytes = 0;
        _createLabel = Loc.Get("BackupsPresentation_OBackup");
    }

    private async Task RefreshSizeNoteAsync(int generation, CancellationToken cancellationToken)
    {
        if (_full is null) return;
        try
        {
            var estimate = await _full.EstimateAsync(cancellationToken);
            if (generation != _generation || !_unlocked()) return;
            SizeNote = estimate.DocumentFiles > 0
                ? Loc.Get("BackupsPresentation_UmBackupNovoOcupaCerca", DocumentAppearances.Size(estimate.TotalBytes), Documents(estimate.DocumentFiles))
                : Loc.Get("BackupsPresentation_UmBackupNovoOcupaCerca2", DocumentAppearances.Size(estimate.TotalBytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SizeNote = null; }
    }

    private static string Documents(int count) => count == 1 ? Loc.Get("BackupsPresentation_1Documento") : Loc.Get("BackupsPresentation_0Documentos", count);

    /// <summary>Entrega o progresso no fio da interface quando existe um, e no próprio fio quando não (testes sem dispatcher, determinísticos).</summary>
    private sealed class UiProgress(Action<long> report) : IProgress<long>
    {
        private readonly SynchronizationContext? _context = SynchronizationContext.Current is DispatcherSynchronizationContext ? SynchronizationContext.Current : null;

        public void Report(long value)
        {
            if (_context is null) report(value);
            else _context.Post(_ => report(value), null);
        }
    }

    private BackupDescriptor? Newest => Items.Count == 0 ? null : Items.MaxBy(backup => backup.CreatedUtc);

    private void InitializePresentation()
    {
        RetryAutomaticBackupCommand = new AsyncRelayCommand(_ => RetryAutomaticBackupAsync(), _ => CanRetryAutomaticBackup);
        DeleteItemCommand = new AsyncRelayCommand(async parameter => { if (parameter is BackupRow row) await DeleteRowAsync(row); }, _ => !IsBusy);
        RestoreItemCommand = new AsyncRelayCommand(async parameter =>
        {
            if (parameter is not BackupRow row) return;
            Selected = row.Backup;
            await RestoreCommand.ExecuteAsync();
        }, _ => !IsBusy);
    }

    private async Task RetryAutomaticBackupAsync()
    {
        if (_automaticBackup is null || !BeginBusy()) return;
        try
        {
            await _automaticBackup.RetryNowAsync();
            SetAutomaticBackupState(await _automaticBackup.GetStateAsync());
            _status(HasPendingAutomaticBackup
                ? Loc.Get("BackupsPresentation_ACopiaExternaContinuaPendente")
                : Loc.Get("BackupsPresentation_CopiaExternaAtualizada"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetAutomaticBackupState(await _automaticBackup.GetStateAsync());
            _status(Loc.Get("BackupsPresentation_ACopiaExternaContinuaPendente2"));
        }
        finally { EndBusy(); }
    }

    private void OnAutomaticBackupStateChanged(AutomaticBackupState state)
    {
        if (_uiContext is null || ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            SetAutomaticBackupState(state);
            return;
        }
        _uiContext.Post(_ => SetAutomaticBackupState(state), null);
    }

    private void SetAutomaticBackupState(AutomaticBackupState state)
    {
        if (_automaticBackupState == state) return;
        _automaticBackupState = state;
        Changed(nameof(HasPendingAutomaticBackup));
        Changed(nameof(CanRetryAutomaticBackup));
        Changed(nameof(AutomaticBackupStatus));
        RetryAutomaticBackupCommand?.NotifyCanExecuteChanged();
    }

    private void NotifyPresentation()
    {
        foreach (var name in new[] { nameof(Rows), nameof(HasLatest), nameof(LatestTitle), nameof(LatestDetail), nameof(ShowInitialLoading), nameof(HasCreateWarning) }) Changed(name);
        RestoreItemCommand?.NotifyCanExecuteChanged();
        DeleteItemCommand?.NotifyCanExecuteChanged();
    }

    private static BackupRow Row(BackupDescriptor backup, bool isNewest)
    {
        var title = LongDate(backup.CreatedUtc);
        var size = PocketVault.App.Presentation.DocumentAppearances.Size(backup.Length);
        var note = backup.FileName.StartsWith("pre-restore-", StringComparison.OrdinalIgnoreCase)
            ? Loc.Get("BackupsPresentation_GuardadoAntesDeUmRestauro")
            : isNewest ? Loc.Get("BackupsPresentation_AMaisRecente") : "";
        var kind = backup.IsFull ? Loc.Get("BackupsPresentation_Completo") : Loc.Get("BackupsPresentation_SoABaseDeDados");
        return new BackupRow(backup, title, $"{kind} · {size}{note}", Loc.Get("BackupsPresentation_BackupDe012", title, kind.ToLowerInvariant(), size, note));
    }

    /// <summary>«Sábado, 13 set 2026, 10:28», na hora local. Nomes fixos: a cultura do sistema não decide.</summary>
    public static string LongDate(DateTimeOffset utc)
    {
        var local = utc.ToLocalTime();
        return $"{Weekdays[(int)local.DayOfWeek]}, {local.Day:00} {Months[local.Month - 1]} {local.Year}, {local:HH\\:mm}";
    }

    /// <summary>«há 2 dias», «há 3 horas», «há instantes».</summary>
    public static string Relative(DateTimeOffset createdUtc, DateTimeOffset now)
    {
        var elapsed = now - createdUtc;
        if (elapsed < TimeSpan.FromMinutes(1)) return Loc.Get("BackupsPresentation_HaInstantes");
        if (elapsed < TimeSpan.FromHours(1)) return Plural((int)elapsed.TotalMinutes, Loc.Get("BackupsPresentation_Minuto"), Loc.Get("BackupsPresentation_Minutos"));
        if (elapsed < TimeSpan.FromDays(1)) return Plural((int)elapsed.TotalHours, Loc.Get("BackupsPresentation_Hora"), Loc.Get("BackupsPresentation_Horas"));
        if (elapsed < TimeSpan.FromDays(60)) return Plural((int)elapsed.TotalDays, Loc.Get("BackupsPresentation_Dia"), Loc.Get("BackupsPresentation_Dias"));
        if (elapsed < TimeSpan.FromDays(365)) return Plural((int)(elapsed.TotalDays / 30), Loc.Get("BackupsPresentation_Mes"), Loc.Get("BackupsPresentation_Meses"));
        return Loc.Get("BackupsPresentation_HaMaisDeUmAno");

        static string Plural(int count, string one, string many) => Loc.Get("BackupsPresentation_Ago", count, count == 1 ? one : many);
    }
}
