// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.ExternalLogin;

/// <summary>
/// Configuração <c>PocketVault:ExternalLogin</c>. Desligado por omissão: sem identificadores e segredos de cada fornecedor (que
/// vêm de variáveis de ambiente ou do cofre de segredos do alojamento, nunca do repositório) o fornecedor não aparece na interface.
/// </summary>
public sealed class ExternalLoginOptions
{
    public const string SectionName = "PocketVault:ExternalLogin";

    /// <summary>Origem pública (https) usada para construir o endereço de retorno registado no fornecedor.</summary>
    public string? PublicOrigin { get; set; }
    public GoogleOptions Google { get; set; } = new();

    public sealed class GoogleOptions
    {
        public string? ClientId { get; set; }
        public string? ClientSecret { get; set; }
    }

    public Uri? RedirectUri(ExternalProvider provider) =>
        Uri.TryCreate(PublicOrigin, UriKind.Absolute, out var origin) && origin.Scheme == Uri.UriSchemeHttps
            ? new Uri(origin, $"/api/auth/external/{ProviderName(provider)}/callback")
            : null;

    public static string ProviderName(ExternalProvider provider) => provider switch
    {
        ExternalProvider.Google => "google",
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    public static bool TryParseProvider(string? name, out ExternalProvider provider)
    {
        provider = name switch { "google" => ExternalProvider.Google, _ => default };
        return provider != default;
    }
}
