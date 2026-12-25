using Microsoft.Windows.Storage.Pickers;

namespace WinFontStudio.App.Helpers;

public static class PickerHelper
{
    public static async Task<string?> PickSingleFileAsync(params string[] fileTypes)
    {
        var window = App.MainWindowInstance;
        if (window == null) return null;

        var picker = new FileOpenPicker(window.AppWindow.Id)
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.Downloads
        };
        foreach (string ext in fileTypes)
        {
            picker.FileTypeFilter.Add(ext);
        }

        var result = await picker.PickSingleFileAsync();
        return result?.Path;
    }

    public static async Task<string?> PickFolderAsync()
    {
        var window = App.MainWindowInstance;
        if (window == null) return null;

        var picker = new FolderPicker(window.AppWindow.Id)
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.Desktop
        };

        var result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }

    public static async Task<string?> PickSaveZipAsync(string suggestedFileName)
    {
        var window = App.MainWindowInstance;
        if (window == null) return null;

        var picker = new FileSavePicker(window.AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.Desktop,
            SuggestedFileName = suggestedFileName
        };
        picker.FileTypeChoices.Add("ZIP 备份归档", new List<string> { ".zip" });

        var result = await picker.PickSaveFileAsync();
        return result?.Path;
    }
}
