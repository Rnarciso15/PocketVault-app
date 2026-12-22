// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Globalization;
using System.Text.RegularExpressions;
using PocketVault.App.Localization;
using PocketVault.App.Presentation;
using PocketVault.Application.Localization;
using PocketVault.Infrastructure.Localization;

namespace PocketVault.UnitTests;

/// <summary>
/// Idioma do Desktop (ADR-0107): cobertura total dos textos nos dois idiomas, escolha guardada sem Registry e
/// classificação dos avisos nos dois idiomas. Dados sintéticos apenas.
/// </summary>
[CollectionDefinition("Loc", DisableParallelization = true)]
public sealed class LocalizationCollection;

/// <summary>Idioma do Desktop (ADR-0107).</summary>
[Collection("Loc")]
public sealed class LocalizationTests
{
    private sealed class MemoryStore(string? stored) : ILanguagePreferenceStore
    {
        public string? Stored { get; private set; } = stored;
        public void Save(string languageCode) => Stored = languageCode;
        public string? Load() => Stored;
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }

    private static IEnumerable<string> AppFiles(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "PocketVault.App"), pattern, SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    private static List<string> Placeholders(string text) =>
        Regex.Matches(text, @"\{(\d+)(?:[:,][^}]*)?\}").Select(match => match.Groups[1].Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();

    [Fact]
    public void Every_key_exists_in_both_languages_with_the_same_placeholders()
    {
        var pt = Loc.Table(AppLanguage.PortuguesePortugal);
        var en = Loc.Table(AppLanguage.English);
        Assert.Empty(pt.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(pt.Keys));
        var mismatched = pt.Where(pair => !Placeholders(pair.Value).SequenceEqual(Placeholders(en[pair.Key]))).Select(pair => pair.Key).ToList();
        Assert.Empty(mismatched);
    }

    [Fact]
    public void English_values_are_never_empty_when_portuguese_has_text()
    {
        var pt = Loc.Table(AppLanguage.PortuguesePortugal);
        var en = Loc.Table(AppLanguage.English);
        Assert.Empty(pt.Where(pair => pair.Value.Length > 0 && string.IsNullOrWhiteSpace(en[pair.Key])).Select(pair => pair.Key));
    }

    [Fact]
    public void Every_key_used_by_code_or_xaml_exists()
    {
        var known = Loc.Table(AppLanguage.PortuguesePortugal).Keys.ToHashSet(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var call = new Regex(@"Loc\.(?:Get|Plural)\((?:[^""()]*?,\s*)?""([A-Za-z0-9_]+)""(?:\s*,\s*""([A-Za-z0-9_]+)"")?");
        foreach (var file in AppFiles("*.cs"))
            foreach (Match match in call.Matches(File.ReadAllText(file)))
                foreach (var group in match.Groups.Cast<Group>().Skip(1).Where(group => group.Success)) used.Add(group.Value);
        var xaml = new Regex(@"\{loc:[TF]\s+([A-Za-z0-9_]+)");
        foreach (var file in AppFiles("*.xaml"))
            foreach (Match match in xaml.Matches(File.ReadAllText(file))) used.Add(match.Groups[1].Value);
        Assert.NotEmpty(used);
        Assert.Empty(used.Where(key => !known.Contains(key) && key.Contains('_')).OrderBy(key => key, StringComparer.Ordinal));
    }

    [Fact]
    public void Xaml_text_attributes_have_no_hard_coded_words()
    {
        var attributes = new Regex(@"\s(?:Text|Content|ToolTip|Header|Title|Label|AutomationProperties\.Name|Ui\.Placeholder|BusyText)=""([^""{][^""]*)""");
        var offenders = new List<string>();
        foreach (var file in AppFiles("*.xaml"))
            foreach (Match match in attributes.Matches(File.ReadAllText(file)))
            {
                var value = match.Groups[1].Value;
                if (Regex.IsMatch(value, @"\p{L}{3,}") && !Regex.IsMatch(value, @"^(PocketVault|https?://|\s*&#|Segoe|AES|Argon)")) offenders.Add(Path.GetFileName(file) + ": " + value);
            }
        Assert.Empty(offenders);
    }

    [Fact]
    public void Language_follows_windows_when_nothing_is_stored_and_the_stored_choice_wins()
    {
        try
        {
            Loc.Initialize(new MemoryStore(null), CultureInfo.GetCultureInfo("en-US"));
            Assert.Equal(AppLanguage.English, Loc.Language);
            Assert.False(Loc.HasStoredChoice);
            Loc.Initialize(new MemoryStore(null), CultureInfo.GetCultureInfo("pt-BR"));
            Assert.Equal(AppLanguage.PortuguesePortugal, Loc.Language);
            Loc.Initialize(new MemoryStore(null), CultureInfo.GetCultureInfo("fr-FR"));
            Assert.Equal(AppLanguage.PortuguesePortugal, Loc.Language);
            Loc.Initialize(new MemoryStore(LanguageCodes.English), CultureInfo.GetCultureInfo("pt-PT"));
            Assert.Equal(AppLanguage.English, Loc.Language);
            Assert.True(Loc.HasStoredChoice);
            Loc.Initialize(new MemoryStore("xx"), CultureInfo.GetCultureInfo("pt-PT"));
            Assert.Equal(AppLanguage.PortuguesePortugal, Loc.Language);
        }
        finally { Loc.UseForTests(AppLanguage.PortuguesePortugal); }
    }

    [Fact]
    public void SetLanguage_persists_notifies_and_switches_the_texts()
    {
        var store = new MemoryStore(null);
        var raised = 0;
        void Handler() => raised++;
        try
        {
            Loc.Initialize(store, CultureInfo.GetCultureInfo("pt-PT"));
            Loc.LanguageChanged += Handler;
            var portuguese = Loc.Get("Main_Definicoes");
            Loc.SetLanguage(AppLanguage.English);
            Assert.Equal(1, raised);
            Assert.Equal(LanguageCodes.English, store.Stored);
            Assert.NotEqual(portuguese, Loc.Get("Main_Definicoes"));
            Assert.Equal("en-GB", Loc.Culture.Name);
            Loc.SetLanguage(AppLanguage.PortuguesePortugal);
            Assert.Equal(portuguese, Loc.Get("Main_Definicoes"));
            Assert.Equal(LanguageCodes.PortuguesePortugal, store.Stored);
        }
        finally { Loc.LanguageChanged -= Handler; Loc.UseForTests(AppLanguage.PortuguesePortugal); }
    }

    [Fact]
    public void Get_never_throws_for_unknown_keys_and_tr_maps_lower_layer_messages()
    {
        try
        {
            Loc.UseForTests(AppLanguage.English);
            Assert.Equal("Chave_Inexistente", Loc.Get("Chave_Inexistente"));
            var lower = Loc.Table(AppLanguage.PortuguesePortugal).Where(pair => pair.Key.StartsWith("Lower_", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(lower);
            foreach (var pair in lower) Assert.Equal(Loc.Table(AppLanguage.English)[pair.Key], Loc.Tr(pair.Value));
            Assert.Equal("texto desconhecido", Loc.Tr("texto desconhecido"));
        }
        finally { Loc.UseForTests(AppLanguage.PortuguesePortugal); }
    }

    [Fact]
    public void English_problem_messages_are_classified_as_warnings()
    {
        try
        {
            Loc.UseForTests(AppLanguage.English);
            string[] problems =
            [
                Loc.Get("EntriesWorkspace_IntroduzUmaPalavraPasse"), Loc.Get("EntriesWorkspace_NaoFoiPossivelCarregarAs"),
                Loc.Get("Shell_AConfirmacaoNaoCoincide"), Loc.Get("EntriesWorkspace_DaUmNomeAEsta")
            ];
            foreach (var problem in problems)
                Assert.True(ToastClassifier.Classify(problem)?.IsWarning, problem);
            Assert.True(ToastClassifier.Classify("✓ Saved")?.IsWarning == false);
        }
        finally { Loc.UseForTests(AppLanguage.PortuguesePortugal); }
    }

    [Fact]
    public void Language_preference_file_round_trips_and_ignores_bad_content()
    {
        var directory = Path.Combine(Path.GetTempPath(), "pv-lang-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(directory, "config", "language.json");
            var file = new JsonLanguagePreferenceFile(path);
            Assert.Null(file.Load());
            file.Save(LanguageCodes.English);
            Assert.Equal(LanguageCodes.English, new JsonLanguagePreferenceFile(path).Load());
            Assert.Throws<ArgumentException>(() => file.Save("xx"));
            File.WriteAllText(path, "{\"Language\":\"klingon\"}");
            Assert.Null(file.Load());
            File.WriteAllText(path, "não é json");
            Assert.Null(file.Load());
            File.WriteAllText(path, new string('x', 5000));
            Assert.Null(file.Load());
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void Onboarding_guides_have_the_same_structure_in_both_languages()
    {
        var pt = OnboardingGuide.For(AppLanguage.PortuguesePortugal);
        var en = OnboardingGuide.For(AppLanguage.English);
        Assert.Equal(pt.Steps.Select(s => s.Id), en.Steps.Select(s => s.Id));
        for (var i = 0; i < pt.Steps.Count; i++)
        {
            Assert.Equal(pt.Steps[i].Notes.Keys.OrderBy(k => k), en.Steps[i].Notes.Keys.OrderBy(k => k));
            Assert.Equal(pt.Steps[i].Action is null, en.Steps[i].Action is null);
            Assert.NotEqual(pt.Steps[i].Title, en.Steps[i].Title);
        }
    }

    [Fact]
    public void First_run_is_pending_only_without_a_stored_choice_and_completing_it_saves_the_current_language()
    {
        try
        {
            Loc.Initialize(null, CultureInfo.GetCultureInfo("pt-PT"));
            Assert.False(Loc.FirstRunPending); // sem onde guardar, não há primeiro arranque a registar
            var store = new MemoryStore(null);
            Loc.Initialize(store, CultureInfo.GetCultureInfo("en-GB"));
            Assert.True(Loc.FirstRunPending);
            Assert.Equal(AppLanguage.English, Loc.Language); // pré-selecionado pelo Windows
            Assert.Null(store.Stored);
            Loc.CompleteFirstRun();
            Assert.False(Loc.FirstRunPending);
            Assert.Equal(LanguageCodes.English, store.Stored);
            Loc.Initialize(new MemoryStore(LanguageCodes.PortuguesePortugal), CultureInfo.GetCultureInfo("en-GB"));
            Assert.False(Loc.FirstRunPending);
            Assert.Equal(AppLanguage.PortuguesePortugal, Loc.Language);
        }
        finally { Loc.UseForTests(AppLanguage.PortuguesePortugal); }
    }

    [Fact]
    public void The_language_step_is_the_first_screen_and_is_reachable_from_the_keyboard()
    {
        var locked = File.ReadAllText(Path.Combine(RepoRoot(), "src", "PocketVault.App", "Views", "LockedView.xaml"));
        Assert.Contains("ShowLanguageStep", locked);
        Assert.Contains("AutomationProperties.AutomationId=\"LanguageChoicePt\"", locked);
        Assert.Contains("AutomationProperties.AutomationId=\"LanguageChoiceEn\"", locked);
        Assert.DoesNotContain("LanguageContinue", locked);
        Assert.True(locked.IndexOf("x:Name=\"LanguageStep\"", StringComparison.Ordinal) < locked.IndexOf("ShowUnlockForm", StringComparison.Ordinal));
        var onboarding = File.ReadAllText(Path.Combine(RepoRoot(), "src", "PocketVault.App", "Views", "OnboardingWindow.xaml"));
        Assert.DoesNotContain("LanguagePicker", onboarding);
    }
}
