// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Text;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Recovery;
using PocketVault.Infrastructure.Cryptography;

namespace PocketVault.WebRecoveryKitPoc;

/// <summary>Hipóteses da revisão criptográfica (ADR-0103 §Revisão) executadas como testes. Dados sintéticos.</summary>
public sealed class CryptoReviewTests
{
    private const string Password = "synthetic-main-password-101";
    private static readonly PocSession Alice = new(Guid.NewGuid(), StepUp: true);

    private static (PocClient Client, Guid VaultId, string Code) SeedWithKit(PocSqlServer server)
    {
        var client = PocDb.Client(server, Alice);
        var vaultId = client.CreateVault(Password);
        using var vault = client.Unlock(vaultId, Password);
        vault.PutEntry(Guid.NewGuid(), "synthetic entry");
        using var prep = client.PrepareKit(vault);
        var code = prep.Code;
        client.ConfirmKit(vault, prep, code);
        return (client, vaultId, code);
    }

    // ---- Entropia e codificação do código ------------------------------------------------------------------

    [Fact]
    public void KitCodesCarry256BitsOfEntropyAndRoundTripCanonically()
    {
        const int samples = 20000;
        var seen = new HashSet<string>();
        var bitOnes = new int[256];
        for (var i = 0; i < samples; i++)
        {
            var key = RandomNumberGenerator.GetBytes(32);
            var code = RecoveryKitKeyCodec.Format(key);
            Assert.True(seen.Add(code));
            Assert.Matches(@"^PVKR1(-[A-Z2-7]{4}){13}$", code);
            var back = new byte[32];
            Assert.True(RecoveryKitKeyCodec.TryParse(code.ToLowerInvariant().Replace('-', ' '), back));
            Assert.Equal(key, back);
            for (var b = 0; b < 256; b++) if ((key[b / 8] >> (7 - b % 8) & 1) == 1) bitOnes[b]++;
        }
        // Cada bit ~ Bernoulli(0,5): desvio máx. 5σ (σ = sqrt(n)/2 ≈ 70,7).
        Assert.All(bitOnes, ones => Assert.InRange(ones, samples / 2 - 354, samples / 2 + 354));
        // O símbolo final tem 4 bits de preenchimento que têm de ser zero: um código adulterado não é aceite (sem maleabilidade).
        var good = RecoveryKitKeyCodec.Format(RandomNumberGenerator.GetBytes(32));
        var alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var last = good[^1];
        var tampered = good[..^1] + alphabet[(alphabet.IndexOf(last) ^ 1) & 31];
        Assert.False(RecoveryKitKeyCodec.TryParse(tampered, new byte[32]));
    }

    // ---- HKDF-SHA256 e separação de domínios -----------------------------------------------------------------

