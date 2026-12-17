// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>Sessão de conta (autenticação ≠ chave). Nada aqui permite decifrar o cofre (ADR-0064).</summary>
/// <param name="StepUp">Reautenticação recente (MFA/passkey) da conta. Um cookie de sessão roubado NÃO a tem.</param>
public sealed record PocSession(Guid AccountId, bool StepUp = false);

public enum Outcome { Ok, AlreadyPresent, Conflict, Forbidden, ProofRejected, Invalid, NotFound, Disabled, StepUpRequired, TooEarly }

public enum KitState : byte { Pending = 1, Active = 2, Superseded = 3, Withdrawn = 4 }

/// <summary>Cabeçalho tal como o servidor o guarda: só texto cifrado e metadados públicos de KDF.</summary>
public sealed record HeaderDto(int Generation, byte FormatVersion, uint SchemaVersion, Guid VaultId, short KdfAlgorithm,
    int KdfMemoryKiB, int KdfIterations, int KdfParallelism, byte[] Salt, Guid VaultKeyId, byte[] WrappedVaultKey);

public sealed record RecordDto(Guid RecordId, long Revision, byte[] Envelope);

/// <summary>Material do kit que o servidor guarda: descriptor PVKR v1 (cifrado) e a CHAVE PÚBLICA de prova (P-256, 65 B).</summary>
public sealed record KitMaterial(long KitGeneration, Guid RecoveryId, byte[] Descriptor, byte[] ProofPublicKey);

/// <summary>Desafio de uso único, ligado a conta, cofre e validade (anti-repetição).</summary>
public sealed record Challenge(Guid Id, byte[] Nonce);

/// <summary>Assinatura ECDSA P-256 (P1363) sobre a mensagem canónica do pedido; nunca um segredo reutilizável.</summary>
public sealed record KitSignature(Guid ChallengeId, byte[] Signature);

public sealed record StageKitRequest(Guid VaultId, KitMaterial Kit, KitSignature? CurrentKitProof);

public sealed record RecoverRequest(Guid VaultId, int ExpectedHeaderGeneration, HeaderDto NewHeader,
    KitSignature Proof, KitMaterial NewKit);

public sealed record KitPublic(long KitGeneration, Guid RecoveryId, byte[] Descriptor, KitState State, byte[] ProofPublicKey);

public interface IPocServer
{
    Outcome InitializeHeader(PocSession session, HeaderDto header);
    HeaderDto? GetHeader(PocSession session, Guid vaultId);
    Outcome PutRecord(PocSession session, Guid vaultId, RecordDto record, long expectedRevision);
    IReadOnlyList<RecordDto> GetRecords(PocSession session, Guid vaultId);
    Challenge? IssueChallenge(PocSession session, Guid vaultId);
    Outcome StageKit(PocSession session, StageKitRequest request);
    Outcome ActivateKit(PocSession session, Guid vaultId, long kitGeneration, KitSignature proofOfNewKey);
    Outcome WithdrawPendingKit(PocSession session, Guid vaultId);
    Outcome RevokeImmatureKit(PocSession session, Guid vaultId);
    IReadOnlyList<KitPublic> GetKits(PocSession session, Guid vaultId);
    Outcome RecoverHeader(PocSession session, RecoverRequest request);
}

public enum ProofAction : byte { ReplaceKit = 1, RecoverHeader = 2, ActivateKit = 3 }

/// <summary>
/// Prova de posse do kit por desafio-resposta (ADR-0103 revisto). O kit nunca sai do cliente nem é derivado para o servidor:
/// deriva-se dele (HKDF-SHA256, rótulos próprios, padrão de rejeição de RFC 9180 §7.1.3) um par ECDSA P-256; o servidor guarda só a
/// chave pública e verifica uma assinatura sobre (desafio, cofre, geração, kit ativo, hash do cabeçalho novo, hash do kit novo).
/// </summary>
public static class KitProof
{
    private const string SeedLabel = "PocketVault/web-kit/proof-seed/v1";
    private const string ScalarLabel = "PocketVault/web-kit/proof-scalar/v1";
    private const string MessageLabel = "PocketVault/web-kit/proof-message/v1";
    private static readonly BigInteger CurveOrder = BigInteger.Parse("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551", System.Globalization.NumberStyles.HexNumber);

