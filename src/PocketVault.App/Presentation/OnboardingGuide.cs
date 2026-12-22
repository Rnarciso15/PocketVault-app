// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Reflection;
using System.Text.Json;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>Um passo do guia partilhado com a Web: textos comuns e a nota de cada modo do Desktop.</summary>
public sealed record OnboardingGuideStep(string Id, string Title, string Body, string Foot,
    string? Action, string? ActionOff, IReadOnlyDictionary<string, string> Notes);

/// <summary>
/// O guia do tutorial inicial (ADR-0084, T1). Lê o ficheiro <c>design-system/onboarding/guide.pt-PT.json</c>, o mesmo
/// que a Web importa, incorporado como recurso: as chaves, a ordem e os textos comuns vêm de um só sítio. O Desktop
/// só usa as notas e as ações da sua superfície (<c>desktop</c>).
/// </summary>
public sealed class OnboardingGuide
{
    public const string ResourceName = "PocketVault.Onboarding.guide.pt-PT.json";
    public const string EnglishResourceName = "PocketVault.Onboarding.guide.en.json";
    private static readonly Lazy<OnboardingGuide> Embedded = new(() => LoadEmbedded());
    private static readonly Lazy<OnboardingGuide> EmbeddedEnglish = new(() => LoadEmbedded(EnglishResourceName));

    private readonly JsonElement _ui;

    private OnboardingGuide(int version, IReadOnlyList<OnboardingGuideStep> steps, IReadOnlyList<string> modes, JsonElement ui)
    {
        Version = version; Steps = steps; DesktopModes = modes; _ui = ui;
    }

    /// <summary>O guia no idioma atual da interface (ADR-0107).</summary>
    public static OnboardingGuide Default => For(PocketVault.App.Localization.Loc.Language);

    public static OnboardingGuide For(PocketVault.App.Localization.AppLanguage language) =>
        language == PocketVault.App.Localization.AppLanguage.English ? EmbeddedEnglish.Value : Embedded.Value;

    public int Version { get; }
    public IReadOnlyList<OnboardingGuideStep> Steps { get; }
    public IReadOnlyList<string> DesktopModes { get; }

    public string Title => Ui("title");
    public string Progress(int number, int total) => Ui("progress").Replace("{n}", number.ToString(), StringComparison.Ordinal).Replace("{total}", total.ToString(), StringComparison.Ordinal);
    public string Skip => Ui("skip");
    public string Previous => Ui("previous");
    public string NotNow => Ui("notNow");
    public string Next => Ui("next");
    public string Finish => Ui("finish");
    public string SaveFailed => Ui("saveFailed");
    public string SummaryAutoLock => Ui("summaryLabels", "autoLock");
    public string SummaryClipboard => Ui("summaryLabels", "clipboard");
    public string SummarySiteLogos => Ui("summaryLabels", "siteLogos");
    public string ValueOn => Ui("values", "on");
    public string ValueOff => Ui("values", "off");
    public string Minutes(int value) => value == 1 ? Ui("values", "minutesOne") : Ui("values", "minutes").Replace("{n}", value.ToString(), StringComparison.Ordinal);
    public string Seconds(int value) => Ui("values", "seconds").Replace("{n}", value.ToString(), StringComparison.Ordinal);
    public string Currently(string value) => Ui("values", "currently").Replace("{value}", value, StringComparison.Ordinal);

    public static OnboardingGuide LoadEmbedded(string resourceName = ResourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("O guia do tutorial não está incorporado.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static OnboardingGuide Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var steps = new List<OnboardingGuideStep>();
        foreach (var item in root.GetProperty("steps").EnumerateArray())
        {
            var notes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var note in item.GetProperty("notes").GetProperty("desktop").EnumerateObject()) notes[note.Name] = note.Value.GetString() ?? "";
            var actions = item.GetProperty("actions");
            steps.Add(new OnboardingGuideStep(
                item.GetProperty("id").GetString()!, item.GetProperty("title").GetString()!, item.GetProperty("body").GetString()!,
                item.TryGetProperty("foot", out var foot) && foot.ValueKind == JsonValueKind.String ? foot.GetString()! : "",
                actions.TryGetProperty("desktop", out var action) && action.ValueKind == JsonValueKind.String ? action.GetString() : null,
                item.TryGetProperty("actionsOff", out var off) && off.TryGetProperty("desktop", out var offAction) && offAction.ValueKind == JsonValueKind.String ? offAction.GetString() : null,
                notes));
        }
        var modes = root.GetProperty("surfaces").GetProperty("desktop").EnumerateArray().Select(mode => mode.GetString()!).ToArray();
        return new OnboardingGuide(root.GetProperty("version").GetInt32(), steps, modes, root.GetProperty("ui").Clone());
    }

    private string Ui(params string[] path)
    {
        var element = _ui;
        foreach (var key in path) element = element.GetProperty(key);
        return element.GetString() ?? "";
    }
}
