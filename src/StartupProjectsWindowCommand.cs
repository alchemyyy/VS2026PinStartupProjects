using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace VS2026PinStartupProjects;

/// <summary>
/// Shows the startup-project selector tool window.
/// </summary>
internal sealed class StartupProjectsWindowCommand
{
    /// <summary>
    /// Command ID in the VSCT file.
    /// </summary>
    public const int CommandId = 0x0100;

    /// <summary>
    /// Command set GUID in the VSCT file.
    /// </summary>
    public static readonly Guid CommandSet = new Guid("234695ce-cf17-46fb-9316-240a5f86f80c");

    private readonly AsyncPackage package;

    private StartupProjectsWindowCommand(AsyncPackage package, OleMenuCommandService commandService)
    {
        this.package = package ?? throw new ArgumentNullException(nameof(package));

        CommandID commandId = new CommandID(CommandSet, CommandId);
        MenuCommand menuCommand = new MenuCommand(this.Execute, commandId);
        commandService.AddCommand(menuCommand);
    }

    /// <summary>
    /// Initializes the command.
    /// </summary>
    /// <param name="package">Package that owns the command.</param>
    public static async System.Threading.Tasks.Task InitializeAsync(AsyncPackage package)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(package.DisposalToken);

        OleMenuCommandService? commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
        if (commandService is null)
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, "Could not acquire OleMenuCommandService.");
            return;
        }

        _ = new StartupProjectsWindowCommand(package, commandService);
    }

    private void Execute(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            this.package.JoinableTaskFactory.Run(async delegate
            {
                ToolWindowPane window = await this.package.ShowToolWindowAsync(
                    typeof(StartupProjectsToolWindow),
                    0,
                    true,
                    this.package.DisposalToken);

                if (window is null || window.Frame is null)
                    throw new NotSupportedException("Cannot create the Startup Projects tool window.");
            });
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            VsShellUtilities.ShowMessageBox(
                this.package,
                exception.Message,
                "Startup Projects",
                OLEMSGICON.OLEMSGICON_CRITICAL,
                OLEMSGBUTTON.OLEMSGBUTTON_OK,
                OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }
    }
}
