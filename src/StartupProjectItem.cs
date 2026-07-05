using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace VS2026PinStartupProjects;

/// <summary>
/// Represents one project shown in the startup-project selector.
/// </summary>
public sealed class StartupProjectItem(string name, string uniqueName, string fullName, bool isStartupProject) : INotifyPropertyChanged
{
    private bool isStartupProjectValue = isStartupProject;
    private bool isPathExpanded;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets the display name from Solution Explorer.
    /// </summary>
    public string Name
    {
        get;
    } = name;

    /// <summary>
    /// Gets the solution-unique project name used by the build system.
    /// </summary>
    public string UniqueName
    {
        get;
    } = uniqueName;

    /// <summary>
    /// Gets the project file path when one is available.
    /// </summary>
    public string FullName
    {
        get;
    } = fullName;

    /// <summary>
    /// Gets the path text shown when the path row is expanded.
    /// </summary>
    public string DisplayPath
    {
        get
        {
            return string.IsNullOrWhiteSpace(this.FullName)
                ? this.UniqueName
                : this.FullName;
        }
    }

    /// <summary>
    /// Gets a value indicating whether this project is currently a startup project.
    /// </summary>
    public bool IsStartupProject
    {
        get
        {
            return this.isStartupProjectValue;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the project path row is visible.
    /// </summary>
    public bool IsPathExpanded
    {
        get
        {
            return this.isPathExpanded;
        }
    }

    /// <summary>
    /// Updates whether this project is currently the startup project.
    /// </summary>
    public void SetStartupProject(bool isStartupProject)
    {
        if (this.isStartupProjectValue == isStartupProject)
            return;

        this.isStartupProjectValue = isStartupProject;
        this.OnPropertyChanged(nameof(this.IsStartupProject));
    }

    /// <summary>
    /// Toggles the expanded path row.
    /// </summary>
    public void TogglePathExpansion()
    {
        this.isPathExpanded = !this.isPathExpanded;
        this.OnPropertyChanged(nameof(this.IsPathExpanded));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
