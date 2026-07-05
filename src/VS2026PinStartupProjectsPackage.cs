using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Task = System.Threading.Tasks.Task;

namespace VS2026PinStartupProjects;

/// <summary>
/// Registers the startup-project selector package with Visual Studio.
/// </summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[InstalledProductRegistration("VS2026 Pin Startup Projects", "Dockable startup project quick selector.", "1.0")]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideToolWindow(typeof(StartupProjectsToolWindow), Style = VsDockStyle.Float, Width = 360, Height = 420, Transient = false)]
[Guid(PackageGuidString)]
public sealed class VS2026PinStartupProjectsPackage : AsyncPackage
{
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

    /// <inheritdoc />
    protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await this.JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

        Instance = this;
        await StartupProjectsWindowCommand.InitializeAsync(this);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (Instance == this)
            Instance = null;

        base.Dispose(disposing);
    }
}
