// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Application.Vaults;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>
/// O «browser»: todas as chaves, o código do kit e o texto limpo existem só aqui. Em produção seria TypeScript
/// (BrowserCore) com vetores partilhados C#↔JS; aqui reutiliza-se o código C# já aceite (PVKR v1, PVLT v2, Argon2id).
/// </summary>
public sealed class PocClient(IPocServer server, PocSession session, IKeyDerivationService kdf, ICryptoService crypto, KdfParameters? kdfParameters = null, Dictionary<Guid, int>? persistedHighWater = null)
{
    public static readonly KdfParameters TestKdf = new(KdfParameters.MinimumMemoryKiB, 1, 1); // mínimo permitido; só para testes rápidos
    private readonly RecoveryKitCryptography _kitCrypto = new(crypto);

    /// <summary>Estado local da preparação do kit: o código mostrado ao utilizador e o material já enviado como Pendente.</summary>
    public sealed class KitPreparation : IDisposable
    {
        internal byte[] Key = [];
        public string Code { get; internal set; } = "";
        public long KitGeneration { get; internal set; }
        public void Dispose() { CryptographicOperations.ZeroMemory(Key); Code = ""; }
    }

    public sealed class Unlocked(PocClient owner, Guid vaultId, HeaderDto header, byte[] vek) : IDisposable
    {
        public Guid VaultId { get; } = vaultId;
        public HeaderDto Header { get; } = header;
        internal byte[] Vek { get; } = vek;
        internal PocClient Owner { get; } = owner;
        public void Dispose() => CryptographicOperations.ZeroMemory(Vek);
        internal byte[] VekCopy() => Vek.ToArray();
        public void PutEntry(Guid id, string text, long expectedRevision = 0) => Owner.PutEntry(this, id, text, expectedRevision);
        public Dictionary<Guid, string> ReadEntries() => Owner.ReadEntries(this);
    }

    /// <summary>Marca de água por cofre: um cliente nunca aceita uma geração inferior à que já viu (anti-regressão por um servidor/cache).</summary>
    private readonly Dictionary<Guid, int> _highWater = persistedHighWater ?? []; // em produção: armazenamento local (não é segredo)

    private void CheckNoDowngrade(HeaderDto dto)
    {
        lock (_highWater)
        {
            if (_highWater.TryGetValue(dto.VaultId, out var seen) && dto.Generation < seen)
                throw new InvalidOperationException($"Regressão de geração recusada ({dto.Generation} < {seen}).");
            _highWater[dto.VaultId] = Math.Max(dto.Generation, _highWater.GetValueOrDefault(dto.VaultId));
        }
    }

    // ---------- Cofre (caminho legado, formato inalterado) -------------------------------------------------------

