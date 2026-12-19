using Avalonia.Controls;
using Avalonia.Platform.Storage;
using WolfMark.App.Infrastructure;

namespace WolfMark.Desktop.Views;

/// <summary>Where an exported PDF goes (M9-06), as src/WolfMark.App/Views/ExportDialog.cs: the system's save dialog.</summary>
internal static class ExportDialog
{
    /// <summary>The picked file's path; null when the dialog was cancelled or the place is no local file.</summary>
    public static async Task<string?> PickPdfAsync(Control owner, string suggestedName)
    {
        if (TopLevel.GetTopLevel(owner) is not { } top)
        {
            return null;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            DefaultExtension = "pdf",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(Strings.Get(R.Export_FileType)) { Patterns = ["*.pdf"], MimeTypes = ["application/pdf"] }],
        });
        return file?.TryGetLocalPath();
    }
}
