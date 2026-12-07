using System.ClientModel;
using FloorPlan.Host;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using OpenAI;

var builder = WebApplication.CreateBuilder(args);

// 1. MCP client: connect to the floor plan server and discover its tools.
var mcpEndpoint = builder.Configuration["McpServer:Endpoint"] ?? "http://localhost:5100/mcp";

var mcpClient = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri(mcpEndpoint),
    Name = "floorplan-server"
}));

var tools = await mcpClient.ListToolsAsync();

builder.Services.AddSingleton(mcpClient);
builder.Services.AddSingleton<IReadOnlyList<McpClientTool>>(tools.ToList());
builder.Services.AddSingleton<ConversationStore>();

// 2. LLM: Azure OpenAI / Foundry through the v1 OpenAI compatible endpoint.
//    UseFunctionInvocation runs the tool loop: model asks for a tool, we call MCP, send the result back.
var ai = builder.Configuration.GetSection("AzureOpenAI");
var openAi = new OpenAIClient(
    new ApiKeyCredential(ai["ApiKey"] ?? throw new InvalidOperationException("AzureOpenAI:ApiKey is missing.")),
    new OpenAIClientOptions { Endpoint = new Uri(ai["Endpoint"] ?? throw new InvalidOperationException("AzureOpenAI:Endpoint is missing.")) });

builder.Services
    .AddChatClient(openAi.GetChatClient(ai["Deployment"] ?? "gpt-4.1").AsIChatClient())
    .UseFunctionInvocation();

var app = builder.Build();

app.Logger.LogInformation("Connected to MCP server at {Endpoint}. Tools: {Tools}",
    mcpEndpoint, string.Join(", ", tools.Select(t => t.Name)));

// 3. The architect talks to this endpoint. Same sessionId = same drawing conversation.
app.MapPost("/api/design", async (
    DesignRequest request,
    IChatClient chat,
    IReadOnlyList<McpClientTool> mcpTools,
    ConversationStore conversations,
    CancellationToken ct) =>
{
    var (sessionId, history) = conversations.GetOrCreate(request.SessionId);

    history.Add(new ChatMessage(ChatRole.User, request.Prompt));

    var response = await chat.GetResponseAsync(history, new ChatOptions { Tools = [.. mcpTools] }, ct);

    history.AddMessages(response);

    return Results.Ok(new DesignResponse(sessionId, response.Text));
});

app.MapGet("/api/tools", (IReadOnlyList<McpClientTool> mcpTools) =>
    mcpTools.Select(t => new { t.Name, t.Description }));

app.Run();

public sealed record DesignRequest(string Prompt, string? SessionId);

public sealed record DesignResponse(string SessionId, string Answer);
