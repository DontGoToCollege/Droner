namespace Droner.Core;

/// <summary>Wheel geometry, shared by drawing and hit-testing. Units are device-independent pixels from the center.</summary>
public static class RadialLayout
{
    public static double HubRadius(RadialDef d) => d.Hub == HubStyle.None ? 0 : Math.Max(0, d.HubSize / 2);

    /// <summary>
    /// Outer radius. With AutoSize the wheel grows until each slice is at least SliceWidth wide along its middle
    /// (arc at the mid radius = 2π·mid/n); otherwise it stays at Size and slices get narrower.
    /// </summary>
    public static double Outer(RadialDef d)
    {
        double hub = HubRadius(d);
        double min = Math.Max(d.Size, hub + 40);
        if (!d.AutoSize) return min;
        int n = Math.Max(1, d.Slices.Count);
        double needMid = n * d.SliceWidth / (2 * Math.PI);
        return Math.Max(Math.Max(min, hub + 70), 2 * needMid - hub);
    }

    public static double SliceAngle(RadialDef d) => 360.0 / Math.Max(1, d.Slices.Count);

    /// <summary>Start angle (degrees, 0 = right, clockwise) of slice i. Slice 0 starts at the top, like a clock.</summary>
    public static double Start(RadialDef d, int i) => -90 + i * SliceAngle(d);

    /// <summary>-2 = outside, -1 = hub, otherwise the slice index. anyDistance: past the rim still counts (flick to select).</summary>
    public static int Hit(RadialDef d, double dx, double dy, bool anyDistance)
    {
        double r = Math.Sqrt(dx * dx + dy * dy);
        double hub = Math.Max(HubRadius(d), 14); // a small dead zone even without a hub
        if (r <= hub) return -1;
        if (!anyDistance && r > Outer(d)) return -2;
        if (d.Slices.Count == 0) return -2;
        double a = Math.Atan2(dy, dx) * 180 / Math.PI;
        double rel = ((a + 90) % 360 + 360) % 360;
        return Math.Min(d.Slices.Count - 1, (int)(rel / SliceAngle(d)));
    }
}
