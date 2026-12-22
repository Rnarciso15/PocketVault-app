// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using PocketVault.Application.Localization;

namespace PocketVault.App.Localization;

/// <summary>Idiomas da interface do Desktop (ADR-0107).</summary>
public enum AppLanguage { PortuguesePortugal, English }

/// <summary>
/// Serviço de localização do Desktop. Os textos vivem em <c>Strings.resx</c> (neutro, pt-PT) e <c>Strings.en.resx</c>,
/// incorporados no executável (sem satélites nem dependências) e lidos uma vez no arranque. O XAML usa <c>{loc:T Chave}</c>,
/// que se liga ao indexador observável (troca em direto); o C# usa <see cref="Get(string)"/>, avaliado no momento da
/// chamada. O idioma por omissão é o do Windows (<c>en*</c> → inglês; o resto → português de Portugal).
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> PortugueseTable = new(() => ReadTable("Strings.resx"));
    private static readonly Lazy<IReadOnlyDictionary<string, string>> EnglishTable = new(() => ReadTable("Strings.en.resx"));
    private static readonly Lazy<IReadOnlyDictionary<string, string>> ReverseTable = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in PortugueseTable.Value) map.TryAdd(pair.Value, pair.Key);
        return map;
    });
    private static ILanguagePreferenceStore? _store;

    private Loc() { }

    public static Loc Instance { get; } = new();

    public static AppLanguage Language { get; private set; } = AppLanguage.PortuguesePortugal;

    /// <summary>Cultura de formatação (datas, números) do idioma atual: pt-PT ou en-GB.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("pt-PT");

    public static string Code => Language == AppLanguage.English ? LanguageCodes.English : LanguageCodes.PortuguesePortugal;

    /// <summary>Indica que a escolha já foi feita (guardada) em vez de seguir o idioma do Windows.</summary>
    public static bool HasStoredChoice { get; private set; }

    /// <summary>Primeiro arranque: há onde guardar a escolha mas ainda não existe nenhuma. Faz aparecer o ecrã de idioma antes de criar o cofre.</summary>
    public static bool FirstRunPending { get; private set; }

    public static event Action? LanguageChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Indexador para o XAML: <c>{loc:T Chave}</c> liga-se a <c>[Chave]</c>.</summary>
    public string this[string key] => Get(key);

    /// <summary>Lê a preferência guardada ou, se nunca foi escolhida, segue o idioma do Windows.</summary>
    public static void Initialize(ILanguagePreferenceStore? store, CultureInfo? systemUiCulture = null)
    {
        _store = store;
        var stored = store?.Load();
        HasStoredChoice = LanguageCodes.IsSupported(stored);
        FirstRunPending = store is not null && !HasStoredChoice;
        var language = HasStoredChoice
            ? (stored == LanguageCodes.English ? AppLanguage.English : AppLanguage.PortuguesePortugal)
            : FromSystem(systemUiCulture ?? CultureInfo.CurrentUICulture);
        Apply(language);
    }

    /// <summary>Fecha o ecrã de primeira escolha: guarda o idioma atual (o do Windows, se a pessoa o aceitou tal como estava).</summary>
    public static void CompleteFirstRun()
    {
        FirstRunPending = false;
        SetLanguage(Language, persist: true);
    }

    public static AppLanguage FromSystem(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase) ? AppLanguage.English : AppLanguage.PortuguesePortugal;

    /// <summary>Muda o idioma já e (por omissão) guarda a escolha. Uma falha ao guardar não impede a mudança.</summary>
    public static void SetLanguage(AppLanguage language, bool persist = true)
    {
        if (language == Language && (!persist || HasStoredChoice)) return;
        Apply(language);
        if (!persist) return;
        try { _store?.Save(Code); HasStoredChoice = true; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { }
    }

    private static void Apply(AppLanguage language)
    {
        var changed = language != Language;
        Language = language;
        Culture = CultureInfo.GetCultureInfo(language == AppLanguage.English ? "en-GB" : "pt-PT");
        CultureInfo.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        if (!changed) return;
        Instance.PropertyChanged?.Invoke(Instance, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke();
    }

    /// <summary>Texto da chave no idioma atual; cai no português e, por fim, na própria chave (nunca lança).</summary>
    public static string Get(string key)
    {
        if (Language == AppLanguage.English && EnglishTable.Value.TryGetValue(key, out var english)) return english;
        return PortugueseTable.Value.TryGetValue(key, out var portuguese) ? portuguese : key;
    }

    /// <summary>
    /// Traduz uma mensagem em português vinda de uma camada que não conhece a interface (Core/Application/Infrastructure):
    /// procura o texto exato no português e devolve o inglês da mesma chave. Sem correspondência (ou em português),
    /// devolve a mensagem tal como veio.
    /// </summary>
    public static string Tr(string? portugueseMessage)
    {
        if (string.IsNullOrEmpty(portugueseMessage)) return portugueseMessage ?? "";
        if (Language == AppLanguage.PortuguesePortugal) return portugueseMessage;
        return ReverseTable.Value.TryGetValue(portugueseMessage, out var key) && EnglishTable.Value.TryGetValue(key, out var english) ? english : portugueseMessage;
    }

    /// <summary>Texto da chave num idioma concreto (por exemplo, para reconhecer mensagens nos dois idiomas).</summary>
    public static string Get(AppLanguage language, string key)
    {
        var table = language == AppLanguage.English ? EnglishTable.Value : PortugueseTable.Value;
        return table.TryGetValue(key, out var value) ? value : key;
    }

    /// <summary>Indica se o valor é o texto da chave em qualquer dos idiomas (para repor sentinelas como «Todas» ao mudar de idioma).</summary>
    public static bool Matches(string? value, string key) => value == Get(AppLanguage.PortuguesePortugal, key) || value == Get(AppLanguage.English, key);

    /// <summary>Texto da chave formatado com <c>{0}</c>, <c>{1}</c>… na cultura do idioma atual.</summary>
    public static string Get(string key, params object?[] args) => string.Format(Culture, Get(key), args);

    /// <summary>Singular (<c>n == 1</c>) ou plural, ambos com <c>{0}</c> para o número, na cultura do idioma atual.</summary>
    public static string Plural(int n, string oneKey, string otherKey) => Get(n == 1 ? oneKey : otherKey, n);

    /// <summary>Usado pelos testes de cobertura: todas as chaves de um idioma.</summary>
    internal static IReadOnlyDictionary<string, string> Table(AppLanguage language) =>
        language == AppLanguage.English ? EnglishTable.Value : PortugueseTable.Value;

    /// <summary>Só para testes: fixa o idioma sem ler nem guardar preferências.</summary>
    internal static void UseForTests(AppLanguage language) { _store = null; FirstRunPending = false; HasStoredChoice = false; Apply(language); }

    private static IReadOnlyDictionary<string, string> ReadTable(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PocketVault.Localization." + name)
            ?? throw new InvalidOperationException("O ficheiro de textos " + name + " não está incorporado.");
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var data in XDocument.Load(stream).Root!.Elements("data"))
            table[data.Attribute("name")!.Value] = data.Element("value")?.Value ?? "";
        return table;
    }
}
