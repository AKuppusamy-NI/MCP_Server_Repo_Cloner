using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// The Generic Host gives us dependency injection, logging, and configuration
// out of the box — the same building blocks ASP.NET Core uses.
var builder = Host.CreateApplicationBuilder(args);

// IMPORTANT: An MCP server using STDIO communicates with the client over
// stdout. So we must send ALL log output to stderr, otherwise logs would
// corrupt the JSON-RPC protocol messages flowing over stdout.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

// Register the MCP server and its capabilities:
builder.Services
    .AddMcpServer()                 // 1. Add the core MCP server services.
    .WithStdioServerTransport()     // 2. Use STDIO transport (ideal for local use with Copilot).
    .WithToolsFromAssembly();       // 3. Auto-discover every [McpServerToolType] class in this
                                    //    assembly and register all of its [McpServerTool] methods.
                                    //    This is how CloneRepoTool.clone_repo gets exposed.

// Build and run the host. RunAsync keeps the process alive, listening for
// tool calls from the MCP client until the client disconnects.
await builder.Build().RunAsync();
