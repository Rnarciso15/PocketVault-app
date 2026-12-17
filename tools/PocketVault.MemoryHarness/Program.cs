// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using System.IO;
using System.Runtime;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PocketVault.App;
using PocketVault.Application.Lifecycle;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Persistence;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;
using PocketVault.Application.Vaults;

namespace PocketVault.MemoryHarness;

/// <summary>
/// Measures where PocketVault's memory goes, using only a synthetic vault in an isolated profile.
/// </summary>
/// <remarks>
/// The application graph is built by the application's own <c>CompositionRoot.Compose</c> (visible to
/// this assembly through <c>InternalsVisibleTo</c>), so the view models, adapters and window are the
/// ones the real application builds; what is NOT run is <c>App.OnStartup</c> (no update check, no
/// single-instance guard, no auto-lock timer, no sync, no network).
///
/// Profile isolation: before anything touches <see cref="AppDataVaultPaths"/> this harness points
/// <c>POCKETVAULT_TEST_PROFILE_ROOT</c> at a GUID folder under the temporary directory and refuses to
/// start unless the resolved root is that folder. The real <c>%LOCALAPPDATA%\PocketVault</c> is never
/// read or written, and the folder is deleted at the end (unless <c>--keep</c>).
///
/// Every stage is sampled twice: as the process sits, and again after a forced compacting collection.
/// The gap separates memory that is merely still committed from memory that something still holds.
/// The forced collection is a measuring instrument and belongs only here.
/// </remarks>
internal static class Program
{
    private const int DefaultEntries = 300;
    private const int DefaultCycles = 10;
    private const string ProfileVariable = "POCKETVAULT_TEST_PROFILE_ROOT";
    private static readonly string Password = "synthetic-harness-master-password";

    private static readonly List<MemorySample> Samples = [];

    [STAThread]
    public static int Main(string[] args)
    {
        var entries = Argument(args, "--entries", DefaultEntries);
        var cycles = Argument(args, "--cycles", DefaultCycles);

        // Creating the vault costs two key derivations, and a process that has already run
        // Argon2id no longer has a clean baseline to report. --keep leaves the synthetic profile
        // behind and prints its id; --reuse <id> opens it in a later process that has derived
        // nothing yet, which is what the application itself does on a normal start.
        var reuseId = Text(args, "--reuse");
        var reuse = reuseId is not null;
        var keep = reuse || args.Contains("--keep", StringComparer.OrdinalIgnoreCase);

        Console.OutputEncoding = Encoding.UTF8;

        // Before anything else, and before the first use of AppDataVaultPaths (the resolver reads the
        // variable once). If this cannot be guaranteed the harness does not start.
        string profile;
        try { profile = IsolateProfile(reuseId); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or TypeInitializationException or IOException)
        {
            Console.Error.WriteLine($"REFUSED: could not isolate a synthetic profile under the temp directory ({exception.GetType().Name}). No vault was opened.");
            return 2;
        }

        var openStoreRoot = TemporaryOpenStore.ResolveDefaultRoot(AppContext.BaseDirectory);
        var openStoreExisted = Directory.Exists(openStoreRoot);

        Console.WriteLine($"synthetic-only=true; entries={entries}; cycles={cycles}; profile={profile}");
        Console.WriteLine($"gc=workstation:{!GCSettings.IsServerGC}; cores={Environment.ProcessorCount}; kdf={KdfParameters.Recommended.MemoryKiB / 1024}MiB/{KdfParameters.Recommended.Iterations}it/{KdfParameters.Recommended.Parallelism}p");

        try
        {
            // Stage 0 is the runtime itself: process started, no WPF, no vault. Everything the
            // later stages report is on top of this.
            Sample("00-process-start", diagnostic: false);

            if (reuse) Console.WriteLine("reusing a synthetic profile from a previous run; no key derived yet in this process");
            else CreateSyntheticVault(entries);
            Sample(reuse ? "01-no-vault-work-in-this-process" : "01-vault-created-no-ui", diagnostic: true);

            var exit = RunApplication(entries, cycles);
            Report();
            return exit;
        }
        finally
        {
            if (!keep) Clean(profile);
            else Console.WriteLine($"kept synthetic profile id={Path.GetFileName(profile)} (use --reuse {Path.GetFileName(profile)})");
            // The application's composition sweeps/uses a per-install folder under %TEMP% (it is the
            // portable-open store); remove it only if this run is what created it.
            if (!openStoreExisted) Clean(openStoreRoot);
        }
    }

