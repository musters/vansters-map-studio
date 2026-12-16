using System;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class MainWindowViewModel(
    IProjectStorage storage,
    IPreviewService preview,
    IExportService export,
    ISettingsStore settings,
    IVideoToolProbe videoTools) : ObservableObject
{
    public Task LoadSettingsAsync() => settings.LoadAsync();
    public string? SettingsWarning => settings.Warning;
    public SettingsViewModel CreateSettingsEditor() => new(settings, videoTools);

    private AdventureProject? _project;
    public AdventureProject? Project { get => _project; private set => SetProperty(ref _project, value); }

    private string? _activityName;
    public string? ActivityName { get => _activityName; private set => SetProperty(ref _activityName, value); }

    public bool CreateProject(NewProjectViewModel draft, Func<bool> confirmDiscard)
    {
        var next = draft.Build();
        if (next == null || (Project != null && !confirmDiscard()))
            return false;
        Project = next;
        ActivityName = NewProjectViewModel.ActivityNames[next.Activity];
        return true;
    }

    public string Title => "Vansters Map Studio";
    public bool CanOpenProjects => storage.CanOpenProjects;
    public bool CanRenderPreview => preview.CanRenderPreview;
    public bool CanExport => export.CanExport;
}
