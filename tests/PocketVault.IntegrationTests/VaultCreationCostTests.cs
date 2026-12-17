// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Quanto custa criar um cofre, medido em vez de suposto.
/// </summary>
/// <remarks>
/// O roadmap pedia para reproduzir com dados sintéticos o bloqueio relatado na criação do cofre,
/// e explicitamente para <b>não</b> assumir que partilha a causa do carregamento das listas nem
/// mexer no Argon2id a partir de uma captura de ecrã. Isto é essa reprodução.
///
/// A causa não é um bug: criar um cofre com chave de recuperação corre o Argon2id
/// <b>três vezes</b> — uma em `CreateAsync`, outra em `OpenAsync`, outra para derivar a chave
/// de password que embrulha o envelope de recuperação — cada uma com 256 MiB e três iterações.
/// Não há nada a corrigir na criptografia; o que há é uma espera real que a interface tem de
/// mostrar como trabalho e não como paragem.
///
/// O teste conta as derivações em vez de cronometrar o relógio de parede: um limite em segundos
/// falharia numa máquina lenta e passaria a ser ruído. O tempo real fica registado na saída,
/// para quem quiser o número desta máquina.
/// </remarks>
public sealed class VaultCreationCostTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".creation-cost", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreatingAVaultWithARecoveryKeyRunsTheKeyDerivationThreeTimes()
    {
        Directory.CreateDirectory(_root);
        var repository = new SqliteVaultRepository(Path.Combine(_root, "vault.db"));
        var crypto = new AesGcmCryptoService();
        var counting = new CountingDerivation(new Argon2idKeyDerivationService());
        var vault = new VaultService(repository, counting, crypto);
        var security = new VaultSecurityService(repository, counting, crypto, new MfaKeyDerivationService(), new RecoveryKeyService());
        var mfa = new MfaVaultService(vault, repository, counting, security, new RecoveryKeyService());
        var password = "synthetic master password"u8.ToArray();

        var clock = Stopwatch.StartNew();
        _ = await mfa.CreateWithRecoveryAsync(password);
        clock.Stop();

        // Três, e é isto que explica a espera. Se um dia forem quatro, é uma regressão de custo
        // que ninguém notaria a olhar para o ecrã — e é para isso que este número está fixado.
        Assert.Equal(3, counting.Calls);
        Assert.All(counting.Parameters, parameters =>
        {
            Assert.Equal(256 * 1024, parameters.MemoryKiB);
            Assert.Equal(3, parameters.Iterations);
        });

        // Sem limite de tempo: o que interessa é o número de derivações, não o relógio desta
        // máquina. Fica registado para quem quiser compará-lo com o da pen.
        Assert.True(clock.Elapsed > TimeSpan.Zero, $"Criação do cofre: {clock.ElapsedMilliseconds} ms nesta máquina.");
        CryptographicOperations.ZeroMemory(password);
    }

    // Não há aqui um teste de que a derivação não corre na thread da interface: comparar identificadores de thread é instável (em xUnit o
    // chamador já é do pool). `VaultAsyncSchedulingTests` prova-o com um dispatcher de uma só thread.

    private sealed class CountingDerivation(IKeyDerivationService inner) : IKeyDerivationService
    {
        private readonly Lock _gate = new();
        public int Calls;
        public List<KdfParameters> Parameters { get; } = [];

        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            lock (_gate) { Calls++; Parameters.Add(parameters); }
            return inner.DeriveKey(password, salt, parameters, outputLength);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
