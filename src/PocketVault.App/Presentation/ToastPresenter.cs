// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;

namespace PocketVault.App.Presentation;

public enum ToastKind { Success, Warning }

/// <summary>Um aviso breve. Só texto que já ia para a barra de estado; nunca um segredo.</summary>
public sealed record Toast(ToastKind Kind, string Title, string? Detail, bool ShowsProgress)
{
    public bool IsWarning => Kind == ToastKind.Warning;
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    /// <summary>« · limpa em 30 s», ou nada: um Run não se esconde, portanto o separador vem com o texto.</summary>
    public string DetailSuffix => HasDetail ? $" · {Detail}" : "";
}

/// <summary>Os avisos breves que substituem a barra de estado permanente. Um de cada vez; o <c>Status</c> do shell continua a alimentar a região viva invisível.</summary>
/// <remarks>A barra de progresso do aviso de cópia avança por passos de 250 ms (<see cref="Task.Delay(TimeSpan)"/>), não por animação.</remarks>
public sealed class ToastPresenter : ObservableViewModel
{
    public static readonly TimeSpan SuccessLifetime = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan WarningLifetime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ProgressStep = TimeSpan.FromMilliseconds(250);

    private Toast? _current;
    private double _progress = 1;
    private long _generation;

    public Toast? Current { get => _current; private set { if (Set(ref _current, value)) Changed(nameof(IsVisible)); } }
    public bool IsVisible => _current is not null;

    /// <summary>A fração que falta, de 1 a 0. Só significa alguma coisa num aviso com progresso.</summary>
    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    /// <summary>Mostra o que a mensagem de estado diz, se for coisa para aviso.</summary>
    public void ShowStatus(string? status)
    {
        if (ToastClassifier.Classify(status) is not { } toast) return;
        Show(toast, toast.IsWarning ? WarningLifetime : SuccessLifetime);
    }

    /// <summary>
    /// A cópia de um segredo: o aviso fica enquanto a área de transferência o guardar, e a barra
    /// encolhe até ao momento da limpeza.
    /// </summary>
    public void ShowCopied(string title, TimeSpan clipboardLifetime) =>
        Show(new Toast(ToastKind.Success, title, $"limpa em {clipboardLifetime.TotalSeconds:0} s", ShowsProgress: true), clipboardLifetime);

    public void Show(Toast toast, TimeSpan lifetime)
    {
        ArgumentNullException.ThrowIfNull(toast);
        var generation = Interlocked.Increment(ref _generation);
        Progress = 1;
        Current = toast;
        _ = ExpireAsync(generation, lifetime, toast.ShowsProgress);
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        Current = null;
        Progress = 1;
    }

    private async Task ExpireAsync(long generation, TimeSpan lifetime, bool showsProgress)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var remaining = lifetime - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            await Task.Delay(showsProgress && remaining > ProgressStep ? ProgressStep : remaining);
            if (Interlocked.Read(ref _generation) != generation) return;
            if (showsProgress) Progress = Math.Clamp(1 - elapsed.Elapsed / lifetime, 0, 1);
        }
        if (Interlocked.Read(ref _generation) == generation) { Current = null; Progress = 1; }
    }
}

/// <summary>Decide o que uma mensagem de estado vira: aviso de sucesso, de problema ou nada (ficam de fora as que descrevem o sítio onde a pessoa já está).</summary>
public static class ToastClassifier
{
    private static readonly HashSet<string> Quiet = new(StringComparer.Ordinal)
    {
        "Cofre desbloqueado", "Cofre bloqueado", "Palavra-passe aberta.", "Palavra-passe revelada durante 15 segundos.",
        "Introduz o código de seis dígitos do teu telemóvel.",
        "As tuas palavras-passe.", "As tuas palavras-passe favoritas.", "As tuas pastas.", "A palavra-passe é criada apenas neste dispositivo.",
        "As tuas cópias de segurança.", "Traz as tuas palavras-passe de outro gestor.", "As definições que protegem o teu cofre.",
        "As teclas que poupam cliques.", "As tuas notas cifradas.", "Os teus ficheiros, dentro do cofre."
    };

    private static readonly string[] ProblemMarkers =
    [
        "Não foi possível", "não foi possível", "não coincide", "incorreta", "Introduz", "Dá um nome", "Desbloqueia",
        "alterada noutro local", "já foi alterada", "mudou entretanto", "já não existe", "igual ao atual", "demasiado",
        "Tens etiquetas", "não tem um website", "Atualiza o PocketVault", "Importação cancelada"
    ];

    public static Toast? Classify(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        var text = status.Trim();
        if (Quiet.Contains(text)) return null;
        if (text.StartsWith('✓')) return new Toast(ToastKind.Success, text.TrimStart('✓').Trim(), null, false);
        foreach (var marker in ProblemMarkers)
            if (text.Contains(marker, StringComparison.Ordinal)) return new Toast(ToastKind.Warning, text, null, false);
        return new Toast(ToastKind.Success, text, null, false);
    }
}
