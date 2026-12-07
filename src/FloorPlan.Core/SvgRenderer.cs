using System.Globalization;
using System.Net;
using System.Text;

namespace FloorPlan.Core;

/// <summary>
/// Renders a plan as a simple architectural style SVG:
/// walls, door swings, windows, room labels with area, overall dimensions and a scale bar.
/// </summary>
public sealed class SvgRenderer
{
    private const double PxPerMeter = 60;
    private const double Margin = 80;
    private const double ExteriorWall = 7;
    private const double InteriorWall = 4;

    public string Render(Plan plan)
    {
        lock (plan)
        {
            var width = plan.Width * PxPerMeter + Margin * 2;
            var height = plan.Depth * PxPerMeter + Margin * 2 + 40;
            var svg = new StringBuilder();

            svg.AppendLine($"""<svg xmlns="http://www.w3.org/2000/svg" width="{F(width)}" height="{F(height)}" viewBox="0 0 {F(width)} {F(height)}" font-family="Arial, Helvetica, sans-serif">""");
            svg.AppendLine($"""<rect width="100%" height="100%" fill="#ffffff"/>""");
            svg.AppendLine($"""<text x="{F(Margin)}" y="30" font-size="18" font-weight="bold" fill="#222">{Escape(plan.Name)}</text>""");
            svg.AppendLine($"""<text x="{F(Margin)}" y="50" font-size="12" fill="#666">Built area {F(plan.BuiltArea)} m² · Footprint {F(plan.Width)} x {F(plan.Depth)} m</text>""");

            DrawRooms(svg, plan);
            DrawFootprint(svg, plan);
            foreach (var opening in plan.Openings)
                DrawOpening(svg, plan, opening);
            DrawLabels(svg, plan);
            DrawDimensions(svg, plan);
            DrawNorthArrowAndScale(svg, plan, width, height);

            svg.AppendLine("</svg>");
            return svg.ToString();
        }
    }

    private static void DrawRooms(StringBuilder svg, Plan plan)
    {
        foreach (var room in plan.Rooms)
        {
            svg.AppendLine($"""<rect x="{F(Px(room.X))}" y="{F(Py(room.Y))}" width="{F(room.Width * PxPerMeter)}" height="{F(room.Depth * PxPerMeter)}" fill="#f7f4ee" stroke="#222" stroke-width="{F(InteriorWall)}"/>""");
        }
    }

    private static void DrawFootprint(StringBuilder svg, Plan plan)
    {
        svg.AppendLine($"""<rect x="{F(Px(0))}" y="{F(Py(0))}" width="{F(plan.Width * PxPerMeter)}" height="{F(plan.Depth * PxPerMeter)}" fill="none" stroke="#111" stroke-width="{F(ExteriorWall)}"/>""");
    }

    private static void DrawOpening(StringBuilder svg, Plan plan, Opening opening)
    {
        var room = plan.FindRoom(opening.RoomName);
        if (room is null || opening.Offset + opening.Width > room.WallLength(opening.Wall))
            return;

        // Start and end of the gap along the wall, in meters.
        var (x1, y1, x2, y2) = opening.Wall switch
        {
            WallSide.North => (room.X + opening.Offset, room.Y, room.X + opening.Offset + opening.Width, room.Y),
            WallSide.South => (room.X + opening.Offset, room.Y + room.Depth, room.X + opening.Offset + opening.Width, room.Y + room.Depth),
            WallSide.West => (room.X, room.Y + opening.Offset, room.X, room.Y + opening.Offset + opening.Width),
            _ => (room.X + room.Width, room.Y + opening.Offset, room.X + room.Width, room.Y + opening.Offset + opening.Width)
        };

        // Cut the wall with a white line a bit wider than the thickest wall.
        svg.AppendLine($"""<line x1="{F(Px(x1))}" y1="{F(Py(y1))}" x2="{F(Px(x2))}" y2="{F(Py(y2))}" stroke="#ffffff" stroke-width="{F(ExteriorWall + 3)}"/>""");

        if (opening.Kind == OpeningKind.Window)
        {
            DrawWindow(svg, opening.Wall, x1, y1, x2, y2);
            return;
        }

        // Door leaf opens into the room, hinged at the start of the gap.
        var (leafX, leafY) = opening.Wall switch
        {
            WallSide.North => (x1, y1 + opening.Width),
            WallSide.South => (x1, y1 - opening.Width),
            WallSide.West => (x1 + opening.Width, y1),
            _ => (x1 - opening.Width, y1)
        };

        var radius = opening.Width * PxPerMeter;
        var sweep = Cross(x2 - x1, y2 - y1, leafX - x1, leafY - y1) > 0 ? 1 : 0;

        svg.AppendLine($"""<line x1="{F(Px(x1))}" y1="{F(Py(y1))}" x2="{F(Px(leafX))}" y2="{F(Py(leafY))}" stroke="#222" stroke-width="2"/>""");
        svg.AppendLine($"""<path d="M {F(Px(x2))} {F(Py(y2))} A {F(radius)} {F(radius)} 0 0 {sweep} {F(Px(leafX))} {F(Py(leafY))}" fill="none" stroke="#888" stroke-width="1" stroke-dasharray="4 3"/>""");
    }

