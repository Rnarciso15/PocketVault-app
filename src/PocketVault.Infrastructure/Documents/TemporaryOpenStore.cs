// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Text;
using PocketVault.Application.Documents;
using PocketVault.Core.Documents;

namespace PocketVault.Infrastructure.Documents;

/// <summary>
/// Diretório temporário local onde vive, enquanto necessário, o texto em claro que sai do cofre
/// para outro programa o abrir.
/// </summary>
/// <remarks>
/// <para>O plaintext fica no diretório temporário local do Windows, numa pasta com ACL protegida só
/// para o utilizador atual (volume local com ACL). Reduz a exposição a outras contas, mas não
/// protege contra malware na sessão, paginação, cópias da aplicação externa ou falha do disco.</para>
///
/// <para>Apagar é best-effort: se a aplicação externa mantiver o ficheiro aberto, tenta-se de novo no
/// próximo arranque, lock ou abertura. Sem promessa de eliminação física em SSD/flash.</para>
///
/// <para>O único ficheiro durável é um lock vazio; cada abertura vive numa subpasta aleatória, e o
/// lock impede que outra instância apague uma abertura ativa.</para>
/// </remarks>
public sealed class TemporaryOpenStore : ITemporaryOpenStore, IDisposable
{
    private const string PartialSuffix = ".pvopen-partial";

    private readonly string _root;
    private readonly string? _legacyRoot;
    private readonly List<TemporaryOpening> _pending = [];
    private readonly Lock _gate = new();
    private FileStream? _rootLock;
    private int _disposed;

    public TemporaryOpenStore(string root, string? legacyRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = System.IO.Path.GetFullPath(root);
        _legacyRoot = string.IsNullOrWhiteSpace(legacyRoot) ? null : System.IO.Path.GetFullPath(legacyRoot);
    }

    /// <summary>Resolve uma pasta temporária estável para esta instalação portátil neste volume.</summary>
    public static string ResolveDefaultRoot(string portableBaseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portableBaseDirectory);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("A abertura externa de documentos requer Windows.");

        var baseDirectory = System.IO.Path.GetFullPath(portableBaseDirectory);
        var volumeMountPoint = new StringBuilder(260);
        if (!GetVolumePathName(baseDirectory, volumeMountPoint, volumeMountPoint.Capacity))
            throw new IOException("Não foi possível identificar o volume portátil.");
        var volumeIdentity = new StringBuilder(128);
        if (!GetVolumeNameForVolumeMountPoint(volumeMountPoint.ToString(), volumeIdentity, volumeIdentity.Capacity))
            throw new IOException("Não foi possível identificar o volume portátil.");

