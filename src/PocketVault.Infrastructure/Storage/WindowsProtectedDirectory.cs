// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
using System.Security.Principal;

namespace PocketVault.Infrastructure.Storage;

public enum WindowsProtectedRootKind
{
    Persistent,
    TemporarySession
}

/// <summary>
/// Diretório Windows cujo I/O direto usa handles abertos sem seguir reparse points.
/// Os nomes aceites pelas operações são sempre basenames, nunca paths.
/// </summary>
public sealed class WindowsProtectedDirectory : IDisposable
{
    private readonly object _lifetimeGate = new();
    private readonly object _enumerationGate = new();
    private readonly DirectoryHandleChain _handleChain;
    private bool _disposed;

    private WindowsProtectedDirectory(DirectoryHandleChain handleChain, WindowsProtectedRootKind kind)
    {
        _handleChain = handleChain;
        Kind = kind;
    }

    public WindowsProtectedRootKind Kind { get; }

    /// <summary>Abre apenas a raiz persistente do cofre (AppDataVaultPaths.Root); recusa UNC e componentes reparse.</summary>
    public static WindowsProtectedDirectory OpenPersistentRoot()
    {
        EnsureWindows();
        var root = PocketVault.Core.Persistence.AppDataVaultPaths.Root;
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new IOException("Não foi possível resolver a raiz persistente protegida.");
        }

