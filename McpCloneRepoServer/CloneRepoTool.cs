using System.ComponentModel;
using System.Diagnostics;
using ModelContextProtocol.Server;

namespace McpCloneRepoServer;

/// <summary>
/// A class that contains one or more MCP tools.
///
/// [McpServerToolType] is required so the SDK knows this class holds tools.
/// When Program.cs calls .WithToolsFromAssembly(), the SDK scans the assembly,
/// finds every class marked with [McpServerToolType], and registers each of its
/// [McpServerTool] methods as a callable tool.
/// </summary>
[McpServerToolType]
public class CloneRepoTool
{
    /// <summary>
    /// The single MCP tool this demo exposes.
    ///
    /// [McpServerTool] is what makes this method visible to the AI host
    /// (Nigel AI / GitHub Copilot Chat). The host can then decide to call it.
    /// The [Description] attributes (on the method and each parameter) are sent
    /// to the host so the model understands what the tool does and how to call it.
    ///
    /// Why the Git CLI instead of GitHub Desktop APIs?
    /// - GitHub Desktop is only a visual client; it has no headless/automatable
    ///   clone API and would require launching its UI.
    /// - The Git CLI ("git clone") is purpose-built for automation, runs without
    ///   any UI, returns a clean exit code, and is already installed and on PATH.
    /// </summary>
    /// <param name="repoUrl">Public GitHub repository URL to clone.</param>
    /// <param name="targetPath">Local folder path where the repo should be cloned.</param>
    /// <returns>A clean, human-readable status string.</returns>
    [McpServerTool(Name = "clone_repo")]
    [Description("Clones a public GitHub repository to a local folder using the Git CLI.")]
    public async Task<string> CloneRepo(
        [Description("Public GitHub repository URL to clone")]
        string repoUrl,
        [Description("Local folder path where the repository should be cloned")]
        string targetPath)
    {
        // --- Validate inputs -------------------------------------------------
        if (string.IsNullOrWhiteSpace(repoUrl))
        {
            return "Invalid input: repoUrl is required.";
        }

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return "Invalid input: targetPath is required.";
        }

        // --- Refuse to overwrite an existing, non-empty folder ---------------
        // "git clone" itself fails on a non-empty directory, but we check first
        // so we can return a clear, friendly message instead of a raw Git error.
        if (Directory.Exists(targetPath) && Directory.EnumerateFileSystemEntries(targetPath).Any())
        {
            return $"Invalid input: targetPath \"{targetPath}\" already exists and is not empty. " +
                   "Choose a new folder so nothing gets overwritten.";
        }

        try
        {
            // --- Configure and run: git clone <repoUrl> "<targetPath>" -------
            // We pass two "-c" config overrides BEFORE the clone command:
            //   credential.helper=          -> disables the credential helper
            //                                  (e.g. Git Credential Manager).
            //   credential.interactive=false-> never try to prompt for credentials.
            // Why this matters: when this server is launched by an MCP host, there
            // is NO interactive desktop/console. If Git's credential helper tried
            // to pop an auth dialog, it could never be answered and the clone would
            // hang FOREVER. Disabling it means public repos clone normally, and a
            // private repo fails fast with a clear error instead of hanging.
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = $"-c credential.helper= -c credential.interactive=false clone {repoUrl} \"{targetPath}\"",
                UseShellExecute = false,        // required to redirect the streams
                RedirectStandardInput = true,   // CRITICAL: give Git its OWN stdin.
                                                // This MCP server talks to the host over
                                                // STDIO, so OUR stdin is the JSON-RPC pipe.
                                                // If we don't redirect the child's stdin,
                                                // Git inherits that pipe and blocks reading
                                                // it forever (a hang), and could corrupt the
                                                // protocol. We close it right after starting.
                RedirectStandardOutput = true,  // capture normal output
                RedirectStandardError = true,   // capture errors / progress
                CreateNoWindow = true           // don't pop up a console window
            };

            // Belt-and-suspenders: also disable Git's own built-in terminal prompt.
            startInfo.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";

            using var process = new Process { StartInfo = startInfo };

            // If "git" is not found on PATH, Start() throws — handled below.
            process.Start();

            // Close Git's stdin immediately so it sees end-of-input instead of
            // blocking. Combined with RedirectStandardInput above, this guarantees
            // Git never waits on (or interferes with) the MCP STDIO channel.
            process.StandardInput.Close();

            // IMPORTANT: read stdout and stderr CONCURRENTLY.
            // "git clone" writes its progress to stderr and little/nothing to
            // stdout. If we read one stream fully before the other, the unread
            // stream's buffer can fill up, Git blocks trying to write to it, and
            // both sides wait on each other forever (a deadlock). Starting both
            // reads first and awaiting them together keeps both pipes draining.
            Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stdErrTask = process.StandardError.ReadToEndAsync();

            // Safety net: never let a single clone run longer than 5 minutes.
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // The clone is taking too long (stuck/very large repo). Stop it so
                // it doesn't run indefinitely, and tell the caller clearly.
                try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
                return "Failed to clone repository. The operation timed out after 5 minutes and was cancelled. " +
                       "Check the repository URL and your network connection.";
            }

            string standardOutput = await stdOutTask;
            string standardError = await stdErrTask;

            // Exit code 0 means "git clone" succeeded.
            if (process.ExitCode == 0)
            {
                return $"Repository cloned successfully to: {targetPath}";
            }

            // Any non-zero exit code means the clone failed. Git usually writes
            // the reason to standard error.
            return $"Failed to clone repository. Exit code: {process.ExitCode}. Error: {standardError.Trim()}";
        }
        catch (Exception)
        {
            // The most common cause here is that Git is not installed or not on PATH.
            return "Could not run Git CLI. Make sure Git is installed and available in PATH.";
        }
    }
}
