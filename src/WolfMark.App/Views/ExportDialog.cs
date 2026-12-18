using Microsoft.UI.Xaml;
using WolfMark.App.Infrastructure;

namespace WolfMark.App.Views;

/// <summary>Where an exported PDF goes (M9-06): the system's save dialog over the app's window.</summary>
internal static class ExportDialog
{
    /// <summary>The picked file's path; null when the dialog was cancelled.</summary>
    public static async Task<string?> PickPdfAsync(XamlRoot root, string suggestedName)
    {
        var picker = new Microsoft.Windows.Storage.Pickers.FileSavePicker(root.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedFileName = suggestedName,
            DefaultFileExtension = ".pdf",
        };
        picker.FileTypeChoices.Add(Strings.Get(R.Export_FileType), [".pdf"]);
        var picked = await picker.PickSaveFileAsync();
        return string.IsNullOrEmpty(picked?.Path) ? null : picked.Path;
    }
}
