using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// =============================================================================
// What is MCP doing here?
// -----------------------------------------------------------------------------
// The Model Context Protocol (MCP) lets an AI host (like GitHub Copilot Chat /
// Nigel AI) discover and call "tools" that we expose from this process.
// This program starts an MCP *server*. The AI host is the MCP *client*.
// They talk to each other using JSON-RPC messages over STDIO (stdin/stdout).
// =============================================================================

// The Generic Host gives us dependency injection, configuration, and logging
// out of the box.
var builder = Host.CreateApplicationBuilder(args);

// IMPORTANT: With STDIO transport, the MCP client reads JSON-RPC messages from
// this process's STDOUT. If we let logs go to stdout too, the client would try
// to parse the log lines as protocol messages and break. So we send ALL log
// output to STDERR instead, keeping STDOUT clean for the protocol.
builder.Logging.AddConsole(options =>
    options.LogToStandardErrorThreshold = LogLevel.Trace);

// Register the MCP server and wire up its capabilities:
builder.Services
    .AddMcpServer()                 // 1. Add the core MCP server services.
    .WithStdioServerTransport()     // 2. Communicate over STDIO (ideal for a local
                                    //    server connected to Copilot Chat in VS Code).
    .WithToolsFromAssembly();       // 3. Scan THIS assembly for [McpServerToolType]
                                    //    classes and auto-register every [McpServerTool]
                                    //    method on them. This is how CloneRepoTool's
                                    //    "clone_repo" tool becomes available — no manual
                                    //    registration needed.

// Build the host and run it. RunAsync keeps the process alive, listening for
// tool calls from the MCP client until the client disconnects.
await builder.Build().RunAsync();
