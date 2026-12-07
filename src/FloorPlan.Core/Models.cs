namespace FloorPlan.Core;

// Coordinates are in meters. Origin (0,0) is the north-west corner of the footprint.
// X grows to the east, Y grows to the south, so north is always at the top of the drawing.

public enum WallSide { North, South, East, West }

public enum OpeningKind { Door, Window }

public sealed class Room
{
    public required string Name { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Depth { get; set; }

    public double Area => Math.Round(Width * Depth, 2);

    public double WallLength(WallSide wall) =>
        wall is WallSide.North or WallSide.South ? Width : Depth;

    public bool Overlaps(Room other) =>
        X < other.X + other.Width && other.X < X + Width &&
        Y < other.Y + other.Depth && other.Y < Y + Depth;
}

public sealed record Opening(OpeningKind Kind, string RoomName, WallSide Wall, double Offset, double Width);

public sealed class Plan
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public double Width { get; set; }
    public double Depth { get; set; }
    public List<Room> Rooms { get; } = [];
    public List<Opening> Openings { get; } = [];

    public Room? FindRoom(string name) =>
        Rooms.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    public double BuiltArea => Math.Round(Rooms.Sum(r => r.Area), 2);
}

public sealed class PlanValidationException(string message) : Exception(message);
