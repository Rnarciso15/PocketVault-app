// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Localization;

/// <summary>
/// A escolha de idioma da interface do Desktop (ADR-0107). Guarda apenas um código da lista fechada
/// <see cref="LanguageCodes"/>; <c>null</c> significa «nunca escolhido», caso em que a aplicação segue o idioma do Windows.
/// É uma preferência local ao dispositivo: nunca vai para o cofre, para o Registry nem para a rede. Falhas de leitura
/// contam como «nunca escolhido»; uma falha de escrita é do chamador.
/// </summary>
public interface ILanguagePreferenceStore
{
    string? Load();
    void Save(string languageCode);
}

/// <summary>Os códigos de idioma aceites pela interface (lista fechada; qualquer outro valor é ignorado).</summary>
public static class LanguageCodes
{
    public const string PortuguesePortugal = "pt-PT";
    public const string English = "en";

    public static bool IsSupported(string? code) => code is PortuguesePortugal or English;
}
