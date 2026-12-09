using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeGuard;

/// <summary>Edits ~/.claude/settings.json (status line) and the claude-de.cmd shim.</summary>
public static class ClaudeIntegration
{
    private const string Marker = "--statusline";

    public static string StatusLineCommand =>
        $"\"{GuardPaths.CliExe.Replace('\\', '/')}\" {Marker}";

    private static bool IsOurs(JsonNode? statusLine) =>
        statusLine?["command"]?.GetValue<string>() is string cmd &&
        cmd.Contains("cg.exe", StringComparison.OrdinalIgnoreCase) &&
        cmd.Contains(Marker, StringComparison.Ordinal);

    public static bool StatusLineInstalled()
    {
        try { return IsOurs(ReadSettings()?["statusLine"]); }
        catch (Exception) { return false; }
    }

    /// <summary>Returns null on success, otherwise a reason for the user.</summary>
    public static string? InstallStatusLine()
    {
        var root = ReadSettings() ?? new JsonObject();
        var existing = root["statusLine"];
        if (existing != null && !IsOurs(existing))
            return "settings.json already has a different statusLine. Remove it first; Claude Guard does not overwrite it.";
        root["statusLine"] = new JsonObject
        {
            ["type"] = "command",
            ["command"] = StatusLineCommand,
            ["padding"] = 0,
        };
        WriteSettings(root);
        return null;
    }

    public static string? RemoveStatusLine()
    {
        var root = ReadSettings();
        if (root == null || root["statusLine"] == null) return null;
        if (!IsOurs(root["statusLine"])) return "The statusLine in settings.json is not Claude Guard's; left unchanged.";
        root.Remove("statusLine");
        WriteSettings(root);
        return null;
    }

    private static JsonObject? ReadSettings()
    {
        var path = GuardPaths.ClaudeSettingsFile;
        if (!File.Exists(path)) return null;
        var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
        return node as JsonObject ?? throw new InvalidDataException("settings.json is not a JSON object.");
    }

    private static void WriteSettings(JsonObject root)
    {
        var path = GuardPaths.ClaudeSettingsFile;
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        var json = root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
        GuardPaths.WriteAtomic(path, json + Environment.NewLine);
    }

    public static string ShimPath => Path.Combine(GuardPaths.ShimDir, "claude-de.cmd");

    /// <summary>Writes claude-de.cmd next to claude.exe so it is already on PATH.</summary>
    public static void InstallShim()
    {
        Directory.CreateDirectory(GuardPaths.ShimDir);
        var content = "@echo off\r\n" +
                      "rem Claude Guard: launches Claude Code through the fixed route and time zone.\r\n" +
                      $"\"{GuardPaths.CliExe}\" --launch %*\r\n";
        File.WriteAllText(ShimPath, content);
    }

    public static bool ShimInstalled() => File.Exists(ShimPath);
}