        return OpenDirectoryPath(root, WindowsProtectedRootKind.Persistent, createLeaf: true);
    }

    /// <summary>Cria uma raiz temporária exclusiva sob %TEMP%, separada do armazenamento persistente.</summary>
    public static WindowsProtectedDirectory CreateTemporarySessionRoot()
    {
        EnsureWindows();
        using var tempBase = OpenDirectoryPath(Path.GetTempPath(), WindowsProtectedRootKind.TemporarySession, createLeaf: false);
        var name = $"PocketVault-{Guid.NewGuid():N}";
        return tempBase.CreatePrivateTemporaryDirectory(name);
    }

    /// <summary>Abre um subdiretório exclusivamente relativo ao handle desta instância.</summary>
    public WindowsProtectedDirectory OpenDirectory(string basename)
    {
        ValidateBasename(basename);
        lock (_lifetimeGate)
        {
            ThrowIfDisposed();
            using var lease = _handleChain.AcquireLease();
            var child = WindowsFileSystemNative.OpenDirectoryRelative(lease.DirectoryHandle, basename);
            return new WindowsProtectedDirectory(_handleChain.CreateChild(child), Kind);
        }
    }

    /// <summary>Cria um subdiretório exclusivamente relativo ao handle desta instância.</summary>
    public WindowsProtectedDirectory CreateDirectory(string basename)
    {
        ValidateBasename(basename);
        lock (_lifetimeGate)
        {
            ThrowIfDisposed();
            using var lease = _handleChain.AcquireLease();
            var child = WindowsFileSystemNative.CreateDirectoryRelative(lease.DirectoryHandle, basename);
            return new WindowsProtectedDirectory(_handleChain.CreateChild(child), Kind);
        }
    }

    private WindowsProtectedDirectory CreatePrivateTemporaryDirectory(string basename)
    {
        ValidateBasename(basename);
        if (Kind != WindowsProtectedRootKind.TemporarySession)
        {
            throw new InvalidOperationException("Só uma raiz temporária pode criar uma raiz temporária privada.");
        }

        lock (_lifetimeGate)
        {
            ThrowIfDisposed();
            using var lease = _handleChain.AcquireLease();
            var child = WindowsFileSystemNative.CreatePrivateDirectoryRelative(lease.DirectoryHandle, basename);
            return new WindowsProtectedDirectory(_handleChain.CreateChild(child), Kind);
        }
    }

    /// <summary>Cria um ficheiro novo relativo ao diretório; nunca substitui um nome existente.</summary>
    public SafeFileHandle CreateFile(string basename)
    {
        return CreateFileCore(basename, afterLeaseAcquired: null);
    }

    internal SafeFileHandle CreateFileWhileLeaseHeldForTests(string basename, Action afterLeaseAcquired)
    {
        ArgumentNullException.ThrowIfNull(afterLeaseAcquired);
        return CreateFileCore(basename, afterLeaseAcquired);
    }

    private SafeFileHandle CreateFileCore(string basename, Action? afterLeaseAcquired)
    {
        ValidateBasename(basename);
        using var lease = AcquireLease();
        afterLeaseAcquired?.Invoke();
        return WindowsFileSystemNative.CreateFileRelative(lease.DirectoryHandle, basename);
    }

    /// <summary>Abre um ficheiro relativo ao diretório, recusando diretórios e reparse points.</summary>
    public SafeFileHandle OpenFile(string basename, FileAccess access = FileAccess.Read)
    {
        ValidateBasename(basename);
        using var lease = AcquireLease();
        return WindowsFileSystemNative.OpenFileRelative(lease.DirectoryHandle, basename, access);
    }

    /// <summary>Lista ficheiros regulares imediatos, sem seguir entradas reparse.</summary>
    public IReadOnlyList<string> ListFiles()
    {
        using var lease = AcquireLease();
        lock (_enumerationGate)
        {
            return WindowsFileSystemNative.ListFilesRelative(lease.DirectoryHandle);
        }
    }

    /// <summary>Renomeia um ficheiro dentro do mesmo diretório aberto, sem substituir destinos existentes.</summary>
    public void RenameFile(string sourceBasename, string destinationBasename)
    {
        ValidateBasename(sourceBasename);
        ValidateBasename(destinationBasename);
        using var lease = AcquireLease();
        using var file = WindowsFileSystemNative.OpenFileForMutationRelative(lease.DirectoryHandle, sourceBasename);
        WindowsFileSystemNative.RenameFileRelative(file, lease.DirectoryHandle, destinationBasename);
    }

    /// <summary>Elimina apenas o ficheiro indicado, através do handle validado e relativo ao diretório aberto.</summary>
    public void DeleteFile(string basename)
    {
        ValidateBasename(basename);
        using var lease = AcquireLease();
        using var file = WindowsFileSystemNative.OpenFileForMutationRelative(lease.DirectoryHandle, basename);
        WindowsFileSystemNative.DeleteFileByHandle(file);
    }

    public void Dispose()
    {
        lock (_lifetimeGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _handleChain.Release();
        }
    }

    internal static WindowsProtectedDirectory OpenSyntheticRootForTests(string path, WindowsProtectedRootKind kind)
    {
        EnsureWindows();
        return OpenDirectoryPath(path, kind, createLeaf: false);
    }

    internal static WindowsProtectedDirectory CreatePrivateTemporaryRootForTests(WindowsProtectedDirectory parent, string basename)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return parent.CreatePrivateTemporaryDirectory(basename);
    }

    internal SafeFileHandle DuplicateDirectoryHandleForTests()
    {
        using var lease = AcquireLease();
        return WindowsFileSystemNative.DuplicateHandleForTests(lease.DirectoryHandle);
    }

    private static WindowsProtectedDirectory OpenDirectoryPath(string path, WindowsProtectedRootKind kind, bool createLeaf)
    {
        var fullPath = Path.GetFullPath(path);
        var volumeRoot = Path.GetPathRoot(fullPath);
        if (volumeRoot is null || volumeRoot.Length != 3 || volumeRoot[1] != ':' || volumeRoot[2] != '\\')
        {
            throw new IOException("A raiz protegida tem de estar num volume local com letra atribuída.");
        }

        var rootHandle = WindowsFileSystemNative.OpenVolumeRoot(volumeRoot);
        var traversed = new List<SafeFileHandle> { rootHandle };
        try
        {
            var components = fullPath[volumeRoot.Length..]
                .Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            if (components.Length == 0)
            {
                throw new IOException("A raiz protegida não pode ser a raiz do volume.");
            }

            for (var index = 0; index < components.Length; index++)
            {
                ValidateBasename(components[index]);
                var isLeaf = index == components.Length - 1;
                SafeFileHandle next;
                try
                {
                    var needsChildMutationRights = isLeaf || (createLeaf && index == components.Length - 2);
                    next = needsChildMutationRights
                        ? WindowsFileSystemNative.OpenDirectoryRelative(traversed[^1], components[index])
                        : WindowsFileSystemNative.OpenDirectoryTraversalRelative(traversed[^1], components[index]);
                }
                catch (FileNotFoundException) when (createLeaf && isLeaf)
                {
                    next = WindowsFileSystemNative.CreateDirectoryRelative(traversed[^1], components[index]);
                }

                traversed.Add(next);
            }

            var chain = DirectoryHandleChain.CreateRoot(traversed.ToArray());
            traversed.Clear();
            return new WindowsProtectedDirectory(chain, kind);
        }
        finally
        {
            foreach (var handle in traversed.AsEnumerable().Reverse())
            {
                handle.Dispose();
            }
        }
    }

    private static void ValidateBasename(string basename)
    {
        if (string.IsNullOrEmpty(basename)
            || basename.Length > 255
            || basename is "." or ".."
            || basename[^1] is '.' or ' '
            || basename.Any(character => character < ' '
                || character is '\\' or '/' or ':' or '<' or '>' or '"' or '|' or '?' or '*'))
        {
            throw new ArgumentException("O nome tem de ser um basename Windows válido.", nameof(basename));
        }
    }

    private DirectoryHandleChain.HandleLease AcquireLease()
    {
        lock (_lifetimeGate)
        {
            ThrowIfDisposed();
            return _handleChain.AcquireLease();
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("O armazenamento protegido requer Windows.");
        }
    }

    private sealed class DirectoryHandleChain
    {
        private readonly object _gate = new();
        private readonly DirectoryHandleChain? _parent;
        private readonly SafeFileHandle[] _ownedHandles;
        private readonly SafeFileHandle _directoryHandle;
        private int _references = 1;
        private bool _released;

        private DirectoryHandleChain(SafeFileHandle[] ownedHandles, DirectoryHandleChain? parent)
        {
            _ownedHandles = ownedHandles;
            _directoryHandle = ownedHandles[^1];
            _parent = parent;
        }

        public static DirectoryHandleChain CreateRoot(SafeFileHandle[] handles) => new(handles, parent: null);

        public SafeFileHandle DirectoryHandle => _directoryHandle;

        public DirectoryHandleChain CreateChild(SafeFileHandle child)
        {
            AddReference();
            return new DirectoryHandleChain([child], this);
        }

        public HandleLease AcquireLease()
        {
            AddReference();
            var safeHandleReference = false;
            try
            {
                _directoryHandle.DangerousAddRef(ref safeHandleReference);
                return new HandleLease(this, _directoryHandle, safeHandleReference);
            }
            catch
            {
                if (safeHandleReference)
                {
                    _directoryHandle.DangerousRelease();
                }

                Release();
                throw new ObjectDisposedException(nameof(WindowsProtectedDirectory));
            }
        }

        public void Release()
        {
            SafeFileHandle[]? handlesToClose = null;
            DirectoryHandleChain? parentToRelease = null;
            lock (_gate)
            {
                if (_references <= 0)
                {
                    return;
                }

                _references--;
                if (_references == 0)
                {
                    _released = true;
                    handlesToClose = _ownedHandles;
                    parentToRelease = _parent;
                }
            }

            if (handlesToClose is not null)
            {
                foreach (var handle in handlesToClose.Reverse())
                {
                    handle.Dispose();
                }

                parentToRelease?.Release();
            }
        }

        private void AddReference()
        {
            lock (_gate)
            {
                if (_released)
                {
                    throw new ObjectDisposedException(nameof(WindowsProtectedDirectory));
                }

                _references++;
            }
        }

        internal sealed class HandleLease : IDisposable
        {
            private DirectoryHandleChain? _owner;
            private readonly bool _safeHandleReference;

            public HandleLease(DirectoryHandleChain owner, SafeFileHandle directoryHandle, bool safeHandleReference)
            {
                _owner = owner;
                DirectoryHandle = directoryHandle;
                _safeHandleReference = safeHandleReference;
            }

            public SafeFileHandle DirectoryHandle { get; }

            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _owner, null);
                if (owner is null)
                {
                    return;
                }

                if (_safeHandleReference)
                {
                    DirectoryHandle.DangerousRelease();
                }

                owner.Release();
            }
        }
    }
}

