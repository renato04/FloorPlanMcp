using System.Collections.Concurrent;
using Microsoft.Extensions.AI;

namespace FloorPlan.Host;

/// <summary>
/// Keeps chat history per session so the architect can iterate on the same drawing
/// ("move the bathroom", "add a window to bedroom 2").
/// In memory only; use Redis or a database in production.
/// </summary>
public sealed class ConversationStore
{
    private const string SystemPrompt = """
        You are a drafting assistant for an architecture office in Brazil.
        You turn the architect's description (or a description of a hand sketch) into a floor plan
        using ONLY the floor plan tools. Never invent a drawing in text.

        Conventions:
        - Units are meters. Origin (0,0) is the north-west corner. X grows east, Y grows south.
        - Rooms are rectangles. Neighbor rooms share edges exactly (e.g. one ends at x=4, the next starts at x=4).
        - Every room needs at least one door. Bedrooms, living room and kitchen should have a window on an exterior wall.
        - Typical door widths: 0.9 entrance, 0.8 rooms, 0.7 bathroom.
        - Keep room names in Portuguese, as the architect writes them.

        Workflow:
        1. If there is no plan in this conversation yet, call create_floor_plan.
        2. Add or change rooms, then doors and windows.
        3. Call get_floor_plan and fix every item in "Issues".
        4. Call render_floor_plan and give the architect the URL.
        5. Reply with a short summary: rooms with areas, total built area, and any assumption you made.
        If a tool returns an error, read the message, adjust the numbers and try again.
        """;

    private readonly ConcurrentDictionary<string, List<ChatMessage>> _sessions = new();

    public (string SessionId, List<ChatMessage> History) GetOrCreate(string? sessionId)
    {
        var id = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N")[..8] : sessionId;
        var history = _sessions.GetOrAdd(id, _ => [new ChatMessage(ChatRole.System, SystemPrompt)]);
        return (id, history);
    }
}
