namespace AuraBar.Core.Models;

/// <summary>
/// Size of the shell's one shape (docs/design-v3/DESIGN-V3.md §1): the dewdrop notch in one of
/// its states, or the panel the notch grows into. Both hang from the top screen edge.
/// </summary>
/// <param name="Width">Width of the body — the content area, without the shoulders.</param>
/// <param name="Height">Height from the screen edge to the bottom.</param>
/// <param name="Shoulder">Radius of the concave shoulders that flare into the screen edge.</param>
/// <param name="Radius">Wanted radius of the bottom corners (see <see cref="BottomRadius"/>).</param>
public readonly record struct NotchSize(double Width, double Height, double Shoulder, double Radius)
{
    /// <summary>A drop: its bottom is as round as the body allows.</summary>
    public NotchSize(double width, double height, double shoulder)
        : this(width, height, shoulder, Math.Max(0, Math.Min(width / 2, height - shoulder)))
    {
    }

    /// <summary>Width at the screen edge: the body plus both shoulders.</summary>
    public double TotalWidth => Width + 2 * Shoulder;

    /// <summary>Radius of the bottom corners actually drawn: the wanted one, limited to what fits the body.</summary>
    public double BottomRadius => Math.Max(0, Math.Min(Radius, Math.Min(Width / 2, Height - Shoulder)));

    /// <summary>The size <paramref name="t"/> of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static NotchSize Lerp(NotchSize from, NotchSize to, double t) => new(
        from.Width + (to.Width - from.Width) * t,
        from.Height + (to.Height - from.Height) * t,
        from.Shoulder + (to.Shoulder - from.Shoulder) * t,
        from.Radius + (to.Radius - from.Radius) * t);
}

/// <summary>Geometry of the dewdrop notch, shared by the drawing code and the click region.</summary>
public static class NotchShape
{
    /// <summary>
    /// The outline as a closed polygon, clockwise from the top-left corner, in the notch's own
    /// coordinates (0,0 = where the left shoulder meets the screen edge). Curves are approximated
    /// with <paramref name="curveSteps"/> segments each.
    /// </summary>
    public static IReadOnlyList<(double X, double Y)> Outline(NotchSize size, int curveSteps = 8)
    {
        var (w, h, s) = (size.Width, size.Height, size.Shoulder);
        var total = size.TotalWidth;
        var r = size.BottomRadius;
        var points = new List<(double, double)>(4 * curveSteps + 8) { (0, 0), (total, 0) };

        // Right shoulder: a quadratic curve from the screen edge down into the body's side.
        Quadratic(points, (total, 0), (total - s, 0), (total - s, s), curveSteps);
        points.Add((total - s, h - r));
        Arc(points, total - s - r, h - r, r, 0, curveSteps);     // bottom-right corner
        points.Add((s + r, h));
        Arc(points, s + r, h - r, r, Math.PI / 2, curveSteps);   // bottom-left corner
        points.Add((s, s));
        Quadratic(points, (s, s), (s, 0), (0, 0), curveSteps);   // left shoulder
        return points;
    }

    /// <summary>
    /// Progress curve of the morph between two sizes: a quick, lightly damped spring that
    /// overshoots by about 2% and has settled by <paramref name="t"/> = 1.
    /// </summary>
    /// <param name="t">Elapsed share of the morph, 0 to 1.</param>
    public static double Spring(double t) => t switch
    {
        <= 0 => 0,
        >= 1 => 1,
        _ => 1 - Math.Exp(-7 * t) * Math.Cos(4.5 * t),
    };

    private static void Quadratic(List<(double, double)> points, (double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2, int steps)
    {
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)steps;
            var u = 1 - t;
            points.Add((u * u * p0.X + 2 * u * t * p1.X + t * t * p2.X, u * u * p0.Y + 2 * u * t * p1.Y + t * t * p2.Y));
        }
    }

    // A quarter circle starting at angle `start` (0 = pointing right), sweeping towards "down then left".
    private static void Arc(List<(double, double)> points, double cx, double cy, double r, double start, int steps)
    {
        for (var i = 1; i <= steps; i++)
        {
            var angle = start + Math.PI / 2 * i / steps;
            points.Add((cx + r * Math.Cos(angle), cy + r * Math.Sin(angle)));
        }
    }
}
