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

    public string Title => "Vansters Map Studio";
    public bool CanOpenProjects => storage.CanOpenProjects;
    public bool CanRenderPreview => preview.CanRenderPreview;
    public bool CanExport => export.CanExport;
}
