using System.ComponentModel;
using System.Text.Json;
using FloorPlan.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace FloorPlan.McpServer.Tools;

/// <summary>
/// Tools the LLM can call to draft a floor plan.
/// Descriptions matter a lot here: they are the only "documentation" the model sees.
/// </summary>
[McpServerToolType]
public sealed class FloorPlanTools(PlanService plans, SvgRenderer renderer, IConfiguration configuration)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private string BaseUrl => configuration["PublicBaseUrl"] ?? "http://localhost:5100";

    [McpServerTool(Name = "create_floor_plan")]
    [Description("Creates an empty floor plan for a building footprint. Returns the planId used by every other tool. " +
                 "Coordinates are in meters, origin (0,0) is the north-west corner, X grows east, Y grows south.")]
    public string CreateFloorPlan(
        [Description("Project name, e.g. 'Casa Silva, térreo'.")] string name,
        [Description("Footprint width in meters (west to east).")] double width,
        [Description("Footprint depth in meters (north to south).")] double depth)
    {
        return Run(() =>
        {
            var plan = plans.Create(name, width, depth);
            return $"Created plan '{plan.Name}' with planId={plan.Id}, footprint {width} x {depth} m.";
        });
    }

    [McpServerTool(Name = "add_room")]
    [Description("Adds a rectangular room. Rooms may share walls (touching edges) but must not overlap. " +
                 "Example: a 4 x 3 m room in the north-west corner is x=0, y=0, width=4, depth=3.")]
    public string AddRoom(
        [Description("Plan id returned by create_floor_plan.")] string planId,
        [Description("Unique room name, e.g. 'Quarto 1', 'Cozinha'.")] string name,
        [Description("X of the room's north-west corner, in meters.")] double x,
        [Description("Y of the room's north-west corner, in meters.")] double y,
        [Description("Room width in meters (west to east).")] double width,
        [Description("Room depth in meters (north to south).")] double depth)
    {
        return Run(() =>
        {
            var room = plans.AddRoom(planId, name, x, y, width, depth);
            return $"Added '{room.Name}' ({room.Width} x {room.Depth} m, {room.Area} m²) at ({room.X}, {room.Y}).";
        });
    }

    [McpServerTool(Name = "update_room")]
    [Description("Moves, resizes or renames an existing room. Only send the values that change. " +
                 "Use this when the architect asks things like 'make the kitchen 1 m wider' or 'remove the wall between X and Y' " +
                 "(remove one room and enlarge the other).")]
    public string UpdateRoom(
        [Description("Plan id.")] string planId,
        [Description("Current room name.")] string name,
        [Description("New X in meters, or null to keep.")] double? x = null,
        [Description("New Y in meters, or null to keep.")] double? y = null,
        [Description("New width in meters, or null to keep.")] double? width = null,
        [Description("New depth in meters, or null to keep.")] double? depth = null,
        [Description("New name, or null to keep.")] string? newName = null)
    {
        return Run(() =>
        {
            var room = plans.UpdateRoom(planId, name, x, y, width, depth, newName);
            return $"Updated '{room.Name}': {room.Width} x {room.Depth} m at ({room.X}, {room.Y}), {room.Area} m².";
        });
    }

    [McpServerTool(Name = "remove_room")]
    [Description("Removes a room and all its doors and windows.")]
    public string RemoveRoom(
        [Description("Plan id.")] string planId,
        [Description("Room name.")] string name)
    {
        return Run(() =>
        {
            plans.RemoveRoom(planId, name);
            return $"Removed '{name}'.";
        });
    }

    [McpServerTool(Name = "add_door")]
    [Description("Adds a door on one wall of a room. The door swings into that room. " +
                 "Offset is measured from the west end (North/South walls) or the north end (East/West walls). " +
                 "Typical widths: 0.7 bathroom, 0.8 bedroom, 0.9 main entrance.")]
    public string AddDoor(
        [Description("Plan id.")] string planId,
        [Description("Room the door belongs to.")] string roomName,
        [Description("Wall: North, South, East or West.")] string wall,
        [Description("Distance in meters from the start of the wall to the door.")] double offset,
        [Description("Door width in meters.")] double width = 0.8)
    {
        return Run(() => AddOpening(OpeningKind.Door, planId, roomName, wall, offset, width));
    }

    [McpServerTool(Name = "add_window")]
    [Description("Adds a window on one wall of a room. Same offset rules as add_door. " +
                 "Windows should normally be on exterior walls.")]
    public string AddWindow(
        [Description("Plan id.")] string planId,
        [Description("Room the window belongs to.")] string roomName,
        [Description("Wall: North, South, East or West.")] string wall,
        [Description("Distance in meters from the start of the wall to the window.")] double offset,
        [Description("Window width in meters.")] double width = 1.2)
    {
        return Run(() => AddOpening(OpeningKind.Window, planId, roomName, wall, offset, width));
    }

    [McpServerTool(Name = "get_floor_plan", ReadOnly = true)]
    [Description("Returns the full plan as JSON plus a list of issues (overlaps, rooms without doors, openings that no longer fit). " +
                 "Call it after a batch of changes and fix every issue before rendering.")]
    public string GetFloorPlan([Description("Plan id.")] string planId)
    {
        return Run(() =>
        {
            var plan = plans.Get(planId);
            var issues = plans.Validate(plan);

            return JsonSerializer.Serialize(new
            {
                plan.Id,
                plan.Name,
                plan.Width,
                plan.Depth,
                plan.BuiltArea,
                Rooms = plan.Rooms.Select(r => new { r.Name, r.X, r.Y, r.Width, r.Depth, r.Area }),
                Openings = plan.Openings.Select(o => new { Kind = o.Kind.ToString(), o.RoomName, Wall = o.Wall.ToString(), o.Offset, o.Width }),
                Issues = issues
            }, Json);
        });
    }

    [McpServerTool(Name = "render_floor_plan", ReadOnly = true)]
    [Description("Renders the plan as SVG and returns a URL the architect can open in the browser.")]
    public string RenderFloorPlan(
        [Description("Plan id.")] string planId,
        [Description("Also return the raw SVG markup. Leave false unless the client needs the file content.")] bool includeSvg = false)
    {
        return Run(() =>
        {
            var plan = plans.Get(planId);
            var url = $"{BaseUrl}/plans/{plan.Id}.svg";
            return includeSvg ? $"{url}\n\n{renderer.Render(plan)}" : $"Drawing ready: {url}";
        });
    }

    private string AddOpening(OpeningKind kind, string planId, string roomName, string wall, double offset, double width)
    {
        if (!Enum.TryParse<WallSide>(wall, ignoreCase: true, out var side))
            throw new PlanValidationException($"Invalid wall '{wall}'. Use North, South, East or West.");

        var opening = plans.AddOpening(planId, kind, roomName, side, offset, width);
        return $"Added {opening.Kind.ToString().ToLowerInvariant()} ({opening.Width} m) on the {opening.Wall} wall of '{opening.RoomName}'.";
    }

    // McpException messages go back to the model as a tool error, so it can read the reason and retry.
    private static string Run(Func<string> action)
    {
        try
        {
            return action();
        }
        catch (PlanValidationException ex)
        {
            throw new McpException(ex.Message);
        }
    }
}
