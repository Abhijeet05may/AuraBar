using AuraBar.Core.Models;

namespace AuraBar.Core.Tests;

public sealed class NotchShapeTests
{
    // The six states of docs/design-v2/DESIGN-V2.md §3.
    public static TheoryData<double, double, double> States => new()
    {
        { 36, 32, 12 }, { 86, 30, 12 }, { 290, 40, 18 }, { 360, 58, 20 }, { 270, 38, 18 }, { 210, 38, 18 },
    };

    [Theory]
    [InlineData(36, 32, 12, 60, 18)]    // idle drop: bottom limited by half the width
    [InlineData(86, 30, 12, 110, 18)]
    [InlineData(290, 40, 18, 326, 22)]  // wide states: bottom radius = height − shoulder
    [InlineData(360, 58, 20, 400, 38)]
    public void Total_width_and_bottom_radius(double w, double h, double s, double total, double radius)
    {
        var size = new NotchSize(w, h, s);

        Assert.Equal(total, size.TotalWidth);
        Assert.Equal(radius, size.BottomRadius);
    }

    [Theory]
    [MemberData(nameof(States))]
    public void Outline_hangs_from_the_edge_and_stays_inside_its_box(double w, double h, double s)
    {
        var size = new NotchSize(w, h, s);
        var outline = NotchShape.Outline(size);

        // Starts along the screen edge, full width.
        Assert.Equal((0d, 0d), outline[0]);
        Assert.Equal((size.TotalWidth, 0d), outline[1]);
        // Closes where it began.
        Assert.Equal(0, outline[^1].X, 6);
        Assert.Equal(0, outline[^1].Y, 6);

        Assert.All(outline, p =>
        {
            Assert.InRange(p.X, -1e-9, size.TotalWidth + 1e-9);
            Assert.InRange(p.Y, -1e-9, h + 1e-9);
        });
        Assert.Equal(h, outline.Max(p => p.Y), 6);
    }

    [Theory]
    [MemberData(nameof(States))]
    public void Outline_is_mirror_symmetric(double w, double h, double s)
    {
        var size = new NotchSize(w, h, s);
        var outline = NotchShape.Outline(size);

        foreach (var (x, y) in outline)
        {
            var mirrored = size.TotalWidth - x;
            Assert.Contains(outline, p => Math.Abs(p.X - mirrored) < 1e-6 && Math.Abs(p.Y - y) < 1e-6);
        }
    }

    [Theory]
    [MemberData(nameof(States))]
    public void Below_the_shoulders_the_body_is_exactly_the_content_width(double w, double h, double s)
    {
        var size = new NotchSize(w, h, s);
        var outline = NotchShape.Outline(size);

        // Just under the shoulders the outline sits on the body's straight sides.
        var atShoulder = outline.Where(p => Math.Abs(p.Y - s) < 1e-6).Select(p => p.X).ToList();
        Assert.Contains(atShoulder, x => Math.Abs(x - s) < 1e-6);
        Assert.Contains(atShoulder, x => Math.Abs(x - (s + w)) < 1e-6);
    }

    [Fact]
    public void Spring_starts_at_rest_ends_settled_and_barely_overshoots()
    {
        Assert.Equal(0, NotchShape.Spring(0));
        Assert.Equal(1, NotchShape.Spring(1));
        Assert.Equal(1, NotchShape.Spring(2));

        var samples = Enumerable.Range(0, 101).Select(i => NotchShape.Spring(i / 100.0)).ToList();
        Assert.InRange(samples.Max(), 1.0, 1.05);
        Assert.True(samples[30] > 0.8, "most of the way there in the first third");
        Assert.InRange(samples[99], 0.99, 1.01); // no visible jump when it lands
    }

    [Fact]
    public void Sizes_interpolate_for_the_morph()
    {
        var idle = new NotchSize(36, 32, 12);
        var media = new NotchSize(290, 40, 18);

        Assert.Equal(idle, NotchSize.Lerp(idle, media, 0));
        Assert.Equal(media, NotchSize.Lerp(idle, media, 1));
        Assert.Equal(new NotchSize(163, 36, 15, 20), NotchSize.Lerp(idle, media, 0.5)); // radii 18 and 22
    }

    [Fact]
    public void Panel_keeps_its_own_corner_radius_until_the_body_is_too_small_for_it()
    {
        // The open panel (DESIGN-V3 §1): shoulders 26, bottom corners 30.
        var panel = new NotchSize(900, 404, 26, 30);
        Assert.Equal(952, panel.TotalWidth);
        Assert.Equal(30, panel.BottomRadius);

        // Half-way to the idle drop the wanted radius still applies; a tiny body limits it.
        var midway = NotchSize.Lerp(new NotchSize(36, 32, 12), panel, 0.5);
        Assert.Equal(24, midway.BottomRadius);
        Assert.Equal(10, new NotchSize(900, 36, 26, 30).BottomRadius);

        var outline = NotchShape.Outline(panel);
        Assert.Equal(404, outline.Max(p => p.Y), 6);
        Assert.All(outline, p => Assert.InRange(p.X, -1e-9, 952 + 1e-9));
    }
}