internal static class WindowsFileSystemNative
{
    private const uint DirectoryTraversalAccess = FileListDirectory
        | FileTraverse
        | FileReadAttributes
        | Synchronize;
    private const uint DirectoryAccess = FileListDirectory
        | FileTraverse
        | FileAddFile
        | FileAddSubdirectory
        | FileReadAttributes
        | ReadControl
        | Synchronize;
    internal const uint FileListDirectory = 0x0001;
    internal const uint FileAddFile = 0x0002;
    internal const uint FileAddSubdirectory = 0x0004;
    internal const uint FileTraverse = 0x0020;
    internal const uint FileReadAttributes = 0x0080;
    internal const uint FileWriteData = 0x0002;
    private const uint Delete = 0x00010000;
    internal const uint Synchronize = 0x00100000;
    private const uint ReadControl = 0x00020000;
    private const uint FileReadData = 0x0001;
    private const uint FileShareRead = 0x0001;
    private const uint FileShareWrite = 0x0002;
    private const uint FileOpen = 1;
    private const uint FileCreate = 2;
    private const uint FileDirectoryFile = 0x00000001;
    private const uint FileSynchronousIoNonAlert = 0x00000020;
    private const uint FileNonDirectoryFile = 0x00000040;
    private const uint FileOpenReparsePoint = 0x00200000;
    private const uint FileAttributeNormal = 0x00000080;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint OpenExisting = 3;
    private const uint FileAttributeTagInfoClass = 9;
    private const uint FileStandardInfoClass = 1;
    private const int StatusObjectNameNotFound = unchecked((int)0xC0000034);
    private const int StatusObjectPathNotFound = unchecked((int)0xC000003A);
    private const int StatusObjectNameCollision = unchecked((int)0xC0000035);
    private const int StatusNoMoreFiles = unchecked((int)0x80000006);
    private const uint ObjectAttributesCaseInsensitive = 0x00000040;
    private const int FileRenameInformation = 10;
    private const int FileDispositionInformation = 13;
    private const uint FileFullDirectoryInformation = 2;
    private const uint FileAttributeDirectory = 0x00000010;
    private const uint FileAttributeReparsePoint = 0x00000400;
    private const int DirectoryInformationBufferLength = 64 * 1024;
    private const int FileFullDirectoryInformationFileNameOffset = 68;