        var relativeDirectory = System.IO.Path.GetRelativePath(volumeMountPoint.ToString(), baseDirectory)
            .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var identity = Encoding.UTF8.GetBytes($"{volumeIdentity}\0{relativeDirectory}");
        var digest = SHA256.HashData(identity);
        CryptographicOperations.ZeroMemory(identity);
        var suffix = Convert.ToHexString(digest.AsSpan(0, 16)).ToLowerInvariant();
        CryptographicOperations.ZeroMemory(digest);
        return System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"PocketVault-{suffix}");
    }

    public string Root => _root;

    /// <summary>As aberturas que ainda não se conseguiram limpar.</summary>
    public IReadOnlyList<TemporaryOpening> Pending
    {
        get { lock (_gate) return [.. _pending]; }
    }

    /// <summary>
    /// Materializa o conteúdo em claro e devolve o caminho para o abrir.
    /// </summary>
    /// <remarks>
    /// Varre antes de criar. A pasta tem nome do CSPRNG e nunca é reutilizada; o ficheiro mantém o
    /// nome original (o que o programa externo mostra) e só é renomeado no fim, pelo que uma decifra
    /// falhada não deixa nada com o nome final.
    /// </remarks>
    public async Task<TemporaryOpening> MaterialiseAsync(string documentName,
        Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentName);
        ArgumentNullException.ThrowIfNull(write);
        var safeName = System.IO.Path.GetFileName(documentName);
        if (string.IsNullOrWhiteSpace(safeName)) throw new ArgumentException("O nome do documento é inválido.", nameof(documentName));

        Sweep();
        EnsurePrivateRoot();

        var id = new Guid(RandomNumberGenerator.GetBytes(16));
        var directory = System.IO.Path.Combine(_root, id.ToString("N"));
        if (Directory.Exists(directory)) throw new IOException("A pasta temporária sorteada já existe.");
        Directory.CreateDirectory(directory);

        var final = System.IO.Path.Combine(directory, safeName);
        var partial = final + PartialSuffix;
        try
        {
            var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
            await using (output.ConfigureAwait(false))
            {
                await write(output, cancellationToken).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(partial, final);
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }

        var opening = new TemporaryOpening(id, safeName, final, DateTimeOffset.UtcNow);
        lock (_gate) _pending.Add(opening);
        return opening;
    }

    /// <summary>
    /// Tenta apagar cópias temporárias atuais e resíduos do caminho legado na pen.
    /// </summary>
    /// <remarks>
    /// Um `Delete` falhado porque o programa externo tem o ficheiro aberto <b>não é um erro</b>: não se
    /// força nem se mata o processo, e tenta-se mais tarde.
    /// </remarks>
    public TemporaryOpenSweep Sweep()
    {
        var legacySweep = _legacyRoot is null ? new TemporaryOpenSweep(0, 0) : SweepLegacyPortableRoot(_legacyRoot);
        var legacySurvivors = _legacyRoot is null ? [] : DescribeSurvivors(_legacyRoot);
        if (!Directory.Exists(_root))
        {
            lock (_gate)
            {
                _pending.Clear();
                _pending.AddRange(legacySurvivors);
            }
            return new TemporaryOpenSweep(legacySweep.Removed, legacySweep.StillInUse);
        }
        EnsurePrivateRoot();

        var removed = 0;
        var inUse = 0;
        var survivors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in SafeDirectories())
        {
            if (TryDeleteDirectory(directory)) removed++;
            else { inUse++; survivors.Add(directory); }
        }
        var currentSurvivors = DescribeSurvivors(survivors);

        lock (_gate)
        {
            _pending.RemoveAll(opening => !survivors.Contains(System.IO.Path.GetDirectoryName(opening.Path)!));
            foreach (var opening in currentSurvivors)
                if (_pending.All(current => current.Id != opening.Id)) _pending.Add(opening);
            foreach (var opening in legacySurvivors)
                if (_pending.All(current => current.Id != opening.Id)) _pending.Add(opening);
        }

        // Uma raiz vazia denunciaria que houve aberturas: sai quando puder. O lock exclusivo dentro da
        // raiz mantém-na viva até o processo terminar e impede outra instância de varrer aberturas ativas.
        return new TemporaryOpenSweep(removed + legacySweep.Removed, inUse + legacySweep.StillInUse);
    }

    /// <summary>Remove resíduos do caminho antigo da pen durante a atualização, sem alegar secure delete.</summary>
    public static TemporaryOpenSweep SweepLegacyPortableRoot(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var fullRoot = System.IO.Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot)) return new TemporaryOpenSweep(0, 0);
        try
        {
            if (File.GetAttributes(fullRoot).HasFlag(FileAttributes.ReparsePoint))
                return new TemporaryOpenSweep(0, 1);
        }
        catch (IOException) { return new TemporaryOpenSweep(0, 1); }
        catch (UnauthorizedAccessException) { return new TemporaryOpenSweep(0, 1); }

        var removed = 0;
        var inUse = 0;
        string[] directories;
        try { directories = Directory.GetDirectories(fullRoot); }
        catch (IOException) { return new TemporaryOpenSweep(0, 1); }
        catch (UnauthorizedAccessException) { return new TemporaryOpenSweep(0, 1); }

        foreach (var directory in directories)
        {
            if (TryDeleteDirectory(directory)) removed++;
            else inUse++;
        }
        if (inUse == 0)
        {
            try { Directory.Delete(fullRoot); }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { inUse++; }
            catch (UnauthorizedAccessException) { inUse++; }
        }
        return new TemporaryOpenSweep(removed, inUse);
    }

    private string[] SafeDirectories()
    {
        try { return Directory.GetDirectories(_root); }
        catch (DirectoryNotFoundException) { return []; }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static TemporaryOpening[] DescribeSurvivors(IEnumerable<string> directories)
    {
        try
        {
            var openings = new List<TemporaryOpening>();
            foreach (var directory in directories)
            {
                if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) continue;
                var name = System.IO.Path.GetFileName(directory);
                if (!Guid.TryParseExact(name, "N", out var id)) continue;
                string[] files;
                try { files = Directory.GetFiles(directory); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                var file = files.FirstOrDefault(path => !path.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase));
                if (file is not null)
                {
                    openings.Add(new TemporaryOpening(id, System.IO.Path.GetFileName(file), file, File.GetLastWriteTimeUtc(file)));
                }
            }
            return openings.ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static TemporaryOpening[] DescribeSurvivors(string root)
    {
        if (!Directory.Exists(root)) return [];
        try { return DescribeSurvivors(Directory.GetDirectories(root)); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool TryDeleteDirectory(string directory)
    {
        try
        {
            if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) return false;
            Directory.Delete(directory, recursive: true);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Oculta por arrumação. Não é um controlo de segurança, e não se comporta como tal.</summary>
    private void HideRoot()
    {
        try
        {
            var info = new DirectoryInfo(_root);
            if (!info.Attributes.HasFlag(FileAttributes.Hidden))
                info.Attributes |= FileAttributes.Hidden | FileAttributes.System;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
    }

    private void EnsurePrivateRoot()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("O armazenamento temporário seguro requer Windows.");
        var tempPath = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
        var relative = System.IO.Path.GetRelativePath(tempPath, _root);
        if (relative == "." || System.IO.Path.IsPathRooted(relative) || relative == ".."
            || relative.StartsWith($"..{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            throw new UnauthorizedAccessException("O diretório temporário tem de estar dentro da pasta temporária do Windows.");

        var driveRoot = System.IO.Path.GetPathRoot(_root)
            ?? throw new IOException("Não foi possível identificar o volume temporário.");
        var drive = new DriveInfo(driveRoot);
        if (drive.DriveType != DriveType.Fixed || !(drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase)
            || drive.DriveFormat.Equals("ReFS", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("O diretório temporário tem de estar num volume local com suporte de ACL.");

        var info = new DirectoryInfo(_root);
        var user = WindowsIdentity.GetCurrent().User
            ?? throw new UnauthorizedAccessException("Não foi possível identificar o utilizador atual.");

        // Criar com a ACL já aplicada evita herdar um proprietário diferente (por exemplo,
        // Administrators num runner elevado). Se a pasta já existir, Create não altera o ACL.
        var creationSecurity = new DirectorySecurity();
        creationSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        creationSecurity.SetOwner(user);
        creationSecurity.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.Create(creationSecurity);

        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("O diretório temporário não pode ser um reparse point.");

        var security = info.GetAccessControl();
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !owner.Equals(user))
            throw new UnauthorizedAccessException("O diretório temporário não pertence ao utilizador atual.");

        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, targetType: typeof(SecurityIdentifier)))
            security.RemoveAccessRuleSpecific(rule);
        security.SetOwner(user);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(security);
        var lockPath = System.IO.Path.Combine(_root, ".owner.lock");
        if (File.Exists(lockPath) && File.GetAttributes(lockPath).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("O lock do diretório temporário não pode ser um reparse point.");
        _rootLock ??= new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None);
        HideRoot();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Exchange(ref _rootLock, null)?.Dispose();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumeNameForVolumeMountPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string volumeMountPoint, StringBuilder volumeName, int bufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetVolumePathNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(string fileName, StringBuilder volumePathName, int bufferLength);
}
