// Windows interface responsibilities for app icon provider.
namespace ConnectionWatcher.App.UI;

/// <summary>
/// Load the application icon for forms and tray notifications.
/// </summary>
internal static class AppIconProvider
{
    private const string ResourceName = "ConnectionWatcher.AppIcon.ico";

    /// <summary>
    /// Load.
    /// </summary>
    public static Icon Load()
    {
        using Stream? stream = typeof(AppIconProvider).Assembly.GetManifestResourceStream(
            ResourceName
        );
        if (stream is not null)
        {
            using Icon embedded = new(stream);
            return (Icon)embedded.Clone();
        }

        return Icon.ExtractAssociatedIcon(Application.ExecutablePath)
            ?? (Icon)SystemIcons.Application.Clone();
    }
}
