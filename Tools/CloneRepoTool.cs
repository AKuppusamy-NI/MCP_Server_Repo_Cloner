using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

/// <summary>
/// A tool type that the MCP server exposes to clients (e.g. GitHub Copilot).
///
/// How MCP exposes tools:
/// 1. The class is marked with [McpServerToolType]. This tells the MCP SDK
///    "this class contains one or more tools".
/// 2. Each method marked with [McpServerTool] becomes a callable tool.
/// 3. When Program.cs calls .WithToolsFromAssembly(), the SDK scans the
///    assembly for every [McpServerToolType] class and registers all of its
///    [McpServerTool] methods automatically — no manual wiring needed.
/// 4. The [Description] attributes (on the method and its parameters) are sent
///    to the AI client so it understands what the tool does and how to call it.
/// </summary>
[McpServerToolType]
public class CloneRepoTool
{
    private readonly ILogger<CloneRepoTool> _logger;

    // The MCP server resolves tool classes from dependency injection, so we can
    // simply ask for an ILogger in the constructor and it will be provided.
    public CloneRepoTool(ILogger<CloneRepoTool> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// The actual MCP tool. The client sees it as a tool named "clone_repo".
    /// </summary>
    /// <param name="repoUrl">The GitHub repository URL to clone.</param>
    /// <param name="targetPath">The local folder path to clone into.</param>
    /// <returns>A human-readable success or error message.</returns>
    [McpServerTool(Name = "clone_repo")]
    [Description("Clones a GitHub repository locally using Git CLI")]
    public async Task<string> CloneRepoAsync(
        [Description("The GitHub repository URL to clone, e.g. https://github.com/owner/repo.git")]
        string repoUrl,
        [Description("The local folder path to clone the repository into")]
        string targetPath)
    {
        // Bonus: log every time the tool is invoked so you can see activity.
        // Logs go to stderr (configured in Program.cs) so they never corrupt
        // the MCP protocol messages that travel over stdout.
        _logger.LogInformation("clone_repo called. repoUrl='{RepoUrl}', targetPath='{TargetPath}'", repoUrl, targetPath);

        // --- Basic input validation ------------------------------------------------
        if (string.IsNullOrWhiteSpace(repoUrl))
        {
            return "Error: 'repoUrl' is required but was empty.";
        }

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return "Error: 'targetPath' is required but was empty.";
        }

        // --- Handle the case where the folder already exists -----------------------
        // git clone refuses to clone into an existing, non-empty directory, so we
        // give the user a clear message instead of a cryptic Git error.
        if (Directory.Exists(targetPath) && Directory.EnumerateFileSystemEntries(targetPath).Any())
        {
            _logger.LogWarning("Target path '{TargetPath}' already exists and is not empty.", targetPath);
            return $"Error: The folder '{targetPath}' already exists and is not empty. " +
                   "Choose a different path or delete the existing folder first.";
        }

        try
        {
            // --- Configure the external Git process -------------------------------
            // We shell out to the Git CLI: git clone <repoUrl> <targetPath>
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                RedirectStandardOutput = true, // capture normal output
                RedirectStandardError = true,  // capture error output / progress
                UseShellExecute = false,       // required to redirect streams
                CreateNoWindow = true          // don't pop up a console window
            };

            // ArgumentList safely escapes each argument (handles spaces, etc.).
            startInfo.ArgumentList.Add("clone");
            startInfo.ArgumentList.Add(repoUrl);
            startInfo.ArgumentList.Add(targetPath);

            using var process = new Process { StartInfo = startInfo };

            // Start the process. If "git" is not installed/on PATH this throws.
            process.Start();

            // Read both streams fully, then wait for exit. Reading concurrently
            // avoids deadlocks when a stream's buffer fills up.
            string stdOutTask = await process.StandardOutput.ReadToEndAsync();
            string stdErrTask = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            // Exit code 0 means success for git clone.
            if (process.ExitCode == 0)
            {
                _logger.LogInformation("Successfully cloned '{RepoUrl}' into '{TargetPath}'.", repoUrl, targetPath);
                // Git often writes progress info to stderr even on success.
                return $"Success: Cloned '{repoUrl}' into '{targetPath}'.\n{stdErrTask}{stdOutTask}".Trim();
            }

            // Non-zero exit code means the clone failed.
            _logger.LogError("git clone failed with exit code {ExitCode}. {Error}", process.ExitCode, stdErrTask);
            return $"Error: git clone failed (exit code {process.ExitCode}).\n{stdErrTask}{stdOutTask}".Trim();
        }
        catch (Exception ex)
        {
            // This typically fires when Git is not installed or not on the PATH.
            _logger.LogError(ex, "Failed to run git clone.");
            return $"Error: Could not run Git. Make sure Git is installed and available on your PATH. Details: {ex.Message}";
        }
    }
}
