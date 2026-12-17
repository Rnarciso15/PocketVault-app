// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Hosting;

/// <summary>
/// O estado da comporta de escrita (<see cref="VaultWriteSwitch.IsOn"/>) calculado uma vez no arranque. Há rotas de escrita
/// sempre mapeadas (a criação do cabeçalho do cofre) que a consultam; com o direito Cloud real (ADR-0097) um direito ativo
/// já não basta para escrever em Production sem o gate de backup.
/// </summary>
public sealed record VaultWritesGate(bool Enabled);

/// <summary>
/// Se as rotas de escrita cifrada estão ligadas (ADR-0036). Em Development e Testing estão sempre; em Produção só quando
/// <c>Vault:WritesEnabled</c> é verdadeiro, e por omissão não é.
/// </summary>
/// <remarks>
/// É a comporta do arranque em produção: o site pode levar o código todo sem escrever nada, e a escrita só liga depois de
/// o backup completo (base, documentos e cópia fora do G4) estar provado a restaurar. Ligar e desligar é mudar uma linha
/// do <c>appsettings.Production.json</c>, sem publicar de novo.
/// </remarks>
public static class VaultWriteSwitch
{
    public const string WritesEnabledKey = "Vault:WritesEnabled";
    public const string DocumentsPathKey = "Vault:DocumentsPath";
    public const string ReplicaSourceKey = "Vault:ReplicaSource";

    public static bool IsOn(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() || environment.IsEnvironment("Testing") || WritesEnabledInConfiguration(configuration);

    /// <summary>Só um «true» explícito liga. Um valor que não é booleano deixa desligado, e nunca rebenta nem liga por engano.</summary>
    private static bool WritesEnabledInConfiguration(IConfiguration configuration) =>
        bool.TryParse(configuration[WritesEnabledKey], out var enabled) && enabled;

    /// <summary>
    /// Se as leituras vêm do armazém em vez do ficheiro (ADR-0036, F3). Só <c>Vault:ReplicaSource=Store</c> (sem
    /// distinguir maiúsculas) liga; qualquer outro valor, incluindo em falta, fica no comportamento de sempre — o
    /// ficheiro <c>replica\vault.json</c>. Trocar é mudar uma linha do <c>appsettings.Production.json</c>: o operador
    /// só a muda depois de importar a réplica validada e confirmar as contagens.
    /// </summary>
    public static bool ReadsFromStore(IConfiguration configuration) =>
        string.Equals(configuration[ReplicaSourceKey], "Store", StringComparison.OrdinalIgnoreCase);
}