    public static byte[] DeriveScalar(ReadOnlySpan<byte> kitKey, Guid vaultId, Guid recoveryId)
    {
        var info = Concat(Encoding.ASCII.GetBytes(SeedLabel), GuidBytes(vaultId), GuidBytes(recoveryId));
        var seed = HKDF.DeriveKey(HashAlgorithmName.SHA256, kitKey.ToArray(), 32, salt: null, info: info);
        for (var counter = 0; counter < 256; counter++)
        {
            var candidate = HKDF.Expand(HashAlgorithmName.SHA256, seed, 32, Concat(Encoding.ASCII.GetBytes(ScalarLabel), [(byte)counter]));
            var value = new BigInteger(candidate, isUnsigned: true, isBigEndian: true);
            if (value > BigInteger.Zero && value < CurveOrder) return candidate;
        }
        throw new CryptographicException("Falha de derivação do escalar.");
    }

    public static ECDsa SigningKey(ReadOnlySpan<byte> kitKey, Guid vaultId, Guid recoveryId)
    {
        var key = ECDsa.Create();
        key.ImportParameters(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = DeriveScalar(kitKey, vaultId, recoveryId) });
        return key;
    }

    public static byte[] PublicKey(ReadOnlySpan<byte> kitKey, Guid vaultId, Guid recoveryId)
    {
        using var key = SigningKey(kitKey, vaultId, recoveryId);
        var q = key.ExportParameters(false).Q;
        return Concat([0x04], q.X!, q.Y!);
    }

    /// <summary>Mensagem canónica de comprimento fixo (sem ambiguidade de concatenação).</summary>
    public static byte[] Message(ProofAction action, ReadOnlySpan<byte> nonce, Guid vaultId, int headerGeneration,
        Guid activeRecoveryId, long activeKitGeneration, ReadOnlySpan<byte> newHeaderHash, ReadOnlySpan<byte> newKitHash)
    {
        if (nonce.Length != 32 || newHeaderHash.Length != 32 || newKitHash.Length != 32) throw new ArgumentException("Tamanho inválido.");
        var label = Encoding.ASCII.GetBytes(MessageLabel);
        var m = new byte[label.Length + 1 + 32 + 16 + 4 + 16 + 8 + 32 + 32];
        var o = 0;
        label.CopyTo(m, o); o += label.Length;
        m[o++] = (byte)action;
        nonce.CopyTo(m.AsSpan(o, 32)); o += 32;
        vaultId.TryWriteBytes(m.AsSpan(o, 16), bigEndian: true, out _); o += 16;
        BinaryPrimitives.WriteInt32BigEndian(m.AsSpan(o, 4), headerGeneration); o += 4;
        activeRecoveryId.TryWriteBytes(m.AsSpan(o, 16), bigEndian: true, out _); o += 16;
        BinaryPrimitives.WriteInt64BigEndian(m.AsSpan(o, 8), activeKitGeneration); o += 8;
        newHeaderHash.CopyTo(m.AsSpan(o, 32)); o += 32;
        newKitHash.CopyTo(m.AsSpan(o, 32));
        return m;
    }

    public static byte[] HeaderHash(HeaderDto h)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("PocketVault/web-kit/header-hash/v1"u8);
        Span<byte> number = stackalloc byte[4];
        hash.AppendData([h.FormatVersion]);
        BinaryPrimitives.WriteUInt32BigEndian(number, h.SchemaVersion); hash.AppendData(number);
        hash.AppendData(GuidBytes(h.VaultId));
        BinaryPrimitives.WriteInt16BigEndian(number[..2], h.KdfAlgorithm); hash.AppendData(number[..2]);
        BinaryPrimitives.WriteInt32BigEndian(number, h.KdfMemoryKiB); hash.AppendData(number);
        BinaryPrimitives.WriteInt32BigEndian(number, h.KdfIterations); hash.AppendData(number);
        BinaryPrimitives.WriteInt32BigEndian(number, h.KdfParallelism); hash.AppendData(number);
        hash.AppendData(h.Salt);
        hash.AppendData(GuidBytes(h.VaultKeyId));
        BinaryPrimitives.WriteInt32BigEndian(number, h.WrappedVaultKey.Length); hash.AppendData(number);
        hash.AppendData(h.WrappedVaultKey);
        return hash.GetHashAndReset();
    }

    public static byte[] KitHash(KitMaterial kit) => SHA256.HashData(Concat("PocketVault/web-kit/kit-hash/v1"u8.ToArray(), kit.Descriptor, kit.ProofPublicKey));

    public static byte[] Sign(ECDsa key, byte[] message) => key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public static bool Verify(ReadOnlySpan<byte> publicKey, byte[] message, byte[] signature)
    {
        if (publicKey.Length != 65 || publicKey[0] != 0x04 || signature.Length != 64) return false;
        try
        {
            using var key = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = publicKey.Slice(1, 32).ToArray(), Y = publicKey.Slice(33, 32).ToArray() }
            });
            return key.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException) { return false; }
    }

    private static byte[] GuidBytes(Guid g) { var b = new byte[16]; g.TryWriteBytes(b, bigEndian: true, out _); return b; }
    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
