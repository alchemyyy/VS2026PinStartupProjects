using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace VS2026PinStartupProjects;

/// <summary>
/// Provides solution projects and startup-project commands to the tool window UI.
/// </summary>
public sealed class StartupProjectsViewModel : INotifyPropertyChanged, IVsSelectionEvents, IDisposable
{
    private const int StartupSelectionPollingIntervalMilliseconds = 1000;
    private const int FilterMatchTimeoutMilliseconds = 100;
    private const double ProjectNameFontSize = 12.0;
    private const double ProjectNameWidthPadding = 36.0;
    private const double PixelsPerDip = 1.0;
    private static readonly Typeface ProjectNameTypeface = new Typeface(
        new FontFamily("Segoe UI"),
        FontStyles.Normal,
        FontWeights.SemiBold,
        FontStretches.Normal);

    private readonly VS2026PinStartupProjectsPackage package;
    private readonly DTE2 dte;
    private readonly IVsMonitorSelection? monitorSelection;
    private readonly DispatcherTimer startupSelectionPollingTimer;
    private readonly SolutionEvents solutionEvents;
    private readonly DebuggerEvents debuggerEvents;
    private bool isDisposed;
    private bool isSynchronizingSelectedProject;
    private bool isProjectSelectionEnabled = true;
    private bool isFilterEnabled;
    private bool isFilterPatternValid = true;
    private string filterPattern = string.Empty;
    private Regex? projectFilterRegex;
    private StartupProjectItem? selectedProject;
    private uint monitorSelectionCookie;
    private double longestProjectNameWidth;

    /// <summary>
    /// Initializes a new instance of the <see cref="StartupProjectsViewModel"/> class.
    /// </summary>
    public StartupProjectsViewModel(VS2026PinStartupProjectsPackage package, DTE2 dte, IVsMonitorSelection? monitorSelection)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        this.package = package ?? throw new ArgumentNullException(nameof(package));
        this.dte = dte ?? throw new ArgumentNullException(nameof(dte));
        this.monitorSelection = monitorSelection;

        (bool isEnabled, string pattern) filterSettings = this.package.GetSolutionFilterSettings();
        this.isFilterEnabled = filterSettings.isEnabled;
        this.filterPattern = filterSettings.pattern;

