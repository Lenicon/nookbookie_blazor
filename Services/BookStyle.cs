namespace nookbookie.Services;

/// <summary>Gives every book a stable, cozy look (color + size) based on its id.</summary>
public static class BookStyle
{
    public readonly record struct Look(string Bg, string Fg, int Height, int Width);

    private static readonly (string Bg, string Fg)[] Palette =
    {
        ("#b5573f", "#fbf1df"), // terracotta
        ("#d9a645", "#3d2b20"), // mustard
        ("#7f9a7a", "#2f3b2c"), // sage
        ("#5f819a", "#fbf1df"), // dusty blue
        ("#84596b", "#fbf1df"), // plum
        ("#4f6b57", "#fbf1df"), // forest
        ("#cf9372", "#3d2b20"), // clay
        ("#6b4f3a", "#fbf1df"), // cocoa
        ("#d28d92", "#3d2b20"), // rose
        ("#5b8a86", "#fbf1df"), // teal
    };

    public static Look For(Guid id)
    {
        var b = id.ToByteArray();
        var (bg, fg) = Palette[b[0] % Palette.Length];
        var height = 160 + (b[1] % 6) * 10; // 160 - 210
        var width = 46 + (b[2] % 5) * 6;    // 46 - 70
        return new Look(bg, fg, height, width);
    }
}
