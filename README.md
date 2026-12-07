# FloorPlan MCP (.NET 10)

A small end to end example of the Model Context Protocol in .NET, applied to architecture:
the architect describes a house (or a hand sketch) in plain Portuguese, the LLM calls C# tools
over MCP, and the result is a dimensioned floor plan in SVG.

![Sample plan](docs/sample.png)

## Architecture

```mermaid
flowchart LR
    Architect["Architect"]

    subgraph Host["FloorPlan.Host (:5200)"]
        API["REST API<br/>POST /api/design"]
        Orchestrator["LLM orchestration<br/>IChatClient + function invocation"]
        McpClient["MCP client<br/>ModelContextProtocol.Core"]
        Store["ConversationStore<br/>in memory"]
    end

    LLM["Azure OpenAI / Foundry<br/>chat model with tool calling"]

    subgraph McpServer["FloorPlan.McpServer (:5100)"]
        Mcp["MCP endpoint /mcp"]
        Tools["FloorPlanTools<br/>[McpServerTool]"]
        Plans["SVG endpoint<br/>GET /plans/{id}.svg"]
    end

    subgraph Core["FloorPlan.Core"]
        PlanService["PlanService<br/>rooms, doors, windows, validation"]
        Renderer["SvgRenderer"]
    end

    Architect -- "1. prompt" --> API
    API --> Orchestrator
    Orchestrator <--> Store
    Orchestrator -- "2. prompt + tool list" --> LLM
    LLM -- "3. tool call request" --> Orchestrator
    Orchestrator --> McpClient
    McpClient -- "4. Streamable HTTP" --> Mcp
    Mcp --> Tools
    Tools --> PlanService
    Tools --> Renderer
    PlanService -- "5. tool result" --> Tools
    Tools -- "5. tool result" --> McpClient
    McpClient --> Orchestrator
    Orchestrator -- "answer + SVG URL" --> Architect
    Architect -. "opens drawing" .-> Plans
    Plans --> Renderer
```

ASCII version:

```
Architect ──1. prompt──▶ FloorPlan.Host (Web API, :5200)
                           │  MCP Client (ModelContextProtocol.Core)
                           │  IChatClient + UseFunctionInvocation (Microsoft.Extensions.AI)
                           │
                           ├──2. prompt + tool list──▶ Azure OpenAI / Foundry
                           │◀─3. tool call request────
                           │
                           ├──4. HTTP (Streamable HTTP)──▶ FloorPlan.McpServer (:5100)
                           │                                 app.MapMcp("/mcp")
                           │                                 [McpServerTool] FloorPlanTools
                           │◀─5. tool result──────────────    └─ FloorPlan.Core (PlanService, SvgRenderer)
                           │
Architect ◀─ answer + URL of the SVG (GET :5100/plans/{id}.svg)
```

| Project | What it does | Packages |
|---|---|---|
| `FloorPlan.Core` | Domain: rooms, doors, windows, validation, SVG rendering | none |
| `FloorPlan.McpServer` | Exposes the domain as MCP tools | `ModelContextProtocol.AspNetCore` 2.4.0 |
| `FloorPlan.Host` | MCP client + LLM orchestration, REST API | `ModelContextProtocol.Core` 2.4.0, `Microsoft.Extensions.AI(.OpenAI)` 11.0.1 |

## MCP tools

| Tool | Purpose |
|---|---|
| `create_floor_plan` | New footprint (width x depth in meters) |
| `add_room` / `update_room` / `remove_room` | Rectangular rooms; shared walls allowed, overlaps rejected |
| `add_door` / `add_window` | Openings on North/South/East/West walls with offset and width |
| `get_floor_plan` | JSON of the plan plus `Issues` (overlaps, rooms without doors, openings that no longer fit) |
| `render_floor_plan` | Returns the URL of the SVG drawing |

Validation errors are thrown as `McpException`, so the model reads the reason
(e.g. "'Escritório' overlaps 'Sala de Estar' (X 0..5, Y 0..4.5)") and fixes its own numbers.

## Prerequisites

* .NET 10 SDK
* An Azure OpenAI (or Foundry) deployment of a chat model that supports tool calling, such as `gpt-4.1`

## Run

```bash
# Terminal 1: MCP server
dotnet run --project src/FloorPlan.McpServer

# Terminal 2: host (needs an Azure OpenAI / Foundry deployment that supports tool calling)
cd src/FloorPlan.Host
dotnet user-secrets init
dotnet user-secrets set "AzureOpenAI:ApiKey" "<key>"
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://<resource>.openai.azure.com/openai/v1/"
dotnet user-secrets set "AzureOpenAI:Deployment" "<deployment name>"
dotnet run
```

Then use `src/FloorPlan.Host/FloorPlan.Host.http`, or:

```bash
curl -X POST http://localhost:5200/api/design -H "Content-Type: application/json" \
  -d '{"prompt":"Casa térrea 10 x 8 m, sala no canto noroeste, cozinha integrada, 2 quartos e 1 banheiro ao sul."}'
```

Send the returned `sessionId` on the next request to keep editing the same drawing
("remove a parede entre a sala e a cozinha").

## Use the same server from other MCP hosts

The server is not tied to our host. That is the point of MCP.

* **VS Code / GitHub Copilot agent mode:** add an HTTP MCP server with URL `http://localhost:5100/mcp` in your local `.vscode/mcp.json`.
* **Claude Desktop:** add it as a custom connector once the server is reachable over HTTPS,
  or bridge the local URL with `npx mcp-remote http://localhost:5100/mcp` in `claude_desktop_config.json`.
* **Cursor:** add the same URL under MCP servers.

## Next steps for a real product

* Persist plans (PostgreSQL / Cosmos DB) instead of the in-memory dictionary.
* Sketch to plan: send a photo of the croqui to a vision model and let it call the same tools.
* Export DXF so the drawing opens in AutoCAD / Revit.
* Non rectangular rooms (polygons), wall thickness, furniture blocks.
* Authentication on `/mcp` before exposing it outside localhost.

## License

[MIT](LICENSE)
