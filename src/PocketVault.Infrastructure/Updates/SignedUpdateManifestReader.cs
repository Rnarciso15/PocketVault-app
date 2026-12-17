// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketVault.Application.Updates;

namespace PocketVault.Infrastructure.Updates;

/// <summary>Valida a assinatura dos bytes exatos antes de interpretar o manifesto.</summary>
public sealed class SignedUpdateManifestReader(UpdateSigningKeyRing keyRing)
{
    public const int MaximumManifestBytes = 64 * 1024;
    public const int MaximumSignatureBytes = 64;
    public const long MaximumPackageBytes = 256L * 1024 * 1024;
    public const int MaximumReleaseNotesBytes = 4 * 1024;

    private static readonly HashSet<string> ExpectedProperties = new(StringComparer.Ordinal)
    {
        "schemaVersion", "keyId", "version", "channel", "architecture", "packageUrl",
        "packageLength", "sha256", "releaseNotes"
    };

    private readonly UpdateSigningKeyRing _keyRing = keyRing ?? throw new ArgumentNullException(nameof(keyRing));

    public bool HasTrustedKeys => _keyRing.HasTrustedKeys;

    public UpdateRelease Read(ReadOnlyMemory<byte> manifest, ReadOnlyMemory<byte> signature)
    {
        if (manifest.Length is < 1 or > MaximumManifestBytes || signature.Length != MaximumSignatureBytes
            || !_keyRing.HasTrustedKeys)
            throw InvalidManifest();

        var signedBy = VerifyExactBytes(manifest.Span, signature.Span);
        if (signedBy is null) throw InvalidManifest();

        try
        {
            using var document = JsonDocument.Parse(manifest, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw InvalidManifest();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!names.Add(property.Name) || !ExpectedProperties.Contains(property.Name)) throw InvalidManifest();
            }
            if (!names.SetEquals(ExpectedProperties)) throw InvalidManifest();

            if (root.GetProperty("schemaVersion").ValueKind != JsonValueKind.Number
                || !root.GetProperty("schemaVersion").TryGetInt32(out var schemaVersion) || schemaVersion != 1)
                throw InvalidManifest();

            var keyId = RequiredString(root, "keyId", 64);
            if (!string.Equals(keyId, signedBy, StringComparison.Ordinal)) throw InvalidManifest();
            var version = RequiredString(root, "version", 128);
            if (!SemanticVersion.TryParse(version, out var semanticVersion) || semanticVersion.IsPrerelease) throw InvalidManifest();
            var channel = RequiredString(root, "channel", 16);
            var architecture = RequiredString(root, "architecture", 32);
            if (channel != "stable" || architecture != "win-x64") throw InvalidManifest();

            var packageUrlText = RequiredString(root, "packageUrl", 2048);
            if (!Uri.TryCreate(packageUrlText, UriKind.Absolute, out var packageUri)
                || packageUri.Scheme != Uri.UriSchemeHttps || packageUri.Port != 443
                || !string.IsNullOrEmpty(packageUri.UserInfo) || !string.IsNullOrEmpty(packageUri.Fragment)
                || !IsApprovedHost(packageUri.IdnHost))
                throw InvalidManifest();

            var lengthElement = root.GetProperty("packageLength");
            if (lengthElement.ValueKind != JsonValueKind.Number || !lengthElement.TryGetInt64(out var packageLength)
                || packageLength is < 1 or > MaximumPackageBytes)
                throw InvalidManifest();

            var sha256 = RequiredString(root, "sha256", 64);
            if (sha256.Length != 64 || sha256.Any(character => !char.IsAsciiHexDigit(character))
                || sha256.Any(char.IsAsciiLetterUpper))
                throw InvalidManifest();

            var releaseNotes = RequiredString(root, "releaseNotes", MaximumReleaseNotesBytes);
            if (Encoding.UTF8.GetByteCount(releaseNotes) > MaximumReleaseNotesBytes) throw InvalidManifest();

            return new UpdateRelease(version, channel, architecture, packageUri, packageLength, sha256, releaseNotes);
        }
        catch (JsonException)
        {
            throw InvalidManifest();
        }
        catch (FormatException)
        {
            throw InvalidManifest();
        }
        catch (ArgumentException)
        {
            throw InvalidManifest();
        }
    }

    private string? VerifyExactBytes(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature)
    {
        string? validKeyId = null;
        foreach (var candidate in _keyRing.Keys)
        {
            try
            {
                using var verifier = ECDsa.Create();
                verifier.ImportSubjectPublicKeyInfo(candidate.Value, out _);
                if (!verifier.VerifyData(manifest, signature, HashAlgorithmName.SHA256,
                        DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) continue;
                if (validKeyId is not null) return null;
                validKeyId = candidate.Key;
            }
            catch (CryptographicException)
            {
                // Chaves já validadas na construção; esta defesa impede que erro de plataforma saia à UI.
            }
        }
        return validKeyId;
    }

    private static string RequiredString(JsonElement root, string name, int maxCharacters)
    {
        var value = root.GetProperty(name);
        if (value.ValueKind != JsonValueKind.String) throw InvalidManifest();
        var text = value.GetString();
        if (string.IsNullOrEmpty(text) || text.Length > maxCharacters) throw InvalidManifest();
        return text;
    }

    private static bool IsApprovedHost(string host) =>
        string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static InvalidDataException InvalidManifest() => new("O manifesto de atualização não é válido.");
}
