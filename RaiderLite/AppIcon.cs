namespace RaiderLite;

/// <summary>
/// RaiderLite's own icon: an ECU chip whose die is a small calibration map, coloured like the
/// table cells. The same RaiderLite.ico is the executable's icon (ApplicationIcon) and an
/// embedded resource, so windows get every size it holds, not just the 32px one Windows would
/// extract from the executable. The SVG sources are in Icon\.
/// </summary>
public static class AppIcon
{
    private static readonly Lazy<Icon> _icon = new(Load);

    public static Icon Value => _icon.Value;

    private static Icon Load()
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("RaiderLite.ico");
        return stream is null ? SystemIcons.Application : new Icon(stream);
    }
}
