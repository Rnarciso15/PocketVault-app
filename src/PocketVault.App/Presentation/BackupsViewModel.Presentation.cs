// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Persistence;
using System.IO;
using PocketVault.Core.Backups;
using PocketVault.Application.Backups;
using System.Windows.Threading;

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
    private static readonly string[] Weekdays = ["Domingo", "Segunda", "Terça", "Quarta", "Quinta", "Sexta", "Sábado"];
    private static readonly string[] Months = ["jan", "fev", "mar", "abr", "mai", "jun", "jul", "ago", "set", "out", "nov", "dez"];

    private string? _createError;
    private string? _createWarning;
    private string? _sizeNote;
    private bool _isCreating;
    private double _createProgress;
    private string _createProgressText = "";
    private long _createTotalBytes;
    private string _createLabel = "o backup";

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
    public string LatestTitle => Newest is { } newest ? $"Último backup {Relative(newest.CreatedUtc, _now())}" : "Ainda não há backups";

    public string LatestDetail => Newest is { } newest
        ? $"{LongDate(newest.CreatedUtc)} · guardado neste computador"
        : "Cria o primeiro: fica guardado neste computador, cifrado.";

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
                "Este backup é apagado deste computador e não pode ser recuperado. O cofre e os outros backups não são alterados.",
                title: $"Apagar o backup de {LongDate(row.Backup.CreatedUtc).ToLowerInvariant()}?",
                confirmLabel: "Apagar");
            if (!confirmed) return;
            await _service.DeleteAsync(row.Backup.FileName);
            _status("Backup apagado.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { _status("Não foi possível apagar o backup."); }
        finally { EndBusy(); }
        await RefreshAsync();
    }

    private async Task<FullBackupSummary?> CreateFullAsync(IFullBackupCreation full, CancellationToken cancellationToken, string? externalDestination = null)
    {
        var external = externalDestination is not null;
        var estimate = await full.EstimateAsync(cancellationToken);
        if (estimate.TotalBytes >= LargeBackupBytes && !await _dialogs.ConfirmAsync(
            $"Esta cópia vai ocupar cerca de {DocumentAppearances.Size(estimate.TotalBytes)}, porque inclui {Documents(estimate.DocumentFiles)}. Demora mais do que um backup só da base de dados e ocupa esse espaço {(external ? "na pasta externa escolhida" : "na pasta dos backups")}.",
            title: external ? "Criar uma cópia externa grande?" : "Criar um backup grande?",
            confirmLabel: external ? "Criar cópia" : "Criar backup"))
        {
            _status(external ? "Cópia externa não criada." : "Backup não criado.");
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
            ? $"{Documents(summary.DocumentsMissing)} não {(summary.DocumentsMissing == 1 ? "foi encontrado" : "foram encontrados")} no disco e ficaram de fora deste backup. Se o ficheiro foi apagado ou movido, um restauro também não o terá."
            : null;
        EndCreateProgress();
        if (!external) await RefreshCoreAsync(cancellationToken);

        var size = DocumentAppearances.Size(summary.Descriptor.Length);
        var copyName = external ? "Cópia externa completa criada" : "Backup completo criado";
        _status(summary.DocumentsMissing > 0
            ? $"✓ {copyName} ({size}), mas faltam {Documents(summary.DocumentsMissing)} no disco."
            : summary.DocumentsIncluded > 0
                ? $"✓ {copyName} ({size}, {Documents(summary.DocumentsIncluded)})."
                : $"✓ {copyName} ({size}).");
        return summary;
    }

    private void BeginCreateProgress(long totalBytes, bool external = false)
    {
        _createTotalBytes = totalBytes;
        _createLabel = external ? "a cópia externa" : "o backup";
        CreateProgress = 0;
        CreateProgressText = $"A criar {_createLabel}… 0 %";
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
        CreateProgressText = $"A criar {_createLabel}… {percent} %";
    }

    private void EndCreateProgress()
    {
        IsCreating = false;
        CreateProgress = 0;
        CreateProgressText = "";
        _createTotalBytes = 0;
        _createLabel = "o backup";
    }

    private async Task RefreshSizeNoteAsync(int generation, CancellationToken cancellationToken)
    {
        if (_full is null) return;
        try
        {
            var estimate = await _full.EstimateAsync(cancellationToken);
            if (generation != _generation || !_unlocked()) return;
            SizeNote = estimate.DocumentFiles > 0
                ? $"Um backup novo ocupa cerca de {DocumentAppearances.Size(estimate.TotalBytes)}, com {Documents(estimate.DocumentFiles)}."
                : $"Um backup novo ocupa cerca de {DocumentAppearances.Size(estimate.TotalBytes)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SizeNote = null; }
    }

    private static string Documents(int count) => count == 1 ? "1 documento" : $"{count} documentos";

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
                ? "A cópia externa continua pendente. Liga a unidade e tenta novamente."
                : "✓ Cópia externa atualizada.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetAutomaticBackupState(await _automaticBackup.GetStateAsync());
            _status("A cópia externa continua pendente.");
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
            ? " · guardado antes de um restauro"
            : isNewest ? " · a mais recente" : "";
        var kind = backup.IsFull ? "Completo" : "Só a base de dados";
        return new BackupRow(backup, title, $"{kind} · {size}{note}", $"Backup de {title}, {kind.ToLowerInvariant()}, {size}{note}");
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
        if (elapsed < TimeSpan.FromMinutes(1)) return "há instantes";
        if (elapsed < TimeSpan.FromHours(1)) return Plural((int)elapsed.TotalMinutes, "minuto", "minutos");
        if (elapsed < TimeSpan.FromDays(1)) return Plural((int)elapsed.TotalHours, "hora", "horas");
        if (elapsed < TimeSpan.FromDays(60)) return Plural((int)elapsed.TotalDays, "dia", "dias");
        if (elapsed < TimeSpan.FromDays(365)) return Plural((int)(elapsed.TotalDays / 30), "mês", "meses");
        return "há mais de um ano";

        static string Plural(int count, string one, string many) => $"há {count} {(count == 1 ? one : many)}";
    }
}
