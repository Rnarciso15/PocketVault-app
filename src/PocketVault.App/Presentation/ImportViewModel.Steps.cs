// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.App.Presentation;

/// <summary>Os quatro passos do desenho aprovado.</summary>
public enum ImportStep { Origin = 1, File = 2, Confirm = 3, Result = 4 }

/// <summary>Como terminou uma importação. Falhada é um erro (<c>LoadError</c>); cancelada tem resultado, com os números reais.</summary>
public enum ImportOutcome { None, Completed, Cancelled, Failed }

/// <summary>De onde vem a exportação. Só muda as instruções: o formato é detetado pelo cabeçalho.</summary>
public enum ImportSource { Google, Apple, Bitwarden, KeePassXc }

/// <summary>Um passo no indicador do topo: feito, atual ou por fazer.</summary>
public sealed record ImportStepItem(int Number, string Label, bool IsDone, bool IsCurrent, bool HasConnector)
{
    public string AccessibleName => $"Passo {Number} de 4: {Label}{(IsDone ? ", feito" : IsCurrent ? ", atual" : "")}";
}

/// <summary>O percurso da página Importar: Origem → Ficheiro → Confirmar → Resultado.</summary>
/// <remarks>
/// Só apresentação: escolher o ficheiro, o backup antes da primeira escrita, a leitura em fluxo e a segunda passagem
/// continuam no ficheiro principal. A origem só troca as instruções (<c>ImportColumnMap.TryDetect</c> reconhece o formato
/// pelo cabeçalho); «Importar passwords» só corre a partir do passo Confirmar; o formato só é conhecido ao importar, por isso
/// um ficheiro não reconhecido volta ao passo Ficheiro com o aviso.
/// </remarks>
public sealed partial class ImportViewModel
{
    private static readonly string[] StepLabels = ["Origem", "Ficheiro", "Confirmar", "Resultado"];

    private ImportStep _step = ImportStep.Origin;
    private ImportSource _source = ImportSource.Google;
    private int _rejectedCount;
    private int _carriedTotp;
    private bool _showRejections;

    public ImportStep Step
    {
        get => _step;
        private set
        {
            if (!Set(ref _step, value)) return;
            foreach (var name in new[] { nameof(Steps), nameof(IsOriginStep), nameof(IsFileStep), nameof(IsConfirmStep), nameof(IsResultStep), nameof(ShowFooter) }) Changed(name);
            NotifyStepCommands();
        }
    }

    public bool IsOriginStep => Step == ImportStep.Origin;
    public bool IsFileStep => Step == ImportStep.File;
    public bool IsConfirmStep => Step == ImportStep.Confirm;
    public bool IsResultStep => Step == ImportStep.Result;

    /// <summary>O resultado não tem rodapé: o que se faz a seguir está no próprio resultado.</summary>
    public bool ShowFooter => !IsResultStep;

    public IReadOnlyList<ImportStepItem> Steps =>
        [.. StepLabels.Select((label, index) => new ImportStepItem(index + 1, label, index + 1 < (int)Step, index + 1 == (int)Step, index < StepLabels.Length - 1))];

    public ImportSource Source
    {
        get => _source;
        set { if (Set(ref _source, value)) { Changed(nameof(IsGoogleSource)); Changed(nameof(IsAppleSource)); Changed(nameof(IsBitwardenSource)); Changed(nameof(IsKeePassSource)); Changed(nameof(SourceInstructions)); } }
    }

    public bool IsGoogleSource { get => Source == ImportSource.Google; set { if (value) Source = ImportSource.Google; } }
    public bool IsAppleSource { get => Source == ImportSource.Apple; set { if (value) Source = ImportSource.Apple; } }

    public bool IsBitwardenSource { get => Source == ImportSource.Bitwarden; set { if (value) Source = ImportSource.Bitwarden; } }
    public bool IsKeePassSource { get => Source == ImportSource.KeePassXc; set { if (value) Source = ImportSource.KeePassXc; } }

    public string SourceInstructions => Source switch
    {
        ImportSource.Google => "Nas definições do Google Password Manager, exporta as palavras-passe. Fica um ficheiro .csv no computador.",
        ImportSource.Bitwarden => "No Bitwarden, escolhe Ferramentas › Exportar cofre e o formato .csv (não o .json). Só os inícios de sessão são importados: notas, cartões e identidades ficam de fora, e os campos personalizados perdem-se. As pastas passam a categorias.",
        ImportSource.KeePassXc => "No KeePassXC, escolhe Base de dados › Exportar › Para CSV. Só vêm os campos de texto: anexos, histórico e ícones perdem-se. Os grupos passam a categorias.",
        _ => "No Mac, na app Palavras-passe, escolhe Ficheiro › Exportar todas as palavras-passe. Fica um ficheiro .csv no computador."
    };

