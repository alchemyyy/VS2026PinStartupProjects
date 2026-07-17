using System;
using System.ComponentModel.Design;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace VS2026PinStartupProjects;

/// <summary>
/// Registers the startup-project selector package with Visual Studio.
/// </summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[InstalledProductRegistration("VS2026 Pin Startup Projects", "Dockable startup project quick selector.", "1.0")]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideAutoLoad(UIContextGuids80.NoSolution, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideAutoLoad(UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideToolWindow(typeof(StartupProjectsToolWindow), Style = VsDockStyle.Float, Width = 360, Height = 420, Transient = false)]
[Guid(PackageGuidString)]
public sealed class VS2026PinStartupProjectsPackage : AsyncPackage
{
    private const string SolutionFilterOptionsKey = "StartupProjectsFilter";
    private const int SolutionFilterOptionsFormatVersion = 1;

    private readonly object solutionFilterSettingsLock = new object();
    private SolutionEvents? solutionEvents;
    private bool isSolutionFilterEnabled;
    private string solutionFilterPattern = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="VS2026PinStartupProjectsPackage"/> class.
    /// </summary>
    public VS2026PinStartupProjectsPackage()
    {
        this.AddOptionKey(SolutionFilterOptionsKey);
    }

    /// <summary>
    /// Package GUID string.
    /// </summary>
    public const string PackageGuidString = "097192c4-42fb-4357-9b99-78f735d486be";

    /// <summary>
    /// Log source shown in the Visual Studio activity log.
    /// </summary>
    public const string LogSource = "VS2026PinStartupProjects";

    /// <summary>
    /// Gets the package instance after Visual Studio loads it.
    /// </summary>
    public static VS2026PinStartupProjectsPackage? Instance
    {
        get;
        private set;
    }

    /// <summary>
    /// Occurs when the active solution's saved filter settings change.
    /// </summary>
    internal event EventHandler? SolutionFilterSettingsChanged;

    /// <summary>
    /// Gets a snapshot of the active solution's filter settings.
    /// </summary>
    internal (bool isEnabled, string pattern) GetSolutionFilterSettings()
    {
        lock (this.solutionFilterSettingsLock)
            return (this.isSolutionFilterEnabled, this.solutionFilterPattern);
    }

    /// <summary>
    /// Updates the filter settings that will be saved for the active solution.
    /// </summary>
    internal void SetSolutionFilterSettings(bool isEnabled, string pattern)
    {
        lock (this.solutionFilterSettingsLock)
        {
            this.isSolutionFilterEnabled = isEnabled;
            this.solutionFilterPattern = pattern ?? string.Empty;
        }
    }

    /// <summary>
    /// Clears filter settings after the active solution closes.
    /// </summary>
    internal void ResetSolutionFilterSettings()
    {
        this.SetSolutionFilterSettings(false, string.Empty);
        this.SolutionFilterSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await this.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        Instance = this;

        DTE2? dte = await this.GetServiceAsync(typeof(DTE)) as DTE2;
        if (dte is null)
        {
            ActivityLog.TryLogError(LogSource, "DTE service is unavailable for solution filter persistence.");
        }
        else
        {
            Events events = dte.Events;
            this.solutionEvents = events.SolutionEvents;
            this.solutionEvents.AfterClosing += this.OnSolutionClosed;
        }

        await StartupProjectsWindowCommand.InitializeAsync(this);
    }

    /// <inheritdoc />
    protected override void OnLoadOptions(string key, Stream stream)
    {
        if (!StringComparer.Ordinal.Equals(key, SolutionFilterOptionsKey))
        {
            base.OnLoadOptions(key, stream);
            return;
        }

        bool isEnabled = false;
        string pattern = string.Empty;

        try
        {
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                int formatVersion = reader.ReadInt32();
                if (formatVersion != SolutionFilterOptionsFormatVersion)
                    throw new InvalidDataException("The saved startup-project filter format is not supported.");

                isEnabled = reader.ReadBoolean();
                pattern = reader.ReadString();
            }
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(LogSource, exception.ToString());
        }

        this.SetSolutionFilterSettings(isEnabled, pattern);
        this.SolutionFilterSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    protected override void OnSaveOptions(string key, Stream stream)
    {
        if (!StringComparer.Ordinal.Equals(key, SolutionFilterOptionsKey))
        {
            base.OnSaveOptions(key, stream);
            return;
        }

        (bool isEnabled, string pattern) settings = this.GetSolutionFilterSettings();

        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(SolutionFilterOptionsFormatVersion);
            writer.Write(settings.isEnabled);
            writer.Write(settings.pattern);
            writer.Flush();
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Usage", "VSTHRD010:Invoke single-threaded types on Main thread", Justification = "Visual Studio disposes packages on the UI thread.")]
    protected override void Dispose(bool disposing)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (disposing && this.solutionEvents is not null)
        {
            this.solutionEvents.AfterClosing -= this.OnSolutionClosed;
            this.solutionEvents = null;
        }

        if (Instance == this)
            Instance = null;

        base.Dispose(disposing);
    }

    private void OnSolutionClosed()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.ResetSolutionFilterSettings();
    }
}