    internal static SafeFileHandle OpenVolumeRoot(string driveRoot)
    {
        var nativePath = $"\\\\?\\{driveRoot}";
        var handle = CreateFileW(
            nativePath,
            FileListDirectory | FileTraverse | FileReadAttributes | Synchronize,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException("Não foi possível abrir a raiz do volume com segurança.", new Win32Exception(error));
        }

        try
        {
            ValidateOpenedObject(handle, expectDirectory: true);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static SafeFileHandle OpenDirectoryRelative(SafeFileHandle parent, string basename) =>
        CreateRelative(parent, basename, DirectoryAccess, FileOpen, FileDirectoryFile);

    internal static SafeFileHandle OpenDirectoryTraversalRelative(SafeFileHandle parent, string basename) =>
        CreateRelative(parent, basename, DirectoryTraversalAccess, FileOpen, FileDirectoryFile);

    internal static SafeFileHandle CreateDirectoryRelative(SafeFileHandle parent, string basename) =>
        CreateRelative(parent, basename, DirectoryAccess, FileCreate, FileDirectoryFile);

    internal static SafeFileHandle CreatePrivateDirectoryRelative(SafeFileHandle parent, string basename)
    {
        using var descriptor = CurrentUserDirectorySecurityDescriptor.Create();
        return CreateRelative(parent, basename, DirectoryAccess, FileCreate, FileDirectoryFile, descriptor.Pointer);
    }

    internal static SafeFileHandle CreateFileRelative(SafeFileHandle parent, string basename)
    {
        var access = FileReadData | FileWriteData | FileReadAttributes | Synchronize;
        return CreateRelative(parent, basename, access, FileCreate, FileNonDirectoryFile);
    }

    internal static SafeFileHandle OpenFileRelative(SafeFileHandle parent, string basename, FileAccess access)
    {
        var desiredAccess = access switch
        {
            FileAccess.Read => FileReadData | FileReadAttributes | Synchronize,
            FileAccess.Write => FileWriteData | FileReadAttributes | Synchronize,
            FileAccess.ReadWrite => FileReadData | FileWriteData | FileReadAttributes | Synchronize,
            _ => throw new ArgumentOutOfRangeException(nameof(access))
        };
        var handle = CreateRelative(parent, basename, desiredAccess, FileOpen, FileNonDirectoryFile);
        try
        {
            ValidateSingleHardLink(handle);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static SafeFileHandle OpenFileForMutationRelative(SafeFileHandle parent, string basename)
    {
        var handle = CreateRelative(parent, basename, Delete | FileReadAttributes | Synchronize, FileOpen, FileNonDirectoryFile);
        try
        {
            ValidateSingleHardLink(handle);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static void ValidateDirectoryEnumerationProgress(ulong bytesReturned)
    {
        if (bytesReturned == 0)
        {
            throw new IOException("A enumeração do diretório protegido não avançou.");
        }
    }

    internal static IReadOnlyList<string> ListFilesRelative(SafeFileHandle directory)
    {
        var names = new List<string>();
        var buffer = Marshal.AllocHGlobal(DirectoryInformationBufferLength);
        try
        {
            var restartScan = true;
            while (true)
            {
                var status = NtQueryDirectoryFile(
                    directory,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out var ioStatusBlock,
                    buffer,
                    DirectoryInformationBufferLength,
                    FileFullDirectoryInformation,
                    returnSingleEntry: false,
                    IntPtr.Zero,
                    restartScan);
                restartScan = false;

                if (status == StatusNoMoreFiles)
                {
                    break;
                }

                if (status != 0)
                {
                    throw CreateNativeException(status);
                }

                var bytesReturned = ioStatusBlock.Information.ToUInt64();
                if (bytesReturned > DirectoryInformationBufferLength)
                {
                    throw new IOException("A enumeração do diretório protegido devolveu um tamanho inválido.");
                }

                ValidateDirectoryEnumerationProgress(bytesReturned);

                var bufferOffset = 0;
                while ((ulong)bufferOffset < bytesReturned)
                {
                    var remaining = checked((int)bytesReturned - bufferOffset);
                    if (remaining < FileFullDirectoryInformationFileNameOffset)
                    {
                        throw new IOException("A enumeração do diretório protegido devolveu uma entrada truncada.");
                    }

                    var entry = IntPtr.Add(buffer, bufferOffset);
                    var nextEntryOffset = unchecked((uint)Marshal.ReadInt32(entry));
                    var fileAttributes = unchecked((uint)Marshal.ReadInt32(entry, 56));
                    var fileNameLength = unchecked((uint)Marshal.ReadInt32(entry, 60));
                    var entryLength = nextEntryOffset == 0 ? remaining : checked((int)nextEntryOffset);

                    if (entryLength < FileFullDirectoryInformationFileNameOffset
                        || entryLength > remaining
                        || (nextEntryOffset != 0 && (nextEntryOffset & 7) != 0)
                        || (fileNameLength & 1) != 0
                        || fileNameLength > entryLength - FileFullDirectoryInformationFileNameOffset)
                    {
                        throw new IOException("A enumeração do diretório protegido devolveu uma entrada inválida.");
                    }

                    if ((fileAttributes & (FileAttributeDirectory | FileAttributeReparsePoint)) == 0 && fileNameLength != 0)
                    {
                        var name = Marshal.PtrToStringUni(
                            IntPtr.Add(entry, FileFullDirectoryInformationFileNameOffset),
                            checked((int)fileNameLength / sizeof(char)))
                            ?? throw new IOException("A enumeração do diretório protegido devolveu um nome inválido.");

                        if (name is not "." and not "..")
                        {
                            names.Add(name);
                        }
                    }

                    if (nextEntryOffset == 0)
                    {
                        break;
                    }

                    bufferOffset = checked(bufferOffset + entryLength);
                }
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    internal static void RenameFileRelative(SafeFileHandle file, SafeFileHandle parent, string destinationBasename)
    {
        var nameLength = checked(destinationBasename.Length * sizeof(char));
        var headerLength = checked((IntPtr.Size * 2) + sizeof(uint));
        var informationLength = checked(headerLength + nameLength);
        var information = Marshal.AllocHGlobal(informationLength);
        try
        {
            for (var offset = 0; offset < informationLength; offset++)
            {
                Marshal.WriteByte(information, offset, 0);
            }

            // FILE_RENAME_INFORMATION: ReplaceIfExists, RootDirectory, FileNameLength, FileName.
            Marshal.WriteIntPtr(information, IntPtr.Size, parent.DangerousGetHandle());
            Marshal.WriteInt32(information, IntPtr.Size * 2, nameLength);
            Marshal.Copy(destinationBasename.ToCharArray(), 0, IntPtr.Add(information, headerLength), destinationBasename.Length);

            var status = NtSetInformationFile(file, out _, information, (uint)informationLength, FileRenameInformation);
            if (status < 0)
            {
                throw CreateNativeException(status);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(information);
        }
    }

    internal static void DeleteFileByHandle(SafeFileHandle file)
    {
        var disposition = Marshal.AllocHGlobal(sizeof(byte));
        try
        {
            Marshal.WriteByte(disposition, 1);
            var status = NtSetInformationFile(file, out _, disposition, sizeof(byte), FileDispositionInformation);
            if (status < 0)
            {
                throw CreateNativeException(status);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(disposition);
        }
    }

    internal static SafeFileHandle DuplicateHandleForTests(SafeFileHandle source)
    {
        if (!DuplicateHandle(GetCurrentProcess(), source, GetCurrentProcess(), out var duplicate, 0, false, 2))
        {
            var error = Marshal.GetLastWin32Error();
            duplicate.Dispose();
            throw new IOException("Não foi possível duplicar o handle sintético.", new Win32Exception(error));
        }

        return duplicate;
    }

    private static SafeFileHandle CreateRelative(
        SafeFileHandle parent,
        string basename,
        uint desiredAccess,
        uint disposition,
        uint objectTypeOption,
        IntPtr securityDescriptor = default,
        uint shareAccess = FileShareRead | FileShareWrite)
    {
        var nameBuffer = Marshal.StringToHGlobalUni(basename);
        var unicodeNamePointer = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        var objectAttributesPointer = Marshal.AllocHGlobal(Marshal.SizeOf<ObjectAttributes>());
        try
        {
            var byteLength = checked((ushort)(basename.Length * sizeof(char)));
            Marshal.StructureToPtr(new UnicodeString
            {
                Length = byteLength,
                MaximumLength = checked((ushort)(byteLength + sizeof(char))),
                Buffer = nameBuffer
            }, unicodeNamePointer, fDeleteOld: false);

            Marshal.StructureToPtr(new ObjectAttributes
            {
                Length = (uint)Marshal.SizeOf<ObjectAttributes>(),
                RootDirectory = parent.DangerousGetHandle(),
                ObjectName = unicodeNamePointer,
                Attributes = ObjectAttributesCaseInsensitive,
                SecurityDescriptor = securityDescriptor
            }, objectAttributesPointer, fDeleteOld: false);

            var status = NtCreateFile(
                out var handle,
                desiredAccess,
                objectAttributesPointer,
                out _,
                IntPtr.Zero,
                objectTypeOption == FileDirectoryFile ? FileAttributeDirectory : FileAttributeNormal,
                shareAccess,
                disposition,
                objectTypeOption | FileOpenReparsePoint | FileSynchronousIoNonAlert,
                IntPtr.Zero,
                0);

            if (status < 0)
            {
                handle.Dispose();
                throw CreateNativeException(status);
            }

            try
            {
                ValidateOpenedObject(handle, expectDirectory: objectTypeOption == FileDirectoryFile);
                return handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(objectAttributesPointer);
            Marshal.FreeHGlobal(unicodeNamePointer);
            Marshal.FreeHGlobal(nameBuffer);
        }
    }

    private static void ValidateOpenedObject(SafeFileHandle handle, bool expectDirectory)
    {
        if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, FileAttributeTagInfoClass, out var info, (uint)Marshal.SizeOf<FileAttributeTagInformation>()))
        {
            throw new IOException("Não foi possível validar o objeto aberto.");
        }

        if ((info.FileAttributes & FileAttributeReparsePoint) != 0
            || ((info.FileAttributes & FileAttributeDirectory) != 0) != expectDirectory)
        {
            throw new IOException("O objeto aberto não corresponde ao tipo de ficheiro permitido.");
        }
    }

    private static void ValidateSingleHardLink(SafeFileHandle handle)
    {
        if (!GetFileStandardInformation(handle, FileStandardInfoClass, out var info, (uint)Marshal.SizeOf<FileStandardInformation>()))
        {
            throw new IOException("Não foi possível validar o número de ligações do ficheiro protegido.");
        }

        if (info.NumberOfLinks != 1)
        {
            throw new IOException("O ficheiro protegido tem ligações adicionais e foi recusado.");
        }
    }

    private static IOException CreateNativeException(int status)
    {
        if (status is StatusObjectNameNotFound or StatusObjectPathNotFound)
        {
            return new FileNotFoundException("O objeto protegido não existe.");
        }

        if (status == StatusObjectNameCollision)
        {
            return new IOException("O nome protegido já existe.");
        }

        return new IOException($"A operação relativa ao handle falhou (NTSTATUS 0x{status:X8}).");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(
        SafeFileHandle file,
        uint informationClass,
        out FileAttributeTagInformation information,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "GetFileInformationByHandleEx")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileStandardInformation(
        SafeFileHandle file,
        uint informationClass,
        out FileStandardInformation information,
        uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(
        IntPtr sourceProcess,
        SafeFileHandle sourceHandle,
        IntPtr targetProcess,
        out SafeFileHandle targetHandle,
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint options);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("ntdll.dll")]
    private static extern int NtCreateFile(
        out SafeFileHandle fileHandle,
        uint desiredAccess,
        IntPtr objectAttributes,
        out IoStatusBlock ioStatusBlock,
        IntPtr allocationSize,
        uint fileAttributes,
        uint shareAccess,
        uint createDisposition,
        uint createOptions,
        IntPtr eaBuffer,
        uint eaLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationFile(
        SafeFileHandle fileHandle,
        out IoStatusBlock ioStatusBlock,
        IntPtr fileInformation,
        uint length,
        int fileInformationClass);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryDirectoryFile(
        SafeFileHandle fileHandle,
        IntPtr @event,
        IntPtr apcRoutine,
        IntPtr apcContext,
        out IoStatusBlock ioStatusBlock,
        IntPtr fileInformation,
        uint length,
        uint fileInformationClass,
        [MarshalAs(UnmanagedType.U1)] bool returnSingleEntry,
        IntPtr fileName,
        [MarshalAs(UnmanagedType.U1)] bool restartScan);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public uint Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public IntPtr Status;
        public UIntPtr Information;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInformation
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInformation
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }
}

internal sealed class CurrentUserDirectorySecurityDescriptor : IDisposable
{
    private const uint AclRevision = 2;
    private const uint FileAllAccess = 0x001F01FF;
    private const uint ObjectInheritAce = 0x01;
    private const uint ContainerInheritAce = 0x02;
    private const ushort SeDaclProtected = 0x1000;
    private const uint SecurityDescriptorRevision = 1;
    private const int AclHeaderLength = 8;
    private const int AceHeaderAndMaskLength = 8;

    private readonly GCHandle _sidPin;
    private readonly IntPtr _acl;

    private CurrentUserDirectorySecurityDescriptor(GCHandle sidPin, IntPtr acl, IntPtr descriptor)
    {
        _sidPin = sidPin;
        _acl = acl;
        Pointer = descriptor;
    }

    public IntPtr Pointer { get; }

    public static CurrentUserDirectorySecurityDescriptor Create()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("A DACL privada temporária requer Windows.");
        }

        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User ?? throw new IOException("Não foi possível obter a identidade do utilizador atual.");
        var sidBytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(sidBytes, 0);
        var sidPin = GCHandle.Alloc(sidBytes, GCHandleType.Pinned);
        var acl = IntPtr.Zero;
        var descriptor = IntPtr.Zero;
        try
        {
            var aclLength = checked((uint)(AclHeaderLength + AceHeaderAndMaskLength + sidBytes.Length));
            acl = Marshal.AllocHGlobal((int)aclLength);
            descriptor = Marshal.AllocHGlobal(Marshal.SizeOf<AbsoluteSecurityDescriptor>());
            if (!InitializeAcl(acl, aclLength, AclRevision)
                || !AddAccessAllowedAceEx(acl, AclRevision, ObjectInheritAce | ContainerInheritAce, FileAllAccess, sidPin.AddrOfPinnedObject())
                || !InitializeSecurityDescriptor(descriptor, SecurityDescriptorRevision)
                || !SetSecurityDescriptorOwner(descriptor, sidPin.AddrOfPinnedObject(), false)
                || !SetSecurityDescriptorDacl(descriptor, true, acl, false)
                || !SetSecurityDescriptorControl(descriptor, SeDaclProtected, SeDaclProtected))
            {
                throw new IOException("Não foi possível construir a DACL privada da raiz temporária.", new Win32Exception(Marshal.GetLastWin32Error()));
            }

            return new CurrentUserDirectorySecurityDescriptor(sidPin, acl, descriptor);
        }
        catch
        {
            if (descriptor != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(descriptor);
            }

            if (acl != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(acl);
            }

            sidPin.Free();
            throw;
        }
    }

    public void Dispose()
    {
        Marshal.FreeHGlobal(Pointer);
        Marshal.FreeHGlobal(_acl);
        _sidPin.Free();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AbsoluteSecurityDescriptor
    {
        public byte Revision;
        public byte Sbz1;
        public ushort Control;
        public IntPtr Owner;
        public IntPtr Group;
        public IntPtr Sacl;
        public IntPtr Dacl;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeAcl(IntPtr acl, uint aclLength, uint aclRevision);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddAccessAllowedAceEx(IntPtr acl, uint aclRevision, uint aceFlags, uint accessMask, IntPtr sid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeSecurityDescriptor(IntPtr securityDescriptor, uint revision);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSecurityDescriptorOwner(IntPtr securityDescriptor, IntPtr owner, [MarshalAs(UnmanagedType.Bool)] bool ownerDefaulted);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSecurityDescriptorDacl(IntPtr securityDescriptor, [MarshalAs(UnmanagedType.Bool)] bool daclPresent, IntPtr dacl, [MarshalAs(UnmanagedType.Bool)] bool daclDefaulted);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSecurityDescriptorControl(IntPtr securityDescriptor, ushort controlBitsOfInterest, ushort controlBitsToSet);
}
