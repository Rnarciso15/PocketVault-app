// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.Application.Security;

/// <summary>
/// Fonte do intervalo de sufixos (Pwned Passwords, ADR-0113). Recebe só o prefixo de 5 caracteres hexadecimais; a
/// implementação HTTP vive fora de Application (projeto de transporte) e nunca vê a password nem o hash completo.
/// </summary>
public interface IPwnedRangeSource
{
    /// <summary>Texto da resposta: linhas <c>SUFIXO:CONTAGEM</c>. Lança em falha de rede (falha fechada).</summary>
    Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken);
}

/// <summary>Resultado de uma verificação: <see cref="Count"/> aparições conhecidas (0 = não encontrada).</summary>
public readonly record struct PwnedResult(int Count)
{
    public bool IsExposed => Count > 0;
}

/// <summary>
/// Verificação por k-anonimato: o SHA-1 da password é calculado localmente (formato do serviço, não uma escolha
/// criptográfica do cofre), só os 5 primeiros caracteres seguem na consulta e a comparação do sufixo é local.
/// A password e o hash completo nunca são registados nem devolvidos.
/// </summary>
public sealed class PwnedPasswordChecker(IPwnedRangeSource source)
{
    public const int PrefixLength = 5;
    private readonly IPwnedRangeSource _source = source ?? throw new ArgumentNullException(nameof(source));

    public async Task<PwnedResult> CheckAsync(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var (prefix, suffix) = Split(password);
        var body = await _source.GetRangeAsync(prefix, cancellationToken).ConfigureAwait(false);
        return new PwnedResult(CountInRange(body, suffix));
    }

    /// <summary>SHA-1 em maiúsculas hexadecimais, dividido em prefixo (5) e sufixo (35). O buffer da password é zerado.</summary>
    public static (string Prefix, string Suffix) Split(string password)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        try
        {
            var hash = Convert.ToHexString(SHA1.HashData(bytes));
            return (hash[..PrefixLength], hash[PrefixLength..]);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    /// <summary>
    /// Procura o sufixo no texto devolvido. Linhas de enchimento (<c>Add-Padding</c>) têm contagem 0 e contam como ausência.
    /// Linhas mal formadas são ignoradas.
    /// </summary>
    public static int CountInRange(string body, string suffix)
    {
        ArgumentNullException.ThrowIfNull(body);
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            var colon = line.IndexOf(':');
            if (colon != suffix.Length || !line.AsSpan(0, colon).Equals(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            return int.TryParse(line.AsSpan(colon + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) && count > 0 ? count : 0;
        }
        return 0;
    }

    /// <summary>Verdadeiro se o texto é um prefixo válido (5 hexadecimais); usado também pelo relé do servidor Web.</summary>
    public static bool IsValidPrefix(string? prefix) =>
        prefix is { Length: PrefixLength } && prefix.All(Uri.IsHexDigit);
}