    private static void DrawWindow(StringBuilder svg, WallSide wall, double x1, double y1, double x2, double y2)
    {
        // Three thin parallel lines, the usual symbol for a window in plan view.
        var horizontal = wall is WallSide.North or WallSide.South;
        foreach (var shift in new[] { -3.0, 0.0, 3.0 })
        {
            var (dx, dy) = horizontal ? (0.0, shift) : (shift, 0.0);
            svg.AppendLine($"""<line x1="{F(Px(x1) + dx)}" y1="{F(Py(y1) + dy)}" x2="{F(Px(x2) + dx)}" y2="{F(Py(y2) + dy)}" stroke="#2b6cb0" stroke-width="1.5"/>""");
        }
    }

    private static void DrawLabels(StringBuilder svg, Plan plan)
    {
        foreach (var room in plan.Rooms)
        {
            var cx = Px(room.X + room.Width / 2);
            var cy = Py(room.Y + room.Depth / 2);
            svg.AppendLine($"""<text x="{F(cx)}" y="{F(cy - 4)}" font-size="13" font-weight="bold" text-anchor="middle" fill="#222">{Escape(room.Name)}</text>""");
            svg.AppendLine($"""<text x="{F(cx)}" y="{F(cy + 12)}" font-size="11" text-anchor="middle" fill="#555">{F(room.Area)} m²</text>""");
            svg.AppendLine($"""<text x="{F(cx)}" y="{F(cy + 26)}" font-size="10" text-anchor="middle" fill="#888">{F(room.Width)} x {F(room.Depth)}</text>""");
        }
    }

    private static void DrawDimensions(StringBuilder svg, Plan plan)
    {
        var top = Py(0) - 30;
        var left = Px(0) - 30;

        // Overall width, above the drawing.
        svg.AppendLine($"""<line x1="{F(Px(0))}" y1="{F(top)}" x2="{F(Px(plan.Width))}" y2="{F(top)}" stroke="#444" stroke-width="1"/>""");
        svg.AppendLine($"""<line x1="{F(Px(0))}" y1="{F(top - 6)}" x2="{F(Px(0))}" y2="{F(top + 6)}" stroke="#444"/>""");
        svg.AppendLine($"""<line x1="{F(Px(plan.Width))}" y1="{F(top - 6)}" x2="{F(Px(plan.Width))}" y2="{F(top + 6)}" stroke="#444"/>""");
        svg.AppendLine($"""<text x="{F(Px(plan.Width / 2))}" y="{F(top - 6)}" font-size="12" text-anchor="middle" fill="#444">{F(plan.Width)} m</text>""");

        // Overall depth, left of the drawing.
        svg.AppendLine($"""<line x1="{F(left)}" y1="{F(Py(0))}" x2="{F(left)}" y2="{F(Py(plan.Depth))}" stroke="#444" stroke-width="1"/>""");
        svg.AppendLine($"""<line x1="{F(left - 6)}" y1="{F(Py(0))}" x2="{F(left + 6)}" y2="{F(Py(0))}" stroke="#444"/>""");
        svg.AppendLine($"""<line x1="{F(left - 6)}" y1="{F(Py(plan.Depth))}" x2="{F(left + 6)}" y2="{F(Py(plan.Depth))}" stroke="#444"/>""");
        var midY = Py(plan.Depth / 2);
        svg.AppendLine($"""<text x="{F(left - 8)}" y="{F(midY)}" font-size="12" text-anchor="middle" fill="#444" transform="rotate(-90 {F(left - 8)} {F(midY)})">{F(plan.Depth)} m</text>""");
    }

    private static void DrawNorthArrowAndScale(StringBuilder svg, Plan plan, double width, double height)
    {
        var nx = width - Margin / 2;
        var ny = Margin - 10;
        svg.AppendLine($"""<polygon points="{F(nx)},{F(ny - 18)} {F(nx - 8)},{F(ny + 6)} {F(nx)},{F(ny)} {F(nx + 8)},{F(ny + 6)}" fill="#222"/>""");
        svg.AppendLine($"""<text x="{F(nx)}" y="{F(ny + 22)}" font-size="12" text-anchor="middle" fill="#222">N</text>""");

        var sx = Px(0);
        var sy = height - 30;
        for (var i = 0; i < 5; i++)
        {
            var fill = i % 2 == 0 ? "#222" : "#fff";
            svg.AppendLine($"""<rect x="{F(sx + i * PxPerMeter)}" y="{F(sy)}" width="{F(PxPerMeter)}" height="6" fill="{fill}" stroke="#222" stroke-width="1"/>""");
        }
        svg.AppendLine($"""<text x="{F(sx)}" y="{F(sy - 4)}" font-size="10" fill="#444">0</text>""");
        svg.AppendLine($"""<text x="{F(sx + 5 * PxPerMeter)}" y="{F(sy - 4)}" font-size="10" text-anchor="middle" fill="#444">5 m</text>""");
    }

    private static double Px(double meters) => Margin + meters * PxPerMeter;
    private static double Py(double meters) => Margin + 20 + meters * PxPerMeter;

    // In SVG the Y axis points down, so a positive cross product means clockwise on screen.
    private static double Cross(double ax, double ay, double bx, double by) => ax * by - ay * bx;

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Escape(string text) => WebUtility.HtmlEncode(text);
}
