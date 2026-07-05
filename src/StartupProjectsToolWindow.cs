using System;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.VisualStudio.Shell;

namespace VS2026PinStartupProjects;

/// <summary>
/// Hosts the startup-project selector control in a dockable Visual Studio tool window.
/// </summary>
[Guid("0866ebfd-e1c0-493f-8a07-b1268aff23c4")]
public sealed class StartupProjectsToolWindow : ToolWindowPane
{
    private const byte FallbackBackgroundComponent = 0x28;

    /// <summary>
    /// Initializes a new instance of the <see cref="StartupProjectsToolWindow"/> class.
    /// </summary>
    public StartupProjectsToolWindow() : base(null)
    {
        this.Caption = "Startup Projects";

        Grid darkHost = new Grid
        {
            Background = new SolidColorBrush(Color.FromRgb(
                FallbackBackgroundComponent,
                FallbackBackgroundComponent,
                FallbackBackgroundComponent)),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
        };

        darkHost.Children.Add(new StartupProjectsControl());
        this.Content = darkHost;
    }
}
