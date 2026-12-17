// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;
using PocketVault.Application.Documents;
using PocketVault.Infrastructure.Documents;

namespace PocketVault.IntegrationTests;

/// <summary>
/// Diretório temporário local: o que fica em disco quando o texto em claro sai do cofre, e por quanto tempo.
/// </summary>
/// <remarks>
/// Esta pasta é a única do PocketVault que contém texto em claro. O que os testes protegem é a
/// disciplina que a torna aceitável: varrer antes de criar, nunca reutilizar um nome, não deixar
/// nada com o nome final se a decifra falhar, e tratar um ficheiro ainda em uso como uma
/// resposta e não como um erro.
///
/// Ficheiros sintéticos numa pasta temporária local. Nunca uma pen nem documentos reais.
/// </remarks>
public sealed class TemporaryOpenStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"PocketVault-TemporaryOpenTests-{Guid.NewGuid():N}");
    private readonly List<TemporaryOpenStore> _stores = [];

    private TemporaryOpenStore Store() => CreateStore(Path.Combine(_root, ".open"));

    private TemporaryOpenStore CreateStore(string root, string? legacyRoot = null)
    {
        var store = new TemporaryOpenStore(root, legacyRoot);
        _stores.Add(store);
        return store;
    }

    [Fact]
    public void DefaultRootUsesTheLocalWindowsTemporaryDirectory()
    {
        var root = TemporaryOpenStore.ResolveDefaultRoot(AppContext.BaseDirectory);
        var temporaryRoot = Path.GetFullPath(Path.GetTempPath());
        var relative = Path.GetRelativePath(temporaryRoot, root);

        Assert.False(Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        Assert.False(root.StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(root, TemporaryOpenStore.ResolveDefaultRoot(AppContext.BaseDirectory));
        Assert.NotEqual(root, TemporaryOpenStore.ResolveDefaultRoot(Path.Combine(AppContext.BaseDirectory, "outra-instalação")));
    }

    [Fact]
    public async Task MaterialisationFailsClosedOutsideTheWindowsTemporaryDirectory()
    {
        var store = CreateStore(Path.Combine(AppContext.BaseDirectory, ".open-outside-temp", Guid.NewGuid().ToString("N")));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.MaterialiseAsync("sintetico.txt", Writes("conteúdo sintético")));

        Assert.False(Directory.Exists(store.Root));
    }

    [Fact]
    public async Task MaterialisationDoesNotChangeAclOfTheWindowsTemporaryRoot()
    {
        var store = CreateStore(Path.GetTempPath());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.MaterialiseAsync("sintetico.txt", Writes("conteúdo sintético")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task MaterialisedDirectoryHasAnOwnerOnlyProtectedAcl()
    {
        var store = Store();
        await store.MaterialiseAsync("sintetico.txt", Writes("conteúdo sintético"));

        var security = new DirectoryInfo(store.Root).GetAccessControl();
        var currentUser = WindowsIdentity.GetCurrent().User!;
        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, targetType: typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();

        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(currentUser, security.GetOwner(typeof(SecurityIdentifier)));
        Assert.Single(rules);
        Assert.Equal(currentUser, rules[0].IdentityReference);
        Assert.Equal(AccessControlType.Allow, rules[0].AccessControlType);
        Assert.Equal(FileSystemRights.FullControl, rules[0].FileSystemRights);
    }

    [Fact]
    public async Task LegacyPortablePlaintextIsRemovedOnMigrationWhenUnlocked()
    {
        var legacyRoot = Path.Combine(_root, "legacy", ".open");
        var opening = await CreateLegacyOpening(legacyRoot);
        var current = CreateStore(Path.Combine(_root, "current"), legacyRoot);

        var sweep = current.Sweep();

        Assert.True(sweep.IsClean);
        Assert.False(File.Exists(opening.Path));
        Assert.False(Directory.Exists(legacyRoot));
    }

    [Fact]
    public async Task LegacyPortableFileStillInUseIsReportedAndRetried()
    {
        var legacyRoot = Path.Combine(_root, "legacy-locked", ".open");
        var opening = await CreateLegacyOpening(legacyRoot);
        var current = CreateStore(Path.Combine(_root, "current"), legacyRoot);

        using (new FileStream(opening.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = current.Sweep();

            Assert.Equal(1, blocked.StillInUse);
            Assert.Contains(current.Pending, pending => pending.Path == opening.Path);
        }

        var afterClose = current.Sweep();
        Assert.Equal(1, afterClose.Removed);
        Assert.True(afterClose.IsClean);
        Assert.Empty(current.Pending);
    }

    private static Func<Stream, CancellationToken, Task> Writes(string content) =>
        async (destination, token) => await destination.WriteAsync(Encoding.UTF8.GetBytes(content), token);

    [Fact]
    public async Task TheCopyKeepsTheOriginalNameInsideARandomFolder()
    {
        // O nome original porque é o que o programa externo mostra e o que faz um «Guardar
        // como» produzir algo reconhecível. A pasta aleatória porque isola cada abertura e faz
        // da limpeza um `Directory.Delete`.
        var store = Store();
        var opening = await store.MaterialiseAsync("contrato-arrendamento.pdf", Writes("conteúdo sintético"));

        Assert.Equal("contrato-arrendamento.pdf", Path.GetFileName(opening.Path));
        Assert.Equal("conteúdo sintético", await File.ReadAllTextAsync(opening.Path));

        var folder = Path.GetFileName(Path.GetDirectoryName(opening.Path)!);
        Assert.Equal(32, folder.Length);
        Assert.True(Guid.TryParseExact(folder, "N", out _));
        Assert.Single(store.Pending);
    }

    [Fact]
    public async Task NoTwoOpeningsShareAFolder()
    {
        var store = Store();
        var folders = new HashSet<string>();

        for (var attempt = 0; attempt < 25; attempt++)
        {
            var opening = await store.MaterialiseAsync("contrato.pdf", Writes("x"));
            Assert.True(folders.Add(Path.GetDirectoryName(opening.Path)!), "Uma pasta temporária foi reutilizada.");
        }
    }

    [Fact]
    public async Task CreatingAnOpeningSweepsWhatWasLeftBefore()
    {
        var store = Store();
        var first = await store.MaterialiseAsync("um.pdf", Writes("primeiro"));
        Assert.True(File.Exists(first.Path));

        var second = await store.MaterialiseAsync("dois.pdf", Writes("segundo"));

        Assert.False(File.Exists(first.Path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(first.Path)!));
        Assert.True(File.Exists(second.Path));
        Assert.Single(store.Pending);
    }

    [Fact]
    public async Task AFailedDecryptionLeavesNothingWithTheFinalName()
    {
        var store = Store();
        await Assert.ThrowsAsync<InvalidDataException>(() => store.MaterialiseAsync("contrato.pdf",
            async (destination, token) =>
            {
                await destination.WriteAsync(Encoding.UTF8.GetBytes("metade"), token);
                throw new InvalidDataException("a decifra falhou a meio");
            }));

        Assert.Empty(AllFiles());
        Assert.Empty(store.Pending);
    }

    [Fact]
    public async Task CancellingLeavesNothingBehind()
    {
        var store = Store();
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.MaterialiseAsync("contrato.pdf",
            async (destination, token) =>
            {
                await destination.WriteAsync(Encoding.UTF8.GetBytes("metade"), token);
                await cancellation.CancelAsync();
                token.ThrowIfCancellationRequested();
            }, cancellation.Token));

        Assert.Empty(AllFiles());
    }

    [Fact]
    public async Task ThePathIsAlwaysInsideTheOpenFolderEvenIfTheNameTriesToLeave()
    {
        // O nome vem dos metadados, que são cifrados e nossos — mas um nome que atravessasse
        // pastas escreveria texto em claro num sítio que ninguém escolheu, e isso não pode
        // depender de a validação a montante estar sempre certa.
        var store = Store();
        var opening = await store.MaterialiseAsync(@"..\..\fora.pdf", Writes("x"));

        Assert.StartsWith(store.Root, opening.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("fora.pdf", Path.GetFileName(opening.Path));
    }

    [Fact]
    public async Task SweepingRemovesEverythingAndIsIdempotent()
    {
        var store = Store();
        var opening = await store.MaterialiseAsync("contrato.pdf", Writes("x"));

        var first = store.Sweep();
        Assert.Equal(1, first.Removed);
        Assert.True(first.IsClean);
        Assert.False(File.Exists(opening.Path));
        Assert.Empty(store.Pending);

        var second = store.Sweep();
        Assert.Equal(0, second.Removed);
        Assert.True(second.IsClean);
        Assert.True(store.Sweep().IsClean);
    }

    [Fact]
    public async Task AFileStillInUseIsNotAnErrorAndIsRetriedLater()
    {
        // O sinal de sucesso é o próprio sistema de ficheiros: enquanto o programa externo tiver
        // o ficheiro aberto, o `Delete` falha — e isso é a resposta certa a uma pergunta feita
        // cedo de mais, não uma avaria.
        var store = Store();
        var opening = await store.MaterialiseAsync("contrato.pdf", Writes("conteúdo"));

        using (new FileStream(opening.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = store.Sweep();
            Assert.Equal(0, blocked.Removed);
            Assert.Equal(1, blocked.StillInUse);
            Assert.False(blocked.IsClean);
            Assert.Single(store.Pending);
            Assert.True(File.Exists(opening.Path));
        }

        var after = store.Sweep();
        Assert.Equal(1, after.Removed);
        Assert.True(after.IsClean);
        Assert.Empty(store.Pending);
    }

    [Fact]
    public void SweepingWhenNothingWasEverOpenedDoesNothing()
    {
        var sweep = Store().Sweep();
        Assert.Equal(0, sweep.Removed);
        Assert.True(sweep.IsClean);
    }

    [Fact]
    public async Task ResidueFromACrashIsSweptWithoutAnyStateToConsult()
    {
        // Simula um crash: a pasta ficou, e o objeto que sabia dela desapareceu com o processo.
        // Um armazém novo apanha-a na mesma, porque tudo o que está aqui é descartável por
        // construção — a pasta é o registo.
        var crashed = Store();
        var opening = await crashed.MaterialiseAsync("esquecido.pdf", Writes("plaintext"));
        Assert.True(File.Exists(opening.Path));

        crashed.Dispose();
        var afterRestart = Store();
        Assert.Empty(afterRestart.Pending);
        var sweep = afterRestart.Sweep();

        Assert.Equal(1, sweep.Removed);
        Assert.False(File.Exists(opening.Path));
    }

    [Fact]
    public async Task ResidueHeldByAnExternalProcessIsReportedAfterRestartAndRetried()
    {
        var crashed = Store();
        var opening = await crashed.MaterialiseAsync("esquecido.pdf", Writes("conteúdo sintético"));
        crashed.Dispose();
        var afterRestart = Store();

        using (new FileStream(opening.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = afterRestart.Sweep();

            Assert.Equal(1, blocked.StillInUse);
            Assert.Contains(afterRestart.Pending, pending => pending.Path == opening.Path);
        }

        var afterClose = afterRestart.Sweep();
        Assert.Equal(1, afterClose.Removed);
        Assert.True(afterClose.IsClean);
        Assert.Empty(afterRestart.Pending);
    }

    [Fact]
    public async Task TheFolderIsHiddenForTidinessAndNothingElse()
    {
        var store = Store();
        await store.MaterialiseAsync("contrato.pdf", Writes("x"));

        var attributes = new DirectoryInfo(store.Root).Attributes;
        Assert.True(attributes.HasFlag(FileAttributes.Hidden));
        Assert.True(attributes.HasFlag(FileAttributes.System));
    }

    [Fact]
    public async Task ASecondStoreCannotSweepWhileTheFirstStoreOwnsTheDirectory()
    {
        var first = Store();
        var opening = await first.MaterialiseAsync("sintetico.txt", Writes("conteúdo sintético"));
        var second = Store();

        Assert.Throws<IOException>(() => second.Sweep());
        Assert.True(File.Exists(opening.Path));

        first.Dispose();
        var afterFirstStops = second.Sweep();
        Assert.False(File.Exists(opening.Path));
        Assert.Equal(1, afterFirstStops.Removed);
    }

    private async Task<TemporaryOpening> CreateLegacyOpening(string legacyRoot)
    {
        var id = Guid.NewGuid();
        var directory = Path.Combine(legacyRoot, id.ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sintetico.txt");
        await File.WriteAllTextAsync(path, "conteúdo sintético", Encoding.UTF8);
        return new TemporaryOpening(id, "sintetico.txt", path, DateTimeOffset.UtcNow);
    }

    private string[] AllFiles() => !Directory.Exists(_root)
        ? []
        : Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetFileName(path) != ".owner.lock")
            .ToArray();

    public void Dispose()
    {
        foreach (var store in _stores) store.Dispose();
        try { if (Directory.Exists(_root)) TestDirectory.Delete(_root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
