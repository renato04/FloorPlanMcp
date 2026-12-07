using System.Collections.Concurrent;

namespace FloorPlan.Core;

/// <summary>
/// In-memory plan storage plus all editing rules.
/// Swap the dictionary for a database when this leaves the demo stage.
/// </summary>
public sealed class PlanService
{
    private const double MinRoomSide = 0.8;
    private readonly ConcurrentDictionary<string, Plan> _plans = new();

    public Plan Create(string name, double width, double depth)
    {
        if (width <= 0 || depth <= 0)
            throw new PlanValidationException("Plan width and depth must be greater than zero.");

        var plan = new Plan { Id = Guid.NewGuid().ToString("N")[..8], Name = name, Width = width, Depth = depth };
        _plans[plan.Id] = plan;
        return plan;
    }

    public Plan Get(string planId) =>
        _plans.TryGetValue(planId, out var plan)
            ? plan
            : throw new PlanValidationException($"Plan '{planId}' was not found. Create one with create_floor_plan first.");

    public IReadOnlyCollection<Plan> List() => _plans.Values.ToList();

    public Room AddRoom(string planId, string name, double x, double y, double width, double depth)
    {
        var plan = Get(planId);
        lock (plan)
        {
            if (plan.FindRoom(name) is not null)
                throw new PlanValidationException($"Room '{name}' already exists. Use update_room to change it.");

            var room = new Room { Name = name, X = x, Y = y, Width = width, Depth = depth };
            EnsureRoomFits(plan, room, ignore: null);
            plan.Rooms.Add(room);
            return room;
        }
    }

    public Room UpdateRoom(string planId, string name, double? x, double? y, double? width, double? depth, string? newName)
    {
        var plan = Get(planId);
        lock (plan)
        {
            var current = plan.FindRoom(name)
                ?? throw new PlanValidationException($"Room '{name}' was not found.");

            // Validate a copy first so a bad edit never leaves the plan half updated.
            var candidate = new Room
            {
                Name = newName ?? current.Name,
                X = x ?? current.X,
                Y = y ?? current.Y,
                Width = width ?? current.Width,
                Depth = depth ?? current.Depth
            };
            EnsureRoomFits(plan, candidate, ignore: current);

            if (newName is not null && !newName.Equals(current.Name, StringComparison.OrdinalIgnoreCase))
            {
                if (plan.FindRoom(newName) is not null)
                    throw new PlanValidationException($"Room '{newName}' already exists.");

                for (var i = 0; i < plan.Openings.Count; i++)
                {
                    if (plan.Openings[i].RoomName.Equals(current.Name, StringComparison.OrdinalIgnoreCase))
                        plan.Openings[i] = plan.Openings[i] with { RoomName = newName };
                }
            }

            current.Name = candidate.Name;
            current.X = candidate.X;
            current.Y = candidate.Y;
            current.Width = candidate.Width;
            current.Depth = candidate.Depth;

            // Openings that no longer fit after a resize are dropped and reported by Validate.
            return current;
        }
    }

    public void RemoveRoom(string planId, string name)
    {
        var plan = Get(planId);
        lock (plan)
        {
            var room = plan.FindRoom(name)
                ?? throw new PlanValidationException($"Room '{name}' was not found.");

            plan.Rooms.Remove(room);
            plan.Openings.RemoveAll(o => o.RoomName.Equals(room.Name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public Opening AddOpening(string planId, OpeningKind kind, string roomName, WallSide wall, double offset, double width)
    {
        var plan = Get(planId);
        lock (plan)
        {
            var room = plan.FindRoom(roomName)
                ?? throw new PlanValidationException($"Room '{roomName}' was not found.");

            if (width <= 0)
                throw new PlanValidationException("Opening width must be greater than zero.");

            var wallLength = room.WallLength(wall);
            if (offset < 0 || offset + width > wallLength)
                throw new PlanValidationException(
                    $"{kind} does not fit: the {wall} wall of '{room.Name}' is {wallLength:0.##} m long, " +
                    $"offset {offset:0.##} + width {width:0.##} = {offset + width:0.##} m.");

            var opening = new Opening(kind, room.Name, wall, offset, width);
            plan.Openings.Add(opening);
            return opening;
        }
    }

    /// <summary>Returns human readable issues. An empty list means the plan is consistent.</summary>
    public IReadOnlyList<string> Validate(Plan plan)
    {
        var issues = new List<string>();

        lock (plan)
        {
            for (var i = 0; i < plan.Rooms.Count; i++)
            for (var j = i + 1; j < plan.Rooms.Count; j++)
            {
                if (plan.Rooms[i].Overlaps(plan.Rooms[j]))
                    issues.Add($"'{plan.Rooms[i].Name}' overlaps '{plan.Rooms[j].Name}'.");
            }

            foreach (var opening in plan.Openings)
            {
                var room = plan.FindRoom(opening.RoomName);
                if (room is null)
                    issues.Add($"{opening.Kind} references missing room '{opening.RoomName}'.");
                else if (opening.Offset + opening.Width > room.WallLength(opening.Wall))
                    issues.Add($"{opening.Kind} on the {opening.Wall} wall of '{room.Name}' no longer fits after a resize.");
            }

            foreach (var room in plan.Rooms.Where(r => !plan.Openings.Any(o =>
                         o.Kind == OpeningKind.Door && o.RoomName.Equals(r.Name, StringComparison.OrdinalIgnoreCase))))
            {
                issues.Add($"'{room.Name}' has no door.");
            }
        }

        return issues;
    }

    private static void EnsureRoomFits(Plan plan, Room room, Room? ignore)
    {
        if (room.Width < MinRoomSide || room.Depth < MinRoomSide)
            throw new PlanValidationException($"'{room.Name}' is too small. Each side must be at least {MinRoomSide} m.");

        if (room.X < 0 || room.Y < 0 || room.X + room.Width > plan.Width || room.Y + room.Depth > plan.Depth)
            throw new PlanValidationException(
                $"'{room.Name}' goes outside the footprint ({plan.Width:0.##} x {plan.Depth:0.##} m). " +
                $"Room spans X {room.X:0.##} to {room.X + room.Width:0.##}, Y {room.Y:0.##} to {room.Y + room.Depth:0.##}.");

        var clash = plan.Rooms.FirstOrDefault(r => !ReferenceEquals(r, ignore) && r.Overlaps(room));
        if (clash is not null)
            throw new PlanValidationException(
                $"'{room.Name}' overlaps '{clash.Name}' (X {clash.X:0.##}..{clash.X + clash.Width:0.##}, " +
                $"Y {clash.Y:0.##}..{clash.Y + clash.Depth:0.##}). Rooms may share walls but not area.");
    }
}
