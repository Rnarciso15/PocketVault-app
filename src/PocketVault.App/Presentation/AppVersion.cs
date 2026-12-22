// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// A versão que se mostra em Definições › Sobre, lida dos metadados da própria compilação.
/// </summary>
/// <remarks>
/// <para>Nunca escrita à mão: <c>scripts/publish-portable.ps1 -Version 0.5.0</c> grava-a em
/// <see cref="AssemblyInformationalVersionAttribute"/>, e é isso que aqui se lê. O nome do artefacto
/// publicado não define a localização dos dados persistentes, que continuam em AppData. Uma compilação
/// sem <c>-Version</c> mostra a versão por omissão do SDK (1.0.0), e essa é a verdade dessa
/// compilação.</para>
///
/// <para>O SDK acrescenta <c>+&lt;commit&gt;</c> à versão informativa. O número fica à vista; o
/// commit, encurtado, fica como detalhe da compilação.</para>
/// </remarks>
public sealed record AppVersion(string Number, string? Build)
{
    public static AppVersion Current { get; } = From(typeof(AppVersion).Assembly);

    public string Title => Loc.Get("AppVersion_PocketVault0", Number);
    public bool HasBuild => Build is not null;

    public static AppVersion From(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
            return new AppVersion(assembly.GetName().Version?.ToString(3) ?? Loc.Get("AppVersion_Desconhecida"), null);
        return Parse(informational);
    }

    public static AppVersion Parse(string informational)
    {
        var plus = informational.IndexOf('+');
        if (plus < 0) return new AppVersion(informational.Trim(), null);
        var build = informational[(plus + 1)..].Trim();
        return new AppVersion(informational[..plus].Trim(), build.Length == 0 ? null : build[..Math.Min(7, build.Length)]);
    }
}
