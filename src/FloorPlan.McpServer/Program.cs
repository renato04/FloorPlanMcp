using FloorPlan.Core;
using FloorPlan.McpServer.Tools;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<PlanService>();
builder.Services.AddSingleton<SvgRenderer>();

// Plans live in a singleton, so the default stateless HTTP transport is fine here.
builder.Services
    .AddMcpServer()
    .WithHttpTransport()
    .WithTools<FloorPlanTools>();

var app = builder.Build();

// Any MCP host (our .NET host, Claude, VS Code, Cursor) connects here.
app.MapMcp("/mcp");

// Plain HTTP endpoint so the architect can open the drawing in a browser.
app.MapGet("/plans/{id}.svg", (string id, PlanService plans, SvgRenderer renderer) =>
{
    try
    {
        return Results.Content(renderer.Render(plans.Get(id)), "image/svg+xml");
    }
    catch (PlanValidationException)
    {
        return Results.NotFound();
    }
});

app.Run();
