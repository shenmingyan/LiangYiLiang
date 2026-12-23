using LiangYiLiang.Core;

namespace LiangYiLiang.App.Views;

internal sealed record LineMetrics(double Scale, double CardWidth, double PhotoMaxHeight, double Spacing,
    double PanelHeight, int ThumbMaxPixel)
{
    public static LineMetrics ForSize(string? size)
    {
        var scale = size switch
        {
            "small" => 0.8,
            "large" => 1.35,
            _ => 1.0,
        };
        var photoMaxHeight = System.Math.Round(104 * scale);
        var cardWidth = System.Math.Round(150 * scale);
        return new LineMetrics(scale, cardWidth, photoMaxHeight, cardWidth + 24, photoMaxHeight + 144,
            System.Math.Max(160, (int)System.Math.Round(320 * scale)));
    }
}
