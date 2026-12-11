using Avalonia.Media;

namespace HardwareBenchmark.UI.Styles;

/// <summary>
/// Line icons drawn on a 24 × 24 grid (stroked, round caps) for the navigation and the action buttons. Original
/// drawings made for this application.
/// </summary>
public static class Icons
{
    public static Geometry Dashboard { get; } = Parse("M4 4h7v7H4z M13 4h7v4h-7z M13 10h7v10h-7z M4 13h7v7H4z");
    public static Geometry System { get; } = Parse("M3 4h18v12H3z M8 20h8 M12 16v4");
    public static Geometry Cpu { get; } = Parse("M7 7h10v10H7z M10 10h4v4h-4z M9 3v4 M15 3v4 M9 17v4 M15 17v4 M3 9h4 M3 15h4 M17 9h4 M17 15h4");
    public static Geometry Gpu { get; } = Parse("M2 6h20v11H2z M6 11.5a3 3 0 1 0 6 0a3 3 0 1 0 -6 0 M15 9h4 M15 12h4 M15 15h2 M4 17v3 M8 17v3");
    public static Geometry Memory { get; } = Parse("M3 7h18v9H3z M7 10v3 M11 10v3 M15 10v3 M5 16v3 M9 16v3 M15 16v3 M19 16v3");
    public static Geometry Storage { get; } = Parse("M4 5h16v14H4z M4 13h16 M7 16h2 M15 16h2");
    public static Geometry Stress { get; } = Parse("M13 2L4 14h7l-1 8l9-12h-7z");
    public static Geometry Monitoring { get; } = Parse("M3 12h4l3-8l4 16l3-8h4");
    public static Geometry History { get; } = Parse("M3 12a9 9 0 1 0 2.6-6.4 M3 4v4h4 M12 7v5l3.5 2");
    public static Geometry Comparison { get; } = Parse("M3 20h18 M6 20v-9 M11 20V5 M16 20v-6");
    public static Geometry Settings { get; } = Parse("M4 7h9 M17 7h3 M15 5v4 M4 17h3 M11 17h9 M9 15v4");
    public static Geometry About { get; } = Parse("M3 12a9 9 0 1 0 18 0a9 9 0 1 0 -18 0 M12 11v6 M12 7.5v0.5");
    public static Geometry Menu { get; } = Parse("M4 6h16 M4 12h16 M4 18h16");
    public static Geometry Back { get; } = Parse("M15 5l-7 7l7 7");
    public static Geometry Play { get; } = Parse("M8 5v14l11-7z");
    public static Geometry Stop { get; } = Parse("M7 7h10v10H7z");
    public static Geometry Refresh { get; } = Parse("M20 12a8 8 0 1 1 -2.3-5.7 M20 4v5h-5");
    public static Geometry Export { get; } = Parse("M12 4v11 M7 10l5 5l5-5 M5 20h14");
    public static Geometry Import { get; } = Parse("M12 16V5 M7 10l5-5l5 5 M5 20h14");
    public static Geometry Delete { get; } = Parse("M4 7h16 M9 7V4h6v3 M6 7l1 13h10l1-13 M10 11v6 M14 11v6");
    public static Geometry Folder { get; } = Parse("M3 6h6l2 2h10v11H3z");
    public static Geometry Add { get; } = Parse("M12 5v14 M5 12h14");
    public static Geometry Close { get; } = Parse("M6 6l12 12 M18 6L6 18");
    public static Geometry Open { get; } = Parse("M9 5l7 7l-7 7");
    public static Geometry Warning { get; } = Parse("M12 3l10 18H2z M12 10v4 M12 17v0.5");

    private static Geometry Parse(string data) => StreamGeometry.Parse(data);
}
