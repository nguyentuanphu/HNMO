namespace HNMO.Tray;

/// <summary>The HNMO logo of the window, the tray icon and the program file (owner 22 Dec 2026, i376).</summary>
internal static class HnmoLogo
{
    /// <summary>Gets the logo as a picture (shared, never disposed).</summary>
    public static Image Picture { get; } = Read("HNMO.Tray.HNMOIcon.png", stream =>
    {
        // A copy: a bitmap read from a stream needs that stream for as long as it lives.
        using var read = Image.FromStream(stream);
        return new Bitmap(read);
    });

    /// <summary>Gets the icon of the window (shared, never disposed).</summary>
    public static Icon WindowIcon { get; } = Read("HNMO.Tray.HNMO.ico", stream => new Icon(stream));

    private static T Read<T>(string name, Func<Stream, T> read)
    {
        using var stream = typeof(HnmoLogo).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The program has no resource {name}.");
        return read(stream);
    }
}
