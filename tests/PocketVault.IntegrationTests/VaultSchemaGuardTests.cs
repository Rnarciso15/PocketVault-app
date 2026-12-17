// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Recusar um cofre escrito por uma versão mais recente — e não lhe tocar ao recusar.
/// </summary>
/// <remarks>
/// Isto sai numa versão preparatória, sozinho, antes de existir qualquer esquema 2. A ordem não é
/// arbitrária: uma verificação publicada ao mesmo tempo que o esquema novo chega tarde para as
/// versões que já estão em pens, e são precisamente essas que fariam o estrago.
///
/// O estrago é concreto. A versão de esquema faz parte do contexto autenticado dos envelopes, e o
/// código lia-a do cabeçalho para construir o contexto esperado em vez de a comparar com a que
/// suporta. Um cofre de esquema 2 produzia envelopes que diziam 2, uma versão antiga esperava 2, e
/// tudo autenticava — abria em silêncio, sem noção do que não sabia ler.
///
/// Cofres sintéticos em pasta temporária. Nunca uma pen.
/// </remarks>
public sealed class VaultSchemaGuardTests : IDisposable
{
    private static readonly byte[] Password = "synthetic-schema-guard-password"u8.ToArray();

    // Abaixo da pasta da aplicação: o repositório impõe a regra de caminho portátil, e um teste
    // que a contornasse deixaria de exercitar o que a produção faz.
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, ".schema-guard", Guid.NewGuid().ToString("N"));
    private readonly string _databasePath;

    public VaultSchemaGuardTests()
    {
        Directory.CreateDirectory(_root);
        _databasePath = Path.Combine(_root, "data", "vault.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); } catch (IOException) { }
    }

    private VaultService Service(IKeyDerivationService? derivation = null) =>
        new(new SqliteVaultRepository(_databasePath), derivation ?? new Argon2idKeyDerivationService(), new AesGcmCryptoService());

    private async Task CreateVaultAsync()
    {
        var service = Service();
        await service.CreateAsync(Password);
        using var access = await service.OpenAsync(Password);
        await service.CreateEntryAsync(access, new LoginEntry(Guid.NewGuid(), "conta", "utilizador",
            "segredo-sintetico", "", "", null, [], false, 0));
    }

    private async Task<uint> ReadStoredSchemaVersionAsync()
    {
        SqliteConnection.ClearAllPools();
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = _databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT schema_version FROM vault_header WHERE singleton = 1;";
        return Convert.ToUInt32(await command.ExecuteScalarAsync());
    }

    /// <summary>Escreve uma versão de esquema diretamente no cabeçalho, como faria uma versão futura.</summary>
    private async Task SetStoredSchemaVersionAsync(uint version)
    {
        SqliteConnection.ClearAllPools();
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString());
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "UPDATE vault_header SET schema_version = $version WHERE singleton = 1;";
        command.Parameters.AddWithValue("$version", version);
        await command.ExecuteNonQueryAsync();
    }

    private string DatabaseFingerprint()
    {
        SqliteConnection.ClearAllPools();
        using var stream = File.OpenRead(_databasePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    [Fact]
    public async Task TheCurrentSchemaOpensAsItAlwaysDid()
    {
        await CreateVaultAsync();

        using var access = await Service().OpenAsync(Password);

        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, access.Header.SchemaVersion);
        Assert.False(access.IsRevoked);
    }

    [Fact]
    public async Task AFutureSchemaIsRefusedBeforeAnythingIsRead()
    {
        // Antes da derivação, e não só antes do conteúdo: setecentos milissegundos de Argon2id
        // para depois recusar seriam uma espera por nada, e a derivação toca na password.
        await CreateVaultAsync();
        await SetStoredSchemaVersionAsync(VaultHeaderContextCodec.SupportedSchemaVersion + 1);
        var derivation = new RefusingDerivation();

        var refusal = await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => Service(derivation).OpenAsync(Password));

        Assert.Equal(VaultHeaderContextCodec.SupportedSchemaVersion + 1, refusal.VaultSchemaVersion);
        Assert.Equal(VaultHeaderContextCodec.SupportedSchemaVersion, refusal.SupportedSchemaVersion);
        Assert.Equal(0, derivation.Calls);
    }

    [Fact]
    public async Task AFutureSchemaIsRefusedHoweverFarAheadItIs()
    {
        await CreateVaultAsync();
        await SetStoredSchemaVersionAsync(99);

        await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => Service().OpenAsync(Password));
    }

    [Fact]
    public async Task AnOlderSchemaIsRefusedButNotAsTooNew()
    {
        // Um cofre mais antigo também é recusado — mas por outra porta, e com outra mensagem.
        // Mandar quem tem um cofre antigo «atualizar o PocketVault» não o levaria a lado nenhum.
        await CreateVaultAsync();
        await SetStoredSchemaVersionAsync(0);

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var access = await Service().OpenAsync(Password);
        });
        // Falha, mas não por ser demasiado recente: o contexto autenticado é que deixa de bater.
        var thrown = await Record.ExceptionAsync(async () => { using var a = await Service().OpenAsync(Password); });
        Assert.IsNotType<VaultSchemaTooNewException>(thrown);
    }

    [Fact]
    public async Task RefusingChangesNothingInTheVault()
    {
        // O ficheiro inteiro, byte a byte. Uma recusa que reescrevesse o cofre seria pior do que
        // uma recusa nenhuma: passaria a ser a versão antiga a estragar o que não entende.
        await CreateVaultAsync();
        await SetStoredSchemaVersionAsync(VaultHeaderContextCodec.SupportedSchemaVersion + 1);
        var before = DatabaseFingerprint();

        await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => Service().OpenAsync(Password));
        await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => Service().OpenAsync(Password));

        Assert.Equal(before, DatabaseFingerprint());
    }

    [Fact]
    public async Task RefusingLeavesNoJournalOrSideFileBehind()
    {
        await CreateVaultAsync();
        await SetStoredSchemaVersionAsync(VaultHeaderContextCodec.SupportedSchemaVersion + 1);
        var dataDirectory = Path.GetDirectoryName(_databasePath)!;
        var before = Directory.GetFiles(dataDirectory).Select(Path.GetFileName).OrderBy(name => name).ToArray();

        await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => Service().OpenAsync(Password));

        Assert.Equal(before, Directory.GetFiles(dataDirectory).Select(Path.GetFileName).OrderBy(name => name).ToArray());
    }

    [Fact]
    public void TheMessageSaysToUpdatePocketVault()
    {
        // Quem lê isto tem a password certa e um cofre são. Dizer-lhe «não foi possível
        // desbloquear» mandava-o procurar um problema que não existe.
        var refusal = new VaultSchemaTooNewException(2, 1);

        Assert.Contains("Atualiza o PocketVault", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("versão mais recente", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("corromp", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ChangingTheMasterPasswordDoesNotRewriteTheSchemaVersion()
    {
        // O invariante contra o downgrade automático: quem escreve o cabeçalho leva a versão que
        // lá estava, e não a constante desta compilação. Hoje as duas coincidem, portanto o teste
        // parece trivial — e deixa de o ser no dia em que o suportado passe a 2: um caminho de
        // escrita que carimbasse 1 gravaria um cofre de esquema 2 como 1 e deixaria as tabelas
        // novas sem nada a declará-las.
        await CreateVaultAsync();
        var before = await ReadStoredSchemaVersionAsync();

        var service = Service();
        using var access = await service.OpenAsync(Password);
        await service.ChangeMasterPasswordAsync(access, Password, "outra-password-sintetica"u8.ToArray());

        Assert.Equal(before, await ReadStoredSchemaVersionAsync());
        Assert.Equal(VaultHeaderContextCodec.NewVaultSchemaVersion, await ReadStoredSchemaVersionAsync());
    }

    [Fact]
    public async Task ThisBuildRefusesToWriteAnythingToAFutureVault()
    {
        // Mais forte do que «não faz downgrade»: não chega a haver ocasião. Um cofre de esquema
        // futuro não abre, portanto não há sessão a partir da qual escrever seja o que for.
        await CreateVaultAsync();
        await SetStoredSchemaVersionAsync(VaultHeaderContextCodec.SupportedSchemaVersion + 1);
        var before = DatabaseFingerprint();

        await Assert.ThrowsAsync<VaultSchemaTooNewException>(() => Service().OpenAsync(Password));

        Assert.Equal(before, DatabaseFingerprint());
    }

    private sealed class RefusingDerivation : IKeyDerivationService
    {
        public int Calls { get; private set; }
        public byte[] DeriveKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, KdfParameters parameters, int outputLength)
        {
            Calls++;
            throw new InvalidOperationException("A derivação não devia ter sido alcançada.");
        }
    }

}
