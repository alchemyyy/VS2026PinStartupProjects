using System;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace VS2026PinStartupProjects;

/// <summary>
/// Interaction logic for <see cref="StartupProjectsControl"/>.
/// </summary>
public partial class StartupProjectsControl : UserControl, IDisposable
{
    private const byte FallbackBackgroundComponent = 0x28;
    private const double ItemHeightPaddingDefault = 0.0;
    private const double ItemHeightPaddingMinimum = 0.0;
    private const double ItemHeightPaddingMaximum = 32.0;
    private const double ItemHeightPaddingStep = 2.0;
    private static readonly SolidColorBrush FallbackBackgroundBrush = CreateFallbackBackgroundBrush();

    /// <summary>
    /// Identifies the item-height padding dependency property.
    /// </summary>
    public static readonly DependencyProperty ItemHeightPaddingProperty = DependencyProperty.Register(
        nameof(ItemHeightPadding),
        typeof(Thickness),
        typeof(StartupProjectsControl),
        new PropertyMetadata(new Thickness(0.0, ItemHeightPaddingDefault, 0.0, ItemHeightPaddingDefault)));

    private StartupProjectsViewModel? viewModel;
    private bool isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="StartupProjectsControl"/> class.
    /// </summary>
    public StartupProjectsControl()
    {
        this.InitializeComponent();
        this.ApplyFallbackBackgrounds();
        this.ApplyThemeResourceReferences();
    }

    /// <summary>
    /// Gets or sets the extra vertical padding added to each project row.
    /// </summary>
    public Thickness ItemHeightPadding
    {
        get
        {
            return (Thickness)this.GetValue(ItemHeightPaddingProperty);
        }

        set
        {
            this.SetValue(ItemHeightPaddingProperty, value);
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Usage", "VSTHRD010:Invoke single-threaded types on Main thread", Justification = "ToolWindowPane disposes WPF content on the UI thread.")]
    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    [SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "WPF event handlers must be void and exceptions are caught.")]
    private async void StartupProjectsControl_Loaded(object sender, RoutedEventArgs e)
    {
        if (this.viewModel is not null)
            return;

        try
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            VS2026PinStartupProjectsPackage? package = VS2026PinStartupProjectsPackage.Instance;
            if (package is null)
            {
                ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, "Package instance is unavailable.");
                return;
            }

            DTE2? dte = await package.GetServiceAsync(typeof(DTE)) as DTE2;
            if (dte is null)
            {
                ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, "DTE service is unavailable.");
                return;
            }

            IVsMonitorSelection? monitorSelection = await package.GetServiceAsync(typeof(SVsShellMonitorSelection)) as IVsMonitorSelection;
            this.viewModel = new StartupProjectsViewModel(package, dte, monitorSelection);
            this.DataContext = this.viewModel;
            this.viewModel.RefreshProjects();
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    private void StartupProjectsControl_Unloaded(object sender, RoutedEventArgs e)
    {
        // Tool windows can be hidden without being disposed; keep subscriptions alive.
    }

    private void StartupProjectsControl_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            return;

        double direction = e.Delta > 0 ? 1.0 : -1.0;
        double currentPadding = this.ItemHeightPadding.Top;
        double nextPadding = Math.Max(
            ItemHeightPaddingMinimum,
            Math.Min(ItemHeightPaddingMaximum, currentPadding + (direction * ItemHeightPaddingStep)));

        if (Math.Abs(currentPadding - nextPadding) < double.Epsilon)
        {
            e.Handled = true;
            return;
        }

        this.ItemHeightPadding = new Thickness(0.0, nextPadding, 0.0, nextPadding);
        e.Handled = true;
    }

    [SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "WPF event handlers must be void and exceptions are caught.")]
    private async void ProjectsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            StartupProjectItem? startupProjectItem = this.ProjectsListBox.SelectedItem as StartupProjectItem;
            if (startupProjectItem is null)
                return;

            if (this.viewModel is null)
                return;

            if (this.viewModel.IsSynchronizingSelectedProject)
                return;

            await this.viewModel.SetStartupProjectAsync(startupProjectItem);
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    [SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "WPF event handlers must be void and exceptions are caught.")]
    private async void ProjectsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DependencyObject? source = e.OriginalSource as DependencyObject;
            ListBoxItem? listBoxItem = FindParent<ListBoxItem>(source);
            if (listBoxItem is null)
                return;

            StartupProjectItem? startupProjectItem = listBoxItem.DataContext as StartupProjectItem;
            if (startupProjectItem is null)
                return;

            if (this.viewModel is null)
                return;

            await this.viewModel.SetStartupProjectAndStartAsync(startupProjectItem);
            e.Handled = true;
        }
        catch (Exception exception) when (!ExceptionUtility.IsFatal(exception))
        {
            ActivityLog.TryLogError(VS2026PinStartupProjectsPackage.LogSource, exception.ToString());
        }
    }

    private void PathCaretButton_Click(object sender, RoutedEventArgs e)
    {
        Button? button = sender as Button;
        StartupProjectItem? startupProjectItem = button?.DataContext as StartupProjectItem;
        if (startupProjectItem is null)
            return;

        startupProjectItem.TogglePathExpansion();
        e.Handled = true;
    }

    private void ApplyThemeResourceReferences()
    {
        this.SetResourceReference(Control.ForegroundProperty, VsBrushes.CommandBarTextActiveKey);
        this.ProjectsListBox.SetResourceReference(Control.ForegroundProperty, VsBrushes.CommandBarTextActiveKey);
    }

    private void ApplyFallbackBackgrounds()
    {
        this.Background = FallbackBackgroundBrush;
        this.RootGrid.Background = FallbackBackgroundBrush;
        this.StatusBorder.Background = FallbackBackgroundBrush;
        this.ProjectsListBox.Background = FallbackBackgroundBrush;
        this.ProjectsListBox.BorderBrush = FallbackBackgroundBrush;
    }

    private void Dispose(bool disposing)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        if (this.isDisposed)
            return;

        if (disposing)
        {
            this.viewModel?.Dispose();
            this.viewModel = null;
        }

        this.isDisposed = true;
    }

    private static TElement? FindParent<TElement>(DependencyObject? source)
        where TElement : DependencyObject
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            TElement? typedCurrent = current as TElement;
            if (typedCurrent is not null)
                return typedCurrent;

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static SolidColorBrush CreateFallbackBackgroundBrush()
    {
        SolidColorBrush fallbackBackgroundBrush = new SolidColorBrush(Color.FromRgb(
            FallbackBackgroundComponent,
            FallbackBackgroundComponent,
            FallbackBackgroundComponent));
        fallbackBackgroundBrush.Freeze();
        return fallbackBackgroundBrush;
    }
}
