namespace LiangYiLiang.Core;

public static class CapacityRules
{
    /// <summary>How many cards fit across the line. Mirrors the original clamp of 3–12.</summary>
    public static int VisibleCount(double lineWidthDip, double spacingDip)
    {
        if (!double.IsFinite(lineWidthDip) || lineWidthDip <= 0)
        {
            return 8;
        }

        var usable = lineWidthDip - 200;
        var fits = (int)Math.Floor(usable / Math.Max(1, spacingDip));
        return Math.Clamp(fits, 3, 12);
    }

    public static int ItemLimit(int visibleCount, int keepOnLine)
    {
        var visible = Math.Clamp(visibleCount, 1, 12);
        return Math.Max(visible, keepOnLine is 25 or 50 or 100 ? keepOnLine : visible);
    }
}