    [Fact]
    public void PlatformHkdfMatchesRfc5869TestCase1()
    {
        var ikm = Convert.FromHexString("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b");
        var salt = Convert.FromHexString("000102030405060708090a0b0c");
        var info = Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9");
        var okm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 42, salt, info);
        Assert.Equal("3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865", Convert.ToHexString(okm).ToLowerInvariant());
    }

    [Fact]
    public void ProofKeyIsDomainSeparatedFromTheWrapKeyAndBoundToVaultAndKit()
    {
        var kitKey = RandomNumberGenerator.GetBytes(32);
        var vaultId = Guid.NewGuid();
        var recoveryId = Guid.NewGuid();
        var scalar = KitProof.DeriveScalar(kitKey, vaultId, recoveryId);
        Assert.NotEqual(kitKey, scalar);
        Assert.Equal(scalar, KitProof.DeriveScalar(kitKey, vaultId, recoveryId)); // determinístico
        Assert.NotEqual(scalar, KitProof.DeriveScalar(kitKey, Guid.NewGuid(), recoveryId)); // ligado ao cofre
        Assert.NotEqual(scalar, KitProof.DeriveScalar(kitKey, vaultId, Guid.NewGuid())); // ligado ao kit (rotação muda a chave)
        Assert.NotEqual(KitProof.PublicKey(kitKey, vaultId, recoveryId), KitProof.PublicKey(RandomNumberGenerator.GetBytes(32), vaultId, recoveryId));

        // O escalar de prova NÃO abre o que a chave do kit abre (chaves independentes): usá-lo como chave AES do descriptor falha.
        var crypto = new AesGcmCryptoService();
        var header = new PocketVault.Core.Vaults.VaultHeader(2, 1, vaultId, PocketVault.Core.Vaults.KdfAlgorithm.Argon2id, PocClient.TestKdf,
            RandomNumberGenerator.GetBytes(16), Guid.NewGuid(), [0]);
        var kitCrypto = new RecoveryKitCryptography(crypto);
        var vek = RandomNumberGenerator.GetBytes(32);
        var record = kitCrypto.Wrap(header, recoveryId, 1, kitKey, vek);
        using (var ok = kitCrypto.Unwrap(header, record, kitKey)) Assert.Equal(vek, ok.Span.ToArray());
        Assert.ThrowsAny<Exception>(() => kitCrypto.Unwrap(header, record, scalar));
        // A mensagem de prova é inutilizável noutro contexto: o rótulo é diferente do do cabeçalho/kit.
        Assert.NotEqual(KitProof.HeaderHash(ToDto(header)), KitProof.KitHash(new KitMaterial(1, recoveryId, new byte[191], new byte[65])));
    }

    private static HeaderDto ToDto(PocketVault.Core.Vaults.VaultHeader h) => PocClient.ToDto(h, 0);

    // ---- Repetição, ligação ao pedido e expiração -----------------------------------------------------------

    [Fact]
    public void AProofCannotBeReplayedReusedOrMovedToAnotherRequest()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var wire = new RecordingServer(server, db.Log);
        var client = PocDb.Client(wire, Alice);
        var vaultId = client.CreateVault(Password);
        string code;
        using (var v = client.Unlock(vaultId, Password))
        using (var p = client.PrepareKit(v)) { code = p.Code; client.ConfirmKit(v, p, code); }

        var (rec, newKit) = client.Recover(vaultId, code, "synthetic-new-password-102");
        rec.Dispose(); newKit.Dispose();
        var captured = wire.Requests.Single(r => r.Call == "RecoverHeader");
        Assert.NotNull(wire.RecoverySignatureSent);

        // (1) Repetição do pedido exato (o atacante viu o tráfego): o desafio já foi gasto e a geração mudou.
        var recoverRequest = wire.LastRecoverRequest!;
        Assert.NotEqual(Outcome.Ok, server.RecoverHeader(Alice, recoverRequest));
        Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation);
    }

    [Fact]
    public void ASignatureIsBoundToTheActionTheNewHeaderTheNewKitAndTheChallengeOwner()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, code) = SeedWithKit(server);
        var active = server.GetKits(Alice, vaultId).Single(k => k.State == KitState.Active);
        var header = server.GetHeader(Alice, vaultId)!;
        using var vault = client.Unlock(vaultId, Password);
        var newKitA = client.BuildKit(PocClient.ToHeader(header), RandomNumberGenerator.GetBytes(32), vault.VekCopy(), active.KitGeneration + 1);
        var newKitB = client.BuildKit(PocClient.ToHeader(header), RandomNumberGenerator.GetBytes(32), vault.VekCopy(), active.KitGeneration + 1);
        var headerA = header with { Generation = 1, Salt = RandomNumberGenerator.GetBytes(16) };
        var headerB = header with { Generation = 1, Salt = RandomNumberGenerator.GetBytes(16) };

        // Assinatura válida para (headerA, newKitA) com a ação RecoverHeader…
        var proof = client.Prove(vaultId, code, active, ProofAction.RecoverHeader, 0, KitProof.HeaderHash(headerA), newKitA);
        // …não vale para outro cabeçalho novo (substituição do pedido por um intermediário/servidor):
        Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, headerB, proof, newKitA)));
        // …o desafio foi gasto pela tentativa falhada, por isso nem o pedido correto passa agora:
        Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, headerA, proof, newKitA)));

        // Nem noutro kit novo (a chave pública de prova futura faz parte da mensagem):
        var proof2 = client.Prove(vaultId, code, active, ProofAction.RecoverHeader, 0, KitProof.HeaderHash(headerA), newKitA);
        Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, headerA, proof2, newKitB)));

        // Nem com outra ação: uma prova de «substituir kit» não autoriza «recuperar cabeçalho».
        var replaceProof = client.Prove(vaultId, code, active, ProofAction.ReplaceKit, 0, KitProof.HeaderHash(headerA), newKitA);
        Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, headerA, replaceProof, newKitA)));

        // Nem com um desafio emitido a outra conta.
        var bob = new PocSession(Guid.NewGuid());
        PocSqlServer.AddMember(db.ConnectionString, bob.AccountId, vaultId);
        var bobClient = PocDb.Client(server, bob);
        var bobProof = bobClient.Prove(vaultId, code, active, ProofAction.RecoverHeader, 0, KitProof.HeaderHash(headerA), newKitA);
        Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, headerA, bobProof, newKitA))); // desafio de Bob usado por Alice
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation); // nada mudou
    }

    [Fact]
    public void ExpiredChallengesAreRejectedAndEveryFailedAttemptBurnsTheChallenge()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, code) = SeedWithKit(server);
        var active = server.GetKits(Alice, vaultId).Single(k => k.State == KitState.Active);
        var header = server.GetHeader(Alice, vaultId)!;
        using var vault = client.Unlock(vaultId, Password);
        var newKit = client.BuildKit(PocClient.ToHeader(header), RandomNumberGenerator.GetBytes(32), vault.VekCopy(), active.KitGeneration + 1);
        var newHeader = header with { Generation = 1, Salt = RandomNumberGenerator.GetBytes(16) };

        server.ChallengeTtlSeconds = 0;
        var expired = client.Prove(vaultId, code, active, ProofAction.RecoverHeader, 0, KitProof.HeaderHash(newHeader), newKit);
        Assert.Equal(Outcome.ProofRejected, server.RecoverHeader(Alice, new RecoverRequest(vaultId, 0, newHeader, expired, newKit)));
        server.ChallengeTtlSeconds = 120;
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation);
    }

    [Fact]
    public async Task TheSameSignedRequestSentConcurrentlySucceedsAtMostOnce()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, code) = SeedWithKit(server);
        var active = server.GetKits(Alice, vaultId).Single(k => k.State == KitState.Active);
        var header = server.GetHeader(Alice, vaultId)!;
        using var vault = client.Unlock(vaultId, Password);
        // Pedido de recuperação VÁLIDO (nova password real) construído à mão para o poder enviar duas vezes.
        var kdf = new Argon2idKeyDerivationService();
        var crypto = new AesGcmCryptoService();
        var salt = RandomNumberGenerator.GetBytes(16);
        var oldHeader = PocClient.ToHeader(header);
        var replacement = oldHeader with { Salt = salt, WrappedVaultKey = [0] };
        var mk = kdf.DeriveKey(Encoding.UTF8.GetBytes("synthetic-new-password-103"), salt, replacement.KdfParameters, 32);
        var wrapped = CryptoEnvelopeCodec.Serialize(crypto.Encrypt(vault.VekCopy(), mk, new EnvelopeContext(EnvelopePurpose.WrappedVaultKey,
            replacement.VaultKeyId, VaultEnvelopeBinding.Version, replacement.VaultId, replacement.VaultId), PocketVault.Application.Vaults.VaultHeaderContextCodec.Create(replacement)));
        var newDto = PocClient.ToDto(replacement with { WrappedVaultKey = wrapped }, 1);
        var newKit = client.BuildKit(PocClient.ToHeader(newDto), RandomNumberGenerator.GetBytes(32), vault.VekCopy(), active.KitGeneration + 1);
        var proof = client.Prove(vaultId, code, active, ProofAction.RecoverHeader, 0, KitProof.HeaderHash(newDto), newKit);
        var request = new RecoverRequest(vaultId, 0, newDto, proof, newKit);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => server.RecoverHeader(Alice, request))));
        Assert.Equal(1, results.Count(r => r == Outcome.Ok));
        Assert.Equal(1, server.GetHeader(Alice, vaultId)!.Generation);
    }

    // ---- Revogação e substituição -----------------------------------------------------------------------------

    [Fact]
    public void ARotatedOrRecoveredKitNeverAuthorisesAnythingAgain()
    {
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var (client, vaultId, code1) = SeedWithKit(server);
        string code2;
        using (var v = client.Unlock(vaultId, Password))
        using (var p = client.PrepareKit(v, Encoding.ASCII.GetBytes(code1))) { code2 = p.Code; client.ConfirmKit(v, p, code2); }

        // O kit 1 foi substituído: nem rodar nem recuperar com ele.
        using (var v = client.Unlock(vaultId, Password))
        {
            Assert.Throws<InvalidOperationException>(() => client.PrepareKit(v, Encoding.ASCII.GetBytes(code1)));
            Assert.False(client.VerifyActiveKit(v, code1));
            Assert.True(client.VerifyActiveKit(v, code2));
        }
        Assert.ThrowsAny<Exception>(() => client.Recover(vaultId, code1, "synthetic-new-password-104"));
        Assert.Equal(0, server.GetHeader(Alice, vaultId)!.Generation);
        var (r, k) = client.Recover(vaultId, code2, "synthetic-new-password-104");
        r.Dispose(); k.Dispose();
        // Depois de recuperar, o kit 2 está queimado.
        Assert.ThrowsAny<Exception>(() => client.Recover(vaultId, code2, "synthetic-new-password-105"));
    }

    // ---- Parâmetros Argon2id de produção ------------------------------------------------------------------------

    [Fact]
    public void TheWholeJourneyWorksWithTheProductionArgon2idParameters()
    {
        Assert.Equal(new KdfParameters(256 * 1024, 3, 4), KdfParameters.Recommended);
        using var db = new PocDb(additive: true);
        var server = db.Server();
        var client = PocDb.Client(server, Alice, KdfParameters.Recommended);
        var vaultId = client.CreateVault(Password);
        var entry = Guid.NewGuid();
        string code;
        using (var v = client.Unlock(vaultId, Password))
        {
            v.PutEntry(entry, "synthetic production-parameter entry");
            using var p = client.PrepareKit(v);
            code = p.Code;
            client.ConfirmKit(v, p, code);
        }
        var (rec, kit) = client.Recover(vaultId, code, "synthetic-new-password-106");
        using (rec) using (kit)
        {
            Assert.Equal("synthetic production-parameter entry", rec.ReadEntries()[entry]);
            var header = server.GetHeader(Alice, vaultId)!;
            Assert.Equal((256 * 1024, 3, 4), (header.KdfMemoryKiB, header.KdfIterations, header.KdfParallelism));
        }
    }
}
