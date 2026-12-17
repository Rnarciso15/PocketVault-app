// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;

namespace PocketVault.UnitTests;

/// <summary>
/// O cofre não transporta dados pela rede; transportes Desktop só vivem nas fronteiras autorizadas.
/// </summary>
/// <remarks>
/// O sync usa <c>PocketVault.Sync</c>; ADR-0057 acrescenta apenas um adaptador de metadados/instalador
/// público em <c>PocketVault.Infrastructure.Updates</c>. Core e Application continuam offline;
/// App só compõe os adaptadores aprovados e nenhuma outra área de Infrastructure ganha rede.
/// </remarks>
public sealed class NetworkBoundaryTests
{
    /// <summary>
    /// Assemblies que só existem para falar com a rede. O compilador só as referencia quando algum
    /// tipo delas é mesmo usado, portanto a sua ausência é evidência e não uma convenção de nomes.
    /// </summary>
    private static readonly string[] NetworkAssemblies =
        ["System.Net.Http", "System.Net.Sockets", "System.Net.Requests", "System.Net.NameResolution", "System.Net.WebSockets"];

    /// <summary>As camadas que têm de continuar a funcionar sem rede nenhuma.</summary>
    private static readonly string[] Offline = ["PocketVault.Core", "PocketVault.Application"];

    public static TheoryData<string> OfflineAssemblies() => [.. Offline];

    [Theory]
    [MemberData(nameof(OfflineAssemblies))]
    public void TheVaultAssembliesReferenceNothingThatSpeaksToANetwork(string name)
    {
        var assembly = Load(name);

        var referenced = assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(reference => reference is not null && NetworkAssemblies.Contains(reference))
            .ToArray();

        Assert.True(referenced.Length == 0,
            $"{name} references {string.Join(", ", referenced)}. This guard covers the current standalone Windows implementation; revise it with the approved ADR-0037 Server/API integration design.");
    }

    /// <summary>
    /// Nenhum tipo público destas camadas expõe um endereço, um cliente HTTP ou uma resposta. Uma
    /// assinatura assim seria o primeiro passo para a rede entrar sem passar pela referência.
    /// </summary>
    [Theory]
    [MemberData(nameof(OfflineAssemblies))]
    public void NoPublicSurfaceCarriesANetworkType(string name)
    {
        var offenders = (
            from type in Load(name).GetTypes().Where(type => type.IsPublic)
            from member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            from used in TypesOf(member)
            where used.Namespace?.StartsWith("System.Net", StringComparison.Ordinal) == true
            select $"{type.Name}.{member.Name} -> {used.FullName}").Distinct().ToArray();

        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));
    }

    /// <summary>
    /// O controlo positivo: sem ele os dois testes acima passariam mesmo com a deteção partida.
    /// </summary>
    [Fact]
    public void TheDetectionWorks()
    {
        var sync = typeof(Sync.SyncChangeReader).Assembly;

        Assert.Contains("System.Net.Http", sync.GetReferencedAssemblies().Select(reference => reference.Name));
        Assert.DoesNotContain(sync.GetName().Name, Offline);
    }

    [Fact]
    public void InfrastructureNetworkTransportIsLimitedToApprovedUpdateAdapter()
    {
        var infrastructure = Load("PocketVault.Infrastructure");
        var references = infrastructure.GetReferencedAssemblies().Select(reference => reference.Name)
            .Where(reference => reference is not null && NetworkAssemblies.Contains(reference)).ToArray();
        Assert.Equal(new string?[] { "System.Net.Http" }, references);

        var offenders = (
            from type in infrastructure.GetTypes().Where(type => type.IsPublic
                && !type.Namespace!.StartsWith("PocketVault.Infrastructure.Updates", StringComparison.Ordinal))
            from member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            from used in TypesOf(member)
            where used.Namespace?.StartsWith("System.Net", StringComparison.Ordinal) == true
            select $"{type.Name}.{member.Name} -> {used.FullName}").Distinct().ToArray();
        Assert.Empty(offenders);
        Assert.Contains("System.Net.Http", typeof(Infrastructure.Updates.HttpUpdateFeed).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name));
    }

    [Fact]
    public void AppNetworkTypesAreLimitedToSyncTransportFactory()
    {
        var app = Load("PocketVault.App");
        var networkTypes = from type in app.GetTypes()
            from member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            from used in TypesOf(member)
            where used.Namespace?.StartsWith("System.Net", StringComparison.Ordinal) == true
            select type.FullName;
        var approvedTypes = new[] { "PocketVault.App.DesktopSyncRuntimeFactory", "PocketVault.App.DesktopSyncRuntime" };
        // Diagnóstico opt-in (POCKETVAULT_DIAGNOSTIC_EXTENSION_ID): só 127.0.0.1, origem exata, sem acesso ao cofre.
        // Inclui os tipos gerados pelo compilador (async/closures) da própria classe.
        const string diagnosticBridge = "PocketVault.App.BrowserIntegration.BrowserDiagnosticBridge";
        Assert.All(networkTypes.Distinct(), name => Assert.True(
            approvedTypes.Contains(name) || name == diagnosticBridge || name!.StartsWith(diagnosticBridge + "+", StringComparison.Ordinal),
            $"Tipo App com rede fora da lista aprovada: {name}"));
    }

    private static IEnumerable<Type> TypesOf(MemberInfo member) => member switch
    {
        MethodBase method => method.GetParameters().Select(parameter => parameter.ParameterType)
            .Append(method is MethodInfo returning ? returning.ReturnType : typeof(void)),
        PropertyInfo property => [property.PropertyType],
        FieldInfo field => [field.FieldType],
        EventInfo { EventHandlerType: { } handler } => [handler],
        _ => []
    };

    private static Assembly Load(string name) => name switch
    {
        "PocketVault.Core" => typeof(VaultRecordRevision).Assembly,
        "PocketVault.Application" => typeof(VaultService).Assembly,
        "PocketVault.Infrastructure" => typeof(Infrastructure.Persistence.SqliteVaultRepository).Assembly,
        "PocketVault.App" => typeof(App.ShellViewModel).Assembly,
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };
}
