using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.App.Services;

namespace Workbench.App.ViewModels;

/// <summary>A top-level page of the main window. Each page's view is chosen by a compiled DataTemplate.</summary>
internal abstract class PageViewModel(AppPage page, string title, string emptyText) : ObservableObject
{
    public AppPage Page { get; } = page;

    /// <summary>The name in the navigation list and the page heading.</summary>
    public string Title { get; } = title;

    /// <summary>What the page says while it has nothing to show.</summary>
    public string EmptyText { get; } = emptyText;
}
