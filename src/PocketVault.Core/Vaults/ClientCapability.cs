// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Vaults;

/// <summary>Como o cabeçalho de capacidade chegou ao servidor (ADR-0063, modo observação).</summary>
public enum ClientCapabilityDeclaration
{
    /// <summary>Sem cabeçalho: clientes anteriores à Fase 0 não o conhecem.</summary>
    Absent = 0,
    Valid = 1,
    /// <summary>Vazio, não numérico, com sinal, zeros à esquerda, fração ou fora do intervalo.</summary>
    Invalid = 2,
    /// <summary>Mais de um cabeçalho, ou valores separados por vírgula.</summary>
    Repeated = 3,
    /// <summary>Mais longo do que qualquer valor legítimo.</summary>
    Excessive = 4
}

/// <summary>Resultado de ler o cabeçalho. <see cref="Effective"/> é o que o servidor pode assumir: 0 sempre que não é válido.</summary>
public readonly record struct ClientCapabilityReading(ClientCapabilityDeclaration Declaration, int Declared)
{
    /// <summary>A capacidade que o servidor trata como declarada. Declarada não é demonstrada nem garantida.</summary>
    public int Effective => Declaration == ClientCapabilityDeclaration.Valid ? Declared : 0;

    /// <summary>Etiqueta de cardinalidade fechada para métricas: nunca ecoa o valor recebido.</summary>
    public string Label => Declaration switch
    {
        ClientCapabilityDeclaration.Absent => "absent",
        ClientCapabilityDeclaration.Invalid => "invalid",
        ClientCapabilityDeclaration.Repeated => "repeated",
        ClientCapabilityDeclaration.Excessive => "excessive",
        _ => Declared switch { 0 => "0", 1 => "1", _ => "newer" }
    };
}

/// <summary>
/// Capacidade que um binário declara em cada escrita (ADR-0063). 1 significa «preserva membros desconhecidos do
/// payload» (Fase 0 do ADR-0062). É uma <b>declaração do cliente</b>: não é prova nem protege contra falsificação;
/// serve para observar quantos clientes antigos ainda escrevem. Nesta fase nada recusa uma escrita por causa dela.
/// </summary>
public static class ClientCapability
{
    public const string HeaderName = "X-PV-Client-Capability";

    /// <summary>Preserva membros desconhecidos do payload das credenciais (ADR-0062, Fase 0).</summary>
    public const int PreservesUnknownMembers = 1;

    /// <summary>O que este binário declara.</summary>
    public const int Current = PreservesUnknownMembers;

    private const int MaximumHeaderLength = 8;
    private const int MaximumDigits = 3;

    /// <summary>O valor que um cliente envia, em texto canónico.</summary>
    public static string CurrentHeaderValue => Current.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Lê os valores do cabeçalho. Nunca lança: ausente, repetido, enorme ou malformado dão uma leitura determinística
    /// com <see cref="ClientCapabilityReading.Effective"/> igual a 0.
    /// </summary>
    public static ClientCapabilityReading Read(IReadOnlyList<string?>? values)
    {
        if (values is null || values.Count == 0) return new(ClientCapabilityDeclaration.Absent, 0);
        if (values.Count > 1) return new(ClientCapabilityDeclaration.Repeated, 0);

        var text = values[0];
        if (string.IsNullOrEmpty(text)) return new(ClientCapabilityDeclaration.Invalid, 0);
        if (text.Length > MaximumHeaderLength) return new(ClientCapabilityDeclaration.Excessive, 0);
        if (text.Contains(',')) return new(ClientCapabilityDeclaration.Repeated, 0);

        // Só dígitos ASCII, sem espaços, sinal nem zeros à esquerda.
        if (text.Length > MaximumDigits || (text.Length > 1 && text[0] == '0'))
            return new(ClientCapabilityDeclaration.Invalid, 0);
        var value = 0;
        foreach (var character in text)
        {
            if (character is < '0' or > '9') return new(ClientCapabilityDeclaration.Invalid, 0);
            value = (value * 10) + (character - '0');
        }

        return new(ClientCapabilityDeclaration.Valid, value);
    }
}