    /// <summary>
    /// Points the application's profile resolver at a GUID folder under <c>%TEMP%\PocketVault-TestProfiles</c>
    /// and verifies the resolved root is exactly that folder, outside the real LocalAppData profile.
    /// </summary>
    private static string IsolateProfile(string? reuseId)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        var id = reuseId ?? Guid.NewGuid().ToString("N");
        if (!Guid.TryParseExact(id, "N", out _))
            throw new ArgumentException("The profile id must be a GUID without hyphens.", nameof(reuseId));
        var parent = Path.Combine(temp, "PocketVault-TestProfiles");
        var root = Path.GetFullPath(Path.Combine(parent, id));
        if (reuseId is not null && !Directory.Exists(root))
            throw new InvalidOperationException("The requested synthetic profile does not exist.");
        Directory.CreateDirectory(root);

        Environment.SetEnvironmentVariable(ProfileVariable, root);

        // First touch of the resolver in this process.
        var resolved = Path.GetFullPath(AppDataVaultPaths.Root);
        var real = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PocketVault"));
        var under = temp.EndsWith(Path.DirectorySeparatorChar) ? temp : temp + Path.DirectorySeparatorChar;
        if (!string.Equals(resolved, root, StringComparison.OrdinalIgnoreCase)
            || !resolved.StartsWith(under, StringComparison.OrdinalIgnoreCase)
            || resolved.StartsWith(real, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The resolved profile root is not the isolated temporary profile.");
        return resolved;
    }

    // ---- the application under measurement ------------------------------------------------

    private static int RunApplication(int entries, int cycles)
    {
        // The resources App.xaml declares, in the same order; App.xaml itself is not run because
        // that would go through App.OnStartup.
        var application = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark });
        application.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PocketVault.App;component/Themes/VaultTheme.xaml") });
        application.Resources["BooleanToVisibilityConverter"] = new System.Windows.Controls.BooleanToVisibilityConverter();
        Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply((System.Windows.Media.Color)application.FindResource("Pv.Accent.Color"), Wpf.Ui.Appearance.ApplicationTheme.Dark, false, false);