        this.Projects = new ObservableCollection<StartupProjectItem>();
        this.FilteredProjects = CollectionViewSource.GetDefaultView(this.Projects);
        this.FilteredProjects.Filter = this.IsProjectIncluded;
        this.startupSelectionPollingTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(StartupSelectionPollingIntervalMilliseconds),
        };

        Events events = this.dte.Events;
        this.solutionEvents = events.SolutionEvents;
        this.debuggerEvents = events.DebuggerEvents;

        this.AdviseSelectionEvents();
        this.startupSelectionPollingTimer.Tick += this.OnStartupSelectionPollingTimerTick;
        this.startupSelectionPollingTimer.Start();

        this.solutionEvents.Opened += this.OnSolutionOpened;
        this.solutionEvents.AfterClosing += this.OnSolutionClosed;
        this.solutionEvents.ProjectAdded += this.OnProjectAdded;
        this.solutionEvents.ProjectRemoved += this.OnProjectRemoved;
        this.solutionEvents.ProjectRenamed += this.OnProjectRenamed;
        this.debuggerEvents.OnEnterRunMode += this.OnEnterRunMode;
        this.debuggerEvents.OnEnterBreakMode += this.OnEnterBreakMode;
        this.debuggerEvents.OnEnterDesignMode += this.OnEnterDesignMode;
        this.package.SolutionFilterSettingsChanged += this.OnSolutionFilterSettingsChanged;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets a value indicating whether the view model is applying a Visual Studio startup-project change to the UI selection.
    /// </summary>
    public bool IsSynchronizingSelectedProject
    {
        get
        {
            return this.isSynchronizingSelectedProject;
        }
    }

    /// <summary>
    /// Gets the projects in the open solution.
    /// </summary>
    public ObservableCollection<StartupProjectItem> Projects
    {
        get;
    }

    /// <summary>
    /// Gets the project view after applying the optional regular-expression filter.
    /// </summary>
    public ICollectionView FilteredProjects
    {
        get;
    }

    /// <summary>
    /// Gets or sets a value indicating whether project filtering is active.
    /// </summary>
    public bool IsFilterEnabled
    {
        get
        {
            return this.isFilterEnabled;
        }

        set
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (this.isFilterEnabled == value)
                return;

            this.isFilterEnabled = value;
            this.OnPropertyChanged();
            this.UpdateProjectFilter();
            this.PersistSolutionFilterSettings();
        }
    }

    /// <summary>
    /// Gets or sets the regular expression used to filter projects.
    /// </summary>
    public string FilterPattern
    {
        get
        {
            return this.filterPattern;
        }

        set
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            string filterPatternValue = value ?? string.Empty;
            if (StringComparer.Ordinal.Equals(this.filterPattern, filterPatternValue))
                return;

            this.filterPattern = filterPatternValue;
            this.OnPropertyChanged();
            this.UpdateProjectFilter();
            this.PersistSolutionFilterSettings();
        }
    }

    /// <summary>
    /// Gets a value indicating whether the active filter is a valid regular expression.
    /// </summary>
    public bool IsFilterPatternValid
    {
        get
        {
            return this.isFilterPatternValid;
        }

        private set
        {
            if (this.isFilterPatternValid == value)
                return;

            this.isFilterPatternValid = value;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets the project selected because it is the current startup project.
    /// </summary>
    public StartupProjectItem? SelectedProject
    {
        get
        {
            return this.selectedProject;
        }

        private set
        {
            if (ReferenceEquals(this.selectedProject, value))
                return;

            this.isSynchronizingSelectedProject = true;

            try
            {
                this.selectedProject = value;
                this.OnPropertyChanged();
            }
            finally
            {
                this.isSynchronizingSelectedProject = false;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether startup-project selection is currently allowed.
    /// </summary>
    public bool IsProjectSelectionEnabled
    {
        get
        {
            return this.isProjectSelectionEnabled;
        }

        private set
        {
            if (this.isProjectSelectionEnabled == value)
                return;

            this.isProjectSelectionEnabled = value;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets the minimum row width based on the longest project name.
    /// </summary>
    public double LongestProjectNameWidth
    {
        get
        {
            return this.longestProjectNameWidth;
        }

        private set
        {
            if (Math.Abs(this.longestProjectNameWidth - value) < double.Epsilon)
                return;

            this.longestProjectNameWidth = value;
            this.OnPropertyChanged();
        }
    }

    /// <summary>
    /// Refreshes the project list from Visual Studio.
    /// </summary>
    public void RefreshProjects()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (this.isDisposed)
            return;

        this.SelectedProject = null;
        this.Projects.Clear();

        if (!this.IsSolutionOpen())
        {
            this.IsProjectSelectionEnabled = false;
            this.LongestProjectNameWidth = 0.0;
            return;
        }

        this.IsProjectSelectionEnabled = true;

        HashSet<string> startupProjectNames = this.GetStartupProjectNames();
        List<StartupProjectItem> projects = new List<StartupProjectItem>();
        this.CollectProjects(this.dte.Solution.Projects, startupProjectNames, projects);
        this.LongestProjectNameWidth = CalculateLongestProjectNameWidth(projects);

        for (int projectIndex = 0; projectIndex < projects.Count; projectIndex++)
            this.Projects.Add(projects[projectIndex]);

        this.ApplyStartupProjects(startupProjectNames);
    }

    /// <summary>
    /// Sets a single startup project in the active solution.
    /// </summary>
    public async Task SetStartupProjectAsync(StartupProjectItem startupProjectItem)
    {
        if (startupProjectItem is null)
            throw new ArgumentNullException(nameof(startupProjectItem));

        await this.package.JoinableTaskFactory.SwitchToMainThreadAsync(this.package.DisposalToken);

        if (this.isDisposed)
            return;

        bool wasSet = this.TrySetStartupProject(startupProjectItem);

        if (!wasSet)
            return;

        this.ApplyStartupProject(startupProjectItem);
    }

    /// <summary>
    /// Sets a startup project and starts it with the active solution configuration.
    /// </summary>
    public async Task SetStartupProjectAndStartAsync(StartupProjectItem startupProjectItem)
    {
        if (startupProjectItem is null)
            throw new ArgumentNullException(nameof(startupProjectItem));

        await this.package.JoinableTaskFactory.SwitchToMainThreadAsync(this.package.DisposalToken);

        if (this.isDisposed)
            return;

        if (this.IsDebugging() && !this.TryStopDebugging())
            return;

        bool wasSet = this.TrySetStartupProject(startupProjectItem);
        if (!wasSet)
            return;

        this.ApplyStartupProject(startupProjectItem);

        try
        {
            this.dte.Solution.SolutionBuild.Debug();
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (this.isDisposed)
            return;

        this.solutionEvents.Opened -= this.OnSolutionOpened;
        this.solutionEvents.AfterClosing -= this.OnSolutionClosed;
        this.solutionEvents.ProjectAdded -= this.OnProjectAdded;
        this.solutionEvents.ProjectRemoved -= this.OnProjectRemoved;
        this.solutionEvents.ProjectRenamed -= this.OnProjectRenamed;
        this.debuggerEvents.OnEnterRunMode -= this.OnEnterRunMode;
        this.debuggerEvents.OnEnterBreakMode -= this.OnEnterBreakMode;
        this.debuggerEvents.OnEnterDesignMode -= this.OnEnterDesignMode;
        this.package.SolutionFilterSettingsChanged -= this.OnSolutionFilterSettingsChanged;
        this.startupSelectionPollingTimer.Stop();
        this.startupSelectionPollingTimer.Tick -= this.OnStartupSelectionPollingTimerTick;
        this.UnadviseSelectionEvents();

        this.isDisposed = true;
    }

    private bool TrySetStartupProject(StartupProjectItem startupProjectItem)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            this.dte.Solution.SolutionBuild.StartupProjects = startupProjectItem.UniqueName;
            return true;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            return this.TrySetStartupProjectByFullName(startupProjectItem, exception);
        }
    }

    private bool TryStopDebugging()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            this.dte.Debugger.Stop(true);
            return true;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return false;
        }
    }

    private bool TrySetStartupProjectByFullName(StartupProjectItem startupProjectItem, Exception originalException)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (string.IsNullOrWhiteSpace(startupProjectItem.FullName))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, originalException.ToString());
            return false;
        }

        try
        {
            this.dte.Solution.SolutionBuild.StartupProjects = startupProjectItem.FullName;
            return true;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, originalException.ToString());
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return false;
        }
    }

    private void ApplyStartupProject(StartupProjectItem startupProjectItem)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        HashSet<string> startupProjectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddStartupProjectName(startupProjectNames, startupProjectItem.UniqueName);
        AddStartupProjectName(startupProjectNames, startupProjectItem.FullName);
        this.ApplyStartupProjects(startupProjectNames);
    }

    private void ApplyStartupProjects(HashSet<string> startupProjectNames)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        StartupProjectItem? selectedProjectValue = null;

        for (int projectIndex = 0; projectIndex < this.Projects.Count; projectIndex++)
        {
            StartupProjectItem project = this.Projects[projectIndex];
            bool isStartupProject = this.MatchesStartupProject(project, startupProjectNames);

            project.SetStartupProject(isStartupProject);

            if (isStartupProject && selectedProjectValue is null)
                selectedProjectValue = project;
        }

        this.SelectedProject = selectedProjectValue;
    }

    private void SynchronizeStartupProjectSelection()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (this.isDisposed)
            return;

        if (!this.IsSolutionOpen())
            return;

        HashSet<string> startupProjectNames = this.GetStartupProjectNames();
        this.ApplyStartupProjects(startupProjectNames);
    }

    private bool IsSolutionOpen()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            Solution solution = this.dte.Solution;
            return solution is not null && solution.IsOpen;
        }
        catch (COMException exception)
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return false;
        }
    }

    private bool IsDebugging()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            dbgDebugMode currentMode = this.dte.Debugger.CurrentMode;
            return currentMode != dbgDebugMode.dbgDesignMode;
        }
        catch (COMException exception)
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return true;
        }
    }

    private HashSet<string> GetStartupProjectNames()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        HashSet<string> startupProjectNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            object startupProjects = this.dte.Solution.SolutionBuild.StartupProjects;
            switch (startupProjects)
            {
                case string startupProjectName:
                    AddStartupProjectName(startupProjectNames, startupProjectName);
                    break;
                case Array startupProjectArray:
                    foreach (object startupProjectObject in startupProjectArray)
                    {
                        string? name = startupProjectObject as string;
                        AddStartupProjectName(startupProjectNames, name);
                    }

                    break;
            }
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }

        return startupProjectNames;
    }

    private void CollectProjects(Projects projects, HashSet<string> startupProjectNames, List<StartupProjectItem> result)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (projects is null)
            return;

        int projectCount = this.GetProjectCount(projects);
        for (int projectIndex = 1; projectIndex <= projectCount; projectIndex++)
        {
            Project? project = this.GetProjectAt(projects, projectIndex);
            if (project is null)
                continue;

            this.CollectProject(project, startupProjectNames, result);
        }
    }

    private void CollectProject(Project project, HashSet<string> startupProjectNames, List<StartupProjectItem> result)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (project is null)
            return;

        string projectKind = this.GetProjectKind(project);
        if (StringComparer.Ordinal.Equals(projectKind, EnvDTE.Constants.vsProjectKindSolutionItems))
        {
            this.CollectSolutionFolderProjects(project, startupProjectNames, result);
            return;
        }

        string uniqueName = this.GetProjectUniqueName(project);
        if (string.IsNullOrWhiteSpace(uniqueName))
            return;

        string fullName = this.GetProjectFullName(project);
        bool isStartupProject = startupProjectNames.Contains(uniqueName)
            || (!string.IsNullOrWhiteSpace(fullName) && startupProjectNames.Contains(fullName));

        string projectName = this.GetProjectName(project);
        StartupProjectItem startupProjectItem = new StartupProjectItem(
            projectName,
            uniqueName,
            fullName,
            isStartupProject);
        result.Add(startupProjectItem);
    }

    private void CollectSolutionFolderProjects(Project project, HashSet<string> startupProjectNames, List<StartupProjectItem> result)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            ProjectItems projectItems = project.ProjectItems;
            if (projectItems is null)
                return;

            int projectItemCount = projectItems.Count;
            for (int projectItemIndex = 1; projectItemIndex <= projectItemCount; projectItemIndex++)
            {
                ProjectItem projectItem = projectItems.Item(projectItemIndex);
                Project? subProject = projectItem.SubProject;
                if (subProject is null)
                    continue;

                this.CollectProject(subProject, startupProjectNames, result);
            }
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    private int GetProjectCount(Projects projects)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            return projects.Count;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return 0;
        }
    }

    private Project? GetProjectAt(Projects projects, int projectIndex)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            return projects.Item(projectIndex);
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return null;
        }
    }

    private string GetProjectKind(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            return project.Kind ?? string.Empty;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return string.Empty;
        }
    }

    private string GetProjectName(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            return project.Name ?? project.UniqueName ?? "Unnamed Project";
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return "Unnamed Project";
        }
    }

    private string GetProjectUniqueName(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            return project.UniqueName ?? string.Empty;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return string.Empty;
        }
    }

    private string GetProjectFullName(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        try
        {
            return project.FullName ?? string.Empty;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return string.Empty;
        }
    }

    private bool MatchesStartupProject(StartupProjectItem project, HashSet<string> startupProjectNames)
    {
        if (startupProjectNames.Contains(project.UniqueName))
            return true;

        return !string.IsNullOrWhiteSpace(project.FullName) && startupProjectNames.Contains(project.FullName);
    }

    private void UpdateProjectFilter()
    {
        this.projectFilterRegex = null;
        this.IsFilterPatternValid = true;

        if (this.IsFilterEnabled && this.FilterPattern.Length > 0)
        {
            try
            {
                this.projectFilterRegex = new Regex(
                    this.FilterPattern,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(FilterMatchTimeoutMilliseconds));
            }
            catch (ArgumentException)
            {
                this.IsFilterPatternValid = false;
            }
        }

        this.isSynchronizingSelectedProject = true;

        try
        {
            this.FilteredProjects.Refresh();
            this.OnPropertyChanged(nameof(this.SelectedProject));
        }
        finally
        {
            this.isSynchronizingSelectedProject = false;
        }
    }

    private bool IsProjectIncluded(object projectObject)
    {
        if (!this.IsFilterEnabled || this.FilterPattern.Length == 0)
            return true;

        StartupProjectItem? project = projectObject as StartupProjectItem;
        Regex? filterRegex = this.projectFilterRegex;
        if (project is null || filterRegex is null || !this.IsFilterPatternValid)
            return false;

        try
        {
            if (filterRegex.IsMatch(project.Name))
                return true;

            if (filterRegex.IsMatch(project.UniqueName))
                return true;

            return !string.IsNullOrWhiteSpace(project.FullName) && filterRegex.IsMatch(project.FullName);
        }
        catch (RegexMatchTimeoutException exception)
        {
            this.IsFilterPatternValid = false;
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
            return false;
        }
    }

    private void PersistSolutionFilterSettings()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (!this.IsSolutionOpen())
            return;

        this.package.SetSolutionFilterSettings(this.IsFilterEnabled, this.FilterPattern);
    }

    private void ApplySolutionFilterSettings()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        (bool isEnabled, string pattern) filterSettings = this.package.GetSolutionFilterSettings();
        bool didEnabledStateChange = this.isFilterEnabled != filterSettings.isEnabled;
        bool didPatternChange = !StringComparer.Ordinal.Equals(this.filterPattern, filterSettings.pattern);
        if (!didEnabledStateChange && !didPatternChange)
            return;

        this.isFilterEnabled = filterSettings.isEnabled;
        this.filterPattern = filterSettings.pattern;

        if (didEnabledStateChange)
            this.OnPropertyChanged(nameof(this.IsFilterEnabled));

        if (didPatternChange)
            this.OnPropertyChanged(nameof(this.FilterPattern));

        this.UpdateProjectFilter();
    }

    private void AdviseSelectionEvents()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (this.monitorSelection is null)
            return;

        try
        {
            int result = this.monitorSelection.AdviseSelectionEvents(this, out uint cookie);
            if (ErrorHandler.Failed(result))
            {
                ActivityLog.TryLogError(
                    VS2026PinStartupProjectsPackage.LogSource,
                    string.Format(CultureInfo.InvariantCulture, "Could not subscribe to Visual Studio selection events. HRESULT: 0x{0:X8}", unchecked((uint)result)));
                return;
            }

            this.monitorSelectionCookie = cookie;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    private void UnadviseSelectionEvents()
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (this.monitorSelection is null)
            return;

        if (this.monitorSelectionCookie == 0)
            return;

        try
        {
            int result = this.monitorSelection.UnadviseSelectionEvents(this.monitorSelectionCookie);
            if (ErrorHandler.Failed(result))
            {
                ActivityLog.TryLogError(
                    VS2026PinStartupProjectsPackage.LogSource,
                    string.Format(CultureInfo.InvariantCulture, "Could not unsubscribe from Visual Studio selection events. HRESULT: 0x{0:X8}", unchecked((uint)result)));
            }
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
        finally
        {
            this.monitorSelectionCookie = 0;
        }
    }

    private void OnSolutionOpened()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.ApplySolutionFilterSettings();
        this.RefreshProjects();
    }

    private void OnSolutionClosed()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.ApplySolutionFilterSettings();
        this.RefreshProjects();
    }

    private void OnSolutionFilterSettingsChanged(object? sender, EventArgs e)
    {
        _ = this.package.JoinableTaskFactory.RunAsync(async delegate
        {
            await this.package.JoinableTaskFactory.SwitchToMainThreadAsync();

            if (this.isDisposed)
                return;

            this.ApplySolutionFilterSettings();
        });
    }

    private void OnProjectAdded(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.RefreshProjects();
    }

    private void OnProjectRemoved(Project project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.RefreshProjects();
    }

    private void OnProjectRenamed(Project project, string oldName)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.RefreshProjects();
    }

    private void OnStartupSelectionPollingTimerTick(object? sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.SynchronizeStartupProjectSelection();
    }

    private void OnEnterRunMode(dbgEventReason reason)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.RefreshProjects();
        _ = this.package.JoinableTaskFactory.RunAsync(this.ShowToolWindowWithoutActivationAsync);
    }

    private void OnEnterBreakMode(dbgEventReason reason, ref dbgExecutionAction executionAction)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.RefreshProjects();
    }

    private void OnEnterDesignMode(dbgEventReason reason)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.RefreshProjects();
    }

    private async Task ShowToolWindowWithoutActivationAsync()
    {
        // Run after the debugger layout transition triggered by OnEnterRunMode
        await Task.Yield();
        await this.package.JoinableTaskFactory.SwitchToMainThreadAsync();

        if (this.isDisposed)
            return;

        try
        {
            ToolWindowPane? toolWindow = this.package.FindToolWindow(typeof(StartupProjectsToolWindow), 0, false);
            IVsWindowFrame? windowFrame = toolWindow?.Frame as IVsWindowFrame;
            if (windowFrame is null)
                return;

            int result = windowFrame.ShowNoActivate();
            if (ErrorHandler.Failed(result))
            {
                ActivityLog.TryLogError(
                    VS2026PinStartupProjectsPackage.LogSource,
                    string.Format(CultureInfo.InvariantCulture, "Could not keep the Startup Projects window visible. HRESULT: 0x{0:X8}", unchecked((uint)result)));
            }
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    int IVsSelectionEvents.OnSelectionChanged(
        IVsHierarchy oldHierarchy,
        uint oldItemId,
        IVsMultiItemSelect oldMultiItemSelect,
        Microsoft.VisualStudio.Shell.Interop.ISelectionContainer oldSelectionContainer,
        IVsHierarchy newHierarchy,
        uint newItemId,
        IVsMultiItemSelect newMultiItemSelect,
        Microsoft.VisualStudio.Shell.Interop.ISelectionContainer newSelectionContainer)
    {
        return VSConstants.S_OK;
    }

    int IVsSelectionEvents.OnElementValueChanged(uint elementId, object oldValue, object newValue)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (elementId == (uint)VSConstants.VSSELELEMID.SEID_StartupProject)
            this.SynchronizeStartupProjectSelection();

        return VSConstants.S_OK;
    }

    int IVsSelectionEvents.OnCmdUIContextChanged(uint commandUICookie, int isActive)
    {
        return VSConstants.S_OK;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static void AddStartupProjectName(HashSet<string> startupProjectNames, string? startupProjectName)
    {
        if (startupProjectName is null)
            return;

        if (string.IsNullOrWhiteSpace(startupProjectName))
            return;

        startupProjectNames.Add(startupProjectName);
    }

    private static double CalculateLongestProjectNameWidth(List<StartupProjectItem> projects)
    {
        double longestWidth = 0.0;

        for (int projectIndex = 0; projectIndex < projects.Count; projectIndex++)
        {
            StartupProjectItem project = projects[projectIndex];
            FormattedText formattedText = new FormattedText(
                project.Name,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                ProjectNameTypeface,
                ProjectNameFontSize,
                Brushes.Black,
                PixelsPerDip);
            longestWidth = Math.Max(longestWidth, formattedText.WidthIncludingTrailingWhitespace);
        }

        return Math.Ceiling(longestWidth + ProjectNameWidthPadding);
    }
}
