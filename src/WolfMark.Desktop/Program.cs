using Avalonia;
using WolfMark.App.Infrastructure;
using WolfMark.Desktop.Infrastructure;

namespace WolfMark.Desktop;

/// <summary>Entry point: one instance per data folder (a later start hands over its file), then the Avalonia desktop lifetime.</summary>
internal static class Program
{
    internal static SingleInstance? Instance { get; private set; }

    /// <summary>Set by the settings (new notes folder, language): the app starts again after it closed.</summary>
    internal static bool RestartRequested { get; set; }

    [STAThread]
    public static int Main(string[] args)
    {
        var options = LaunchOptions.Current;
        var request = options.OpenFile ?? options.Link?.ToString() ?? options.InvalidLink;
        Instance = SingleInstance.TryAcquire(InstanceIdentity.DataDirectory(options), request);
        if (Instance is null)
        {
            return 0; // the running instance opens the file or the link, or its window comes forward
        }

        Strings.Source = DesktopStrings.Get;
        // The fonts of the PDF export are resources of this app (the Windows app has them as files beside it).
        WolfMark.App.Export.PdfFonts.Source = file => Avalonia.Platform.AssetLoader.Open(new Uri("avares://WolfMark.Desktop/Assets/Fonts/" + file));
        try
        {
            var builder = AppBuilder.Configure<App>().UsePlatformDetect();
            if (Infrastructure.DefaultFont.Replacement() is { } family)
            {
                // The system's default font cannot be used (see DefaultFont): without this the app would not start.
                builder = builder.With(new Avalonia.Media.FontManagerOptions { DefaultFamilyName = family });
            }

            return builder.StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance.Dispose(); // the new process must find the lock free
            if (RestartRequested && Environment.ProcessPath is { } exe)
            {
                System.Diagnostics.Process.Start(exe, args);
            }
        }
    }
}