        application.Startup += async (_, _) =>
        {
            try { await ScenarioAsync(application, entries, cycles); }
            catch (Exception exception) { Console.WriteLine($"FAILED: {exception.GetType().Name}"); }
            finally { application.Shutdown(); }
        };
        return application.Run();
    }

    private static async Task ScenarioAsync(System.Windows.Application application, int entries, int cycles)
    {
        var operations = new ApplicationOperationCoordinator();
        MainWindow? window = null;
        ShellViewModel? shell = null;
        // The same composition the application uses. The window handle and exit callbacks are the
        // only differences: the harness has no tray-driven exit and never installs an update.
        shell = new ShellViewModel(CompositionRoot.Compose(operations, () => shell?.Session,
            () => window is null ? IntPtr.Zero : new WindowInteropHelper(window).Handle,
            () => System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PocketVault.App;component/Assets/PocketVault.MultiSize.ico"))!.Stream,
            () => Task.CompletedTask,
            () => Task.FromResult(false)));
        shell.Notes.UsePreferences(CompositionRoot.NoteEditorPreferences());

        window = new MainWindow { DataContext = shell, ShowActivated = false };
        window.Show();
        await PumpAsync(window);
        Sample("02-locked-startup", diagnostic: true);

        // The tray icon is part of the running application's footprint, so it is part of the
        // measurement. It is also why the process keeps a WinForms message loop alive.
        var tray = CreateTray();
        await PumpAsync(window);
        Sample("03-locked-with-tray", diagnostic: true);

        Sample("04-before-unlock", diagnostic: false);
        var outcome = await shell.UnlockOrCreateAsync(Password, Password);
        Console.WriteLine($"unlock={outcome}");
        await PumpAsync(window);
        // Deliberately not collected first: this is what the process looks like the instant a
        // key derivation has finished, which is the number Task Manager shows.
        Sample("05-unlocked-raw", diagnostic: false);
        Sample("06-unlocked-after-gc", diagnostic: true);

        await shell.NavigateAsync("Entradas");
        await PumpAsync(window);
        Sample($"07-entries-{entries}-rendered", diagnostic: true);

        var pages = new[] { "Favoritos", "Categorias", "Gerador", "Notas", "Documentos", "Backups", "Importar", "Segurança", "Atalhos", "Sobre", "Entradas" };
        foreach (var page in pages)
        {
            await shell.NavigateAsync(page);
            await PumpAsync(window);
        }
        Sample("08-after-navigating-all-pages", diagnostic: true);

        var views = TrackViews(window);
        var visualsWhenUnlocked = CountVisuals(window);

        await shell.LockAsync();
        await PumpAsync(window);
        Sample("09-locked-again", diagnostic: true);

        window.Hide();
        await PumpAsync(window);
        Sample("10-hidden-background", diagnostic: true);

        Console.WriteLine($"visuals: unlocked={visualsWhenUnlocked}; afterLock={CountVisuals(window)}");
        Console.WriteLine($"views alive after lock+GC: {views.Count(reference => reference.IsAlive)}/{views.Count}");

        // ---- repeated cycles ---------------------------------------------------------------
        // The question a single lock cannot answer: does anything accumulate? Each cycle is a
        // full unlock, a walk through every page, and a lock, sampled after a forced collection
        // so only what is genuinely retained can show up as growth.
        Console.WriteLine($"cycle,heapMB,committedMB,workingSetMB,privateMB,visuals,gen2");
        for (var cycle = 1; cycle <= cycles; cycle++)
        {
            await shell.UnlockOrCreateAsync(Password, Password);
            foreach (var page in pages)
            {
                await shell.NavigateAsync(page);
                await PumpAsync(window);
            }
            await shell.LockAsync();
            await PumpAsync(window);
            var sample = Sample($"cycle-{cycle:D2}", diagnostic: true, record: false);
            Console.WriteLine($"{cycle},{Mb(sample.ManagedHeap)},{Mb(sample.Committed)},{Mb(sample.WorkingSet)},{Mb(sample.Private)},{CountVisuals(window)},{sample.Gen2}");
            Samples.Add(sample);
        }

        Sample("11-after-all-cycles", diagnostic: true);

        tray?.Dispose();
        await shell.DisposeAsync();
        operations.Dispose();
    }

    // ---- synthetic data ---------------------------------------------------------------------

    private static void CreateSyntheticVault(int count)
    {
        var password = Encoding.UTF8.GetBytes(Password);
        var repository = new SqliteVaultRepository();
        var service = new VaultService(repository, new Argon2idKeyDerivationService(), new AesGcmCryptoService());
        service.CreateAsync(password).GetAwaiter().GetResult();
        using var access = service.OpenAsync(password).GetAwaiter().GetResult();
        for (var index = 0; index < count; index++)
            service.CreateEntryAsync(access, SyntheticEntry(index)).GetAwaiter().GetResult();
        CryptographicOperations.ZeroMemory(password);
    }

    private static LoginEntry SyntheticEntry(int index) => new(
        Guid.NewGuid(),
        $"account-{index:D5}",
        $"user-{index % 97:D2}@synthetic.invalid",
        $"synthetic-secret-{index:D5}",
        index % 3 == 0 ? $"https://service-{index % 31}.synthetic.invalid" : string.Empty,
        $"synthetic-notes-{index % 19}",
        index % 7 == 0 ? null : $"folder-{index % 11:D2}",
        [$"tag-{index % 13:D2}", $"group-{index % 5:D2}"],
        index % 4 == 0,
        0);

    // ---- measurement ------------------------------------------------------------------------

    private sealed record MemorySample(string Label, long WorkingSet, long Private, long ManagedHeap, long Committed,
        long Fragmented, long LargeObjectHeap, int Gen0, int Gen1, int Gen2);

    private static MemorySample Sample(string label, bool diagnostic, bool record = true)
    {
        if (diagnostic) ForceCollection();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var info = GC.GetGCMemoryInfo();
        var generations = info.GenerationInfo;
        var loh = generations.Length > 3 ? generations[3].SizeAfterBytes : 0;
        var sample = new MemorySample(label, process.WorkingSet64, process.PrivateMemorySize64, GC.GetTotalMemory(false),
            info.TotalCommittedBytes, info.FragmentedBytes, loh,
            GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        if (record) Samples.Add(sample);
        return sample;
    }

    /// <summary>
    /// A diagnostic instrument, never a fix.
    /// </summary>
    /// <remarks>
    /// Compacting the large object heap is the part that matters: a 256 MiB key-derivation
    /// buffer lands there, and without compaction its space stays committed long after nothing
    /// refers to it. Measuring with and without this is how "retained" gets told apart from
    /// "not yet given back".
    /// </remarks>
    private static void ForceCollection()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    private static void Report()
    {
        Console.WriteLine();
        Console.WriteLine("stage,workingSetMB,privateMB,managedHeapMB,gcCommittedMB,lohMB,fragmentedMB,nativeApproxMB,gen0,gen1,gen2");
        foreach (var sample in Samples)
            Console.WriteLine(string.Join(',', new[]
            {
                sample.Label,
                Mb(sample.WorkingSet).ToString(),
                Mb(sample.Private).ToString(),
                Mb(sample.ManagedHeap).ToString(),
                Mb(sample.Committed).ToString(),
                Mb(sample.LargeObjectHeap).ToString(),
                Mb(sample.Fragmented).ToString(),
                Mb(sample.Private - sample.Committed).ToString(),
                sample.Gen0.ToString(), sample.Gen1.ToString(), sample.Gen2.ToString()
            }));
    }

    private static long Mb(long bytes) => bytes / 1024 / 1024;

    // ---- retention probes -------------------------------------------------------------------

    /// <summary>Weak handles on every PocketVault view currently in the tree.</summary>
    private static List<WeakReference> TrackViews(DependencyObject root)
    {
        var tracked = new List<WeakReference>();
        Walk(root, element =>
        {
            if (element.GetType().Namespace?.StartsWith("PocketVault.App.Views", StringComparison.Ordinal) == true)
                tracked.Add(new WeakReference(element));
        });
        return tracked;
    }

    private static int CountVisuals(DependencyObject root)
    {
        var count = 0;
        Walk(root, _ => count++);
        return count;
    }

    private static void Walk(DependencyObject root, Action<DependencyObject> visit)
    {
        visit(root);
        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < children; index++) Walk(VisualTreeHelper.GetChild(root, index), visit);
    }

    /// <summary>Lets layout, rendering and any queued continuation actually happen.</summary>
    private static async Task PumpAsync(FrameworkElement element)
    {
        element.UpdateLayout();
        for (var round = 0; round < 3; round++)
            await element.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        await Task.Delay(60);
        await element.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
    }

    private static System.Windows.Forms.NotifyIcon? CreateTray()
    {
        try
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Abrir PocketVault");
            menu.Items.Add("Bloquear cofre");
            using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PocketVault.App;component/Assets/PocketVault.MultiSize.ico"))!.Stream;
            using var icon = new System.Drawing.Icon(stream);
            return new System.Windows.Forms.NotifyIcon { Icon = (System.Drawing.Icon)icon.Clone(), Text = "PocketVault", ContextMenuStrip = menu, Visible = true };
        }
        catch (Exception exception)
        {
            Console.WriteLine($"note: tray icon not created ({exception.GetType().Name})");
            return null;
        }
    }

    // ---- helpers ----------------------------------------------------------------------------

    private static string? Text(string[] args, string name) =>
        args.SkipWhile(argument => !string.Equals(argument, name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();

    private static int Argument(string[] args, string name, int fallback)
    {
        var value = args.SkipWhile(argument => !string.Equals(argument, name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        return int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
    }

    private static void Clean(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