    /// <summary>Quantas linhas o relatório rejeitou, mesmo as que não cabem na lista.</summary>
    public int RejectedCount { get => _rejectedCount; private set { if (Set(ref _rejectedCount, value)) Changed(nameof(RejectionsHeading)); } }

    /// <summary>Linhas do iCloud cujo código TOTP ficou nas notas.</summary>
    public int CarriedTotp { get => _carriedTotp; private set => Set(ref _carriedTotp, value); }

    public string ResultTitle => Outcome == ImportOutcome.Cancelled
        ? "Importação cancelada"
        : $"{Imported} {(Imported == 1 ? "palavra-passe importada" : "palavras-passe importadas")}";

    public string ResultDetail
    {
        get
        {
            var parts = new List<string>
            {
                $"de {TotalInFile} {(TotalInFile == 1 ? "linha" : "linhas")}",
                $"{SkippedDuplicates} {(SkippedDuplicates == 1 ? "repetida saltada" : "repetidas saltadas")}",
                $"{RejectedCount} não {(RejectedCount == 1 ? "importada" : "importadas")}"
            };
            if (CarriedTotp > 0) parts.Add($"{CarriedTotp} com TOTP guardado nas notas");
            if (Outcome != ImportOutcome.Cancelled) return string.Join(" · ", parts);
            parts[0] = $"{TotalInFile} {(TotalInFile == 1 ? "linha lida" : "linhas lidas")}";
            var kept = Imported > 0 ? " Essas ficam no cofre." : "";
            return $"{ImportViewModel.ImportedBeforeCancelling(Imported)}{kept} {string.Join(" · ", parts)}.";
        }
    }

    public string ConflictsHeading => $"Repetidas ({Conflicts.Count})";
    public string RejectionsHeading => $"Linhas não importadas ({RejectedCount})";
    public int SelectedConflictCount => Conflicts.Count(item => item.IsSelected);
    public string ResolveLabel => $"Substituir as marcadas ({SelectedConflictCount})";

    /// <summary>«Linhas não importadas» abre e fecha; começa fechado, como no desenho.</summary>
    public bool IsRejectionsExpanded { get => _showRejections; set => Set(ref _showRejections, value); }

    public RelayCommand ContinueCommand { get; private set; } = null!;
    public RelayCommand BackCommand { get; private set; } = null!;
    public RelayCommand StartOverCommand { get; private set; } = null!;

    private void InitializeSteps()
    {
        ContinueCommand = new RelayCommand(_ =>
        {
            if (IsOriginStep) Step = ImportStep.File;
            else if (IsFileStep && HasFile) { LoadError = null; Step = ImportStep.Confirm; }
        }, _ => !IsBusy && (IsOriginStep || (IsFileStep && HasFile)));
        BackCommand = new RelayCommand(_ =>
        {
            if (IsFileStep) Step = ImportStep.Origin;
            else if (IsConfirmStep) Step = ImportStep.File;
        }, _ => !IsBusy && (IsFileStep || IsConfirmStep));
        StartOverCommand = new RelayCommand(_ =>
        {
            _path = null;
            SelectedFileName = null;
            ClearResult();
            IsRejectionsExpanded = false;
            Step = ImportStep.Origin;
        }, _ => !IsBusy && IsResultStep);
    }

    /// <summary>Depois de uma importação: o resultado se houve um, o passo Ficheiro se falhou antes.</summary>
    private void SettleStepAfterImport()
    {
        if (HasResult) Step = ImportStep.Result;
        else if (HasLoadError) Step = ImportStep.File;
    }

    private void NotifyResultPresentation()
    {
        foreach (var name in new[] { nameof(Outcome), nameof(ResultTitle), nameof(ResultDetail), nameof(ConflictsHeading), nameof(RejectionsHeading), nameof(SelectedConflictCount), nameof(ResolveLabel) }) Changed(name);
    }

    private void NotifyStepCommands()
    {
        ImportCommand?.NotifyCanExecuteChanged();
        ContinueCommand?.NotifyCanExecuteChanged();
        BackCommand?.NotifyCanExecuteChanged();
        StartOverCommand?.NotifyCanExecuteChanged();
    }
}