    public Guid CreateVault(string password, string accountLabel = "")
    {
        var vaultId = Guid.NewGuid();
        var vek = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize);
        var salt = RandomNumberGenerator.GetBytes(16);
        var header = new VaultHeader(CryptoEnvelope.CurrentVersion, VaultHeaderContextCodec.NewVaultSchemaVersion, vaultId,
            KdfAlgorithm.Argon2id, kdfParameters ?? TestKdf, salt, Guid.NewGuid(), [0]); // o embrulho não entra no AAD; marcador só para validar o formato
        var wrapped = WrapVek(header, password, vek);
        CryptographicOperations.ZeroMemory(vek);
        var outcome = server.InitializeHeader(session, ToDto(header with { WrappedVaultKey = wrapped }, 0));
        if (outcome != Outcome.Ok) throw new InvalidOperationException($"InitializeHeader: {outcome}");
        return vaultId;
    }

    public Unlocked Unlock(Guid vaultId, string password)
    {
        var dto = server.GetHeader(session, vaultId) ?? throw new InvalidOperationException("Cofre não encontrado.");
        CheckNoDowngrade(dto);
        var header = ToHeader(dto);
        var vek = UnwrapVek(header, password);
        return new Unlocked(this, vaultId, dto, vek);
    }

    private void PutEntry(Unlocked u, Guid id, string text, long expectedRevision)
    {
        var env = crypto.Encrypt(Encoding.UTF8.GetBytes(text), u.Vek, EntryContext(u.Header, id));
        var outcome = server.PutRecord(session, u.VaultId, new RecordDto(id, expectedRevision, CryptoEnvelopeCodec.Serialize(env)), expectedRevision);
        if (outcome != Outcome.Ok) throw new InvalidOperationException($"PutRecord: {outcome}");
    }

    private Dictionary<Guid, string> ReadEntries(Unlocked u)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var record in server.GetRecords(session, u.VaultId))
        {
            var env = CryptoEnvelopeCodec.Deserialize(record.Envelope, u.VaultId);
            result[record.RecordId] = Encoding.UTF8.GetString(crypto.Decrypt(env, u.Vek));
        }
        return result;
    }

    // ---------- Kit: preparar → (confirmar) -------------------------------------------------------------------------

    /// <summary>Passo 1: gera o código, embrulha a VEK (PVKR v1) e envia como PENDENTE. Nada passa a depender do kit ainda.</summary>
    public KitPreparation PrepareKit(Unlocked u, byte[]? currentKitCode = null)
    {
        var prep = new KitPreparation { Key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize) };
        prep.Code = RecoveryKitKeyCodec.Format(prep.Key);
        var kits = server.GetKits(session, u.VaultId);
        prep.KitGeneration = (kits.Count == 0 ? 0 : kits.Max(k => k.KitGeneration)) + 1;
        var material = BuildKit(ToHeader(u.Header), prep.Key, u.Vek, prep.KitGeneration);
        KitSignature? proof = null;
        if (currentKitCode is not null)
            proof = Prove(u.VaultId, Encoding.ASCII.GetString(currentKitCode), kits.Single(k => k.State == KitState.Active),
                ProofAction.ReplaceKit, u.Header.Generation, new byte[32], material);
        var outcome = server.StageKit(session, new StageKitRequest(u.VaultId, material, proof));
        if (outcome != Outcome.Ok) { prep.Dispose(); throw new InvalidOperationException($"StageKit: {outcome}"); }
        return prep;
    }

    /// <summary>Passo 2: o utilizador reescreve o código; o cliente prova localmente que o descriptor Pendente abre a VEK e só então ativa.</summary>
    public void ConfirmKit(Unlocked u, KitPreparation prep, string typedCode)
    {
        KitSignature? activation = null;
        var typed = new byte[CryptoSizes.KeySize];
        try
        {
            if (!RecoveryKitKeyCodec.TryParse(typedCode, typed) || !CryptographicOperations.FixedTimeEquals(typed, prep.Key))
                throw new InvalidOperationException("O código reescrito não coincide.");
            var pending = server.GetKits(session, u.VaultId).Single(k => k.State == KitState.Pending && k.KitGeneration == prep.KitGeneration);
            using var vek = _kitCrypto.Unwrap(ToHeader(u.Header), RecoveryKitCodec.Deserialize(pending.Descriptor), typed);
            if (!CryptographicOperations.FixedTimeEquals(vek.Span, u.Vek)) throw new InvalidOperationException("O descriptor não abre a VEK deste cofre.");
            // O kit tem de poder AUTORIZAR a recuperação: a chave pública guardada tem de ser a derivada do código reescrito.
            if (!pending.ProofPublicKey.AsSpan().SequenceEqual(KitProof.PublicKey(typed, u.VaultId, pending.RecoveryId)))
                throw new InvalidOperationException("A chave de prova guardada não corresponde ao código.");
            // E o cliente prova que sabe assinar com ela (o servidor nunca ativa uma chave pública que ninguém sabe usar).
            var challenge = server.IssueChallenge(session, u.VaultId) ?? throw new InvalidOperationException("Sem desafio.");
            using var signing = KitProof.SigningKey(typed, u.VaultId, pending.RecoveryId);
            var message = KitProof.Message(ProofAction.ActivateKit, challenge.Nonce, u.VaultId, u.Header.Generation, pending.RecoveryId,
                pending.KitGeneration, new byte[32], new byte[32]);
            activation = new KitSignature(challenge.Id, KitProof.Sign(signing, message));
        }
        finally { CryptographicOperations.ZeroMemory(typed); }
        var outcome = server.ActivateKit(session, u.VaultId, prep.KitGeneration, activation!);
        if (outcome != Outcome.Ok) throw new InvalidOperationException($"ActivateKit: {outcome}");
    }

    /// <summary>Verifica (sem gravar) que o kit ativo abre a VEK da sessão — o equivalente Web de VerifyActiveKit do Desktop.</summary>
    public bool VerifyActiveKit(Unlocked u, string code)
    {
        var key = new byte[CryptoSizes.KeySize];
        try
        {
            var active = server.GetKits(session, u.VaultId).SingleOrDefault(k => k.State == KitState.Active);
            if (active is null || !RecoveryKitKeyCodec.TryParse(code, key)) return false;
            using var vek = _kitCrypto.Unwrap(ToHeader(u.Header), RecoveryKitCodec.Deserialize(active.Descriptor), key);
            return CryptographicOperations.FixedTimeEquals(vek.Span, u.Vek)
                && active.ProofPublicKey.AsSpan().SequenceEqual(KitProof.PublicKey(key, u.VaultId, active.RecoveryId));
        }
        catch (VaultAuthenticationException) { return false; }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    // ---------- Recuperação -------------------------------------------------------------------------------------------

    /// <summary>
    /// Esqueci a password: o código do kit + nova password. Tudo o que é criptografia acontece aqui; o servidor recebe um
    /// cabeçalho novo (mesma VEK, sal novo), o token de prova e um NOVO kit (Pendente). Devolve o cofre aberto e o novo código.
    /// </summary>
    public (Unlocked Vault, KitPreparation NewKit) Recover(Guid vaultId, string kitCode, string newPassword)
    {
        var dto = server.GetHeader(session, vaultId) ?? throw new InvalidOperationException("Cofre não encontrado.");
        var header = ToHeader(dto);
        var allKits = server.GetKits(session, vaultId);
        var active = allKits.SingleOrDefault(k => k.State == KitState.Active)
            ?? throw new InvalidOperationException("Este cofre não tem kit ativo.");
        var key = new byte[CryptoSizes.KeySize];
        byte[]? vek = null;
        try
        {
            if (!RecoveryKitKeyCodec.TryParse(kitCode, key)) throw new InvalidOperationException("Código do kit inválido.");
            using (var opened = _kitCrypto.Unwrap(header, RecoveryKitCodec.Deserialize(active.Descriptor), key)) vek = opened.Span.ToArray();

            var salt = RandomNumberGenerator.GetBytes(16);
            var replacement = header with { Salt = salt, WrappedVaultKey = [0] };
            var wrapped = WrapVek(replacement, newPassword, vek);
            replacement = replacement with { WrappedVaultKey = wrapped };
            // Verificação local ANTES de enviar: a nova password tem de abrir exatamente a mesma VEK.
            using (var check = new Unlocked(this, vaultId, ToDto(replacement, dto.Generation + 1), UnwrapVek(replacement, newPassword)))
                if (!CryptographicOperations.FixedTimeEquals(check.Vek, vek)) throw new InvalidOperationException("Verificação local falhou.");

            var newPrep = new KitPreparation { Key = RandomNumberGenerator.GetBytes(CryptoSizes.KeySize) };
            newPrep.Code = RecoveryKitKeyCodec.Format(newPrep.Key);
            newPrep.KitGeneration = allKits.Max(k => k.KitGeneration) + 1;
            var newKit = BuildKit(replacement, newPrep.Key, vek, newPrep.KitGeneration);
            var newDto = ToDto(replacement, dto.Generation + 1);
            var proof = Prove(vaultId, kitCode, active, ProofAction.RecoverHeader, dto.Generation, KitProof.HeaderHash(newDto), newKit);

            var outcome = server.RecoverHeader(session, new RecoverRequest(vaultId, dto.Generation, newDto, proof, newKit));
            if (outcome != Outcome.Ok) { newPrep.Dispose(); throw new InvalidOperationException($"RecoverHeader: {outcome}"); }
            return (new Unlocked(this, vaultId, ToDto(replacement, dto.Generation + 1), vek.ToArray()), newPrep);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (vek is not null) CryptographicOperations.ZeroMemory(vek);
        }
    }

    /// <summary>Pede um desafio e assina o pedido exato; a chave de assinatura deriva-se do kit e nunca sai do cliente.</summary>
    public KitSignature Prove(Guid vaultId, string code, KitPublic active, ProofAction action, int headerGeneration,
        byte[] newHeaderHash, KitMaterial newKit)
    {
        var challenge = server.IssueChallenge(session, vaultId) ?? throw new InvalidOperationException("Sem desafio.");
        var key = new byte[CryptoSizes.KeySize];
        try
        {
            if (!RecoveryKitKeyCodec.TryParse(code, key)) throw new InvalidOperationException("Código do kit inválido.");
            using var signing = KitProof.SigningKey(key, vaultId, active.RecoveryId);
            var message = KitProof.Message(action, challenge.Nonce, vaultId, headerGeneration, active.RecoveryId, active.KitGeneration,
                newHeaderHash, KitProof.KitHash(newKit));
            return new KitSignature(challenge.Id, KitProof.Sign(signing, message));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    // ---------- Primitivas (reutilização do formato existente) ------------------------------------------------------

    internal KitMaterial BuildKit(VaultHeader header, byte[] kitKey, byte[] vek, long generation)
    {
        var recoveryId = Guid.NewGuid();
        var record = _kitCrypto.Wrap(header, recoveryId, (ulong)generation, kitKey, vek);
        return new KitMaterial(generation, recoveryId, RecoveryKitCodec.Serialize(record), KitProof.PublicKey(kitKey, header.VaultId, recoveryId));
    }

    private byte[] WrapVek(VaultHeader header, string password, byte[] vek)
    {
        var mk = kdf.DeriveKey(Encoding.UTF8.GetBytes(password), header.Salt, header.KdfParameters, CryptoSizes.KeySize);
        var aad = VaultHeaderContextCodec.Create(header);
        try { return CryptoEnvelopeCodec.Serialize(crypto.Encrypt(vek, mk, WrappedKeyContext(header), aad)); }
        finally { CryptographicOperations.ZeroMemory(mk); CryptographicOperations.ZeroMemory(aad); }
    }

    private byte[] UnwrapVek(VaultHeader header, string password)
    {
        var mk = kdf.DeriveKey(Encoding.UTF8.GetBytes(password), header.Salt, header.KdfParameters, CryptoSizes.KeySize);
        var aad = VaultHeaderContextCodec.Create(header);
        try { return crypto.Decrypt(CryptoEnvelopeCodec.Deserialize(header.WrappedVaultKey, header.VaultId), mk, aad); }
        finally { CryptographicOperations.ZeroMemory(mk); CryptographicOperations.ZeroMemory(aad); }
    }

    private static EnvelopeContext WrappedKeyContext(VaultHeader h) =>
        new(EnvelopePurpose.WrappedVaultKey, h.VaultKeyId, VaultEnvelopeBinding.Version, h.VaultId, h.VaultId);

    private static EnvelopeContext EntryContext(HeaderDto h, Guid entryId) =>
        new(EnvelopePurpose.VaultEntry, h.VaultKeyId, VaultEnvelopeBinding.Version, entryId, h.VaultId);

    internal static VaultHeader ToHeader(HeaderDto d) => new(d.FormatVersion, d.SchemaVersion, d.VaultId, (KdfAlgorithm)d.KdfAlgorithm,
        new KdfParameters(d.KdfMemoryKiB, d.KdfIterations, d.KdfParallelism), d.Salt, d.VaultKeyId, d.WrappedVaultKey);

    internal static HeaderDto ToDto(VaultHeader h, int generation) => new(generation, h.FormatVersion, h.SchemaVersion, h.VaultId,
        (short)h.KdfAlgorithm, h.KdfParameters.MemoryKiB, h.KdfParameters.Iterations, h.KdfParameters.Parallelism, h.Salt, h.VaultKeyId, h.WrappedVaultKey);
}
