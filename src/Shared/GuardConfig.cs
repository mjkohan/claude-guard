using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClaudeGuard;

/// <summary>User-editable settings, stored in %APPDATA%\ClaudeGuard\config.json.</summary>
public sealed class GuardConfig
{
    public string ProxyHost { get; set; } = "127.0.0.1";
    public int ProxyPort { get; set; } = 10808;
    public string NoProxy { get; set; } = "localhost,127.0.0.1,::1";
    public string TimeZone { get; set; } = "Europe/Berlin";
    public string ExpectedCountry { get; set; } = "DE";
    public string ProbeUrl { get; set; } = "https://api.anthropic.com/cdn-cgi/trace";
    public int ProbeIntervalSeconds { get; set; } = 30;
    public string ClaudePath { get; set; } = @"%USERPROFILE%\.local\bin\claude.exe";
    public bool UseWindowsTerminal { get; set; } = true;
    public List<string> RecentFolders { get; set; } = new();

    /// <summary>Apps the guard can launch. Only "claude" is implemented for now.</summary>
    public List<GuardedApp> Apps { get; set; } = new() { new GuardedApp { Name = "Claude Code", Kind = "claude" } };

    [JsonIgnore]
    public string ProxyUrl => $"http://{ProxyHost.Trim()}:{ProxyPort}";

    public const int MaxRecent = 8;

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static GuardConfig Load()
    {
        try
        {
            if (File.Exists(GuardPaths.ConfigFile))
            {
                var cfg = JsonSerializer.Deserialize<GuardConfig>(File.ReadAllText(GuardPaths.ConfigFile), Json);
                if (cfg != null) return cfg.Normalize();
            }
        }
        catch (Exception)
        {
            // Unreadable config: fall back to defaults, never crash the launcher.
        }
        return new GuardConfig();
    }

    public void Save() => GuardPaths.WriteAtomic(GuardPaths.ConfigFile, JsonSerializer.Serialize(Normalize(), Json));

    public GuardConfig Normalize()
    {
        ExpectedCountry = (ExpectedCountry ?? "").Trim().ToUpperInvariant();
        TimeZone = (TimeZone ?? "").Trim();
        ProxyHost = (ProxyHost ?? "").Trim();
        if (ProbeIntervalSeconds < 10) ProbeIntervalSeconds = 10;
        RecentFolders = (RecentFolders ?? new())
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxRecent)
            .ToList();
        Apps ??= new();
        return this;
    }

    public void AddRecent(string folder)
    {
        folder = Path.GetFullPath(folder);
        RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > MaxRecent) RecentFolders.RemoveRange(MaxRecent, RecentFolders.Count - MaxRecent);
    }

    /// <summary>Returns human-readable problems; empty when the config is usable.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ProxyHost) || Uri.CheckHostName(ProxyHost.Trim()) == UriHostNameType.Unknown)
            errors.Add("Proxy host is not a valid host name or IP address.");
        if (ProxyPort is < 1 or > 65535)
            errors.Add("Proxy port must be between 1 and 65535.");
        if (ExpectedCountry.Length != 2 || !ExpectedCountry.All(char.IsAsciiLetterUpper))
            errors.Add("Country must be a two-letter ISO code, for example DE.");
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _) || !TimeZone.Contains('/'))
            errors.Add("Time zone must be an IANA name, for example Europe/Berlin.");
        if (!Uri.TryCreate(ProbeUrl, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            errors.Add("Probe URL must be an absolute https:// URL.");
        if (ResolveClaudePath() == null)
            errors.Add($"Claude executable not found: {ClaudePath}");
        return errors;
    }

    /// <summary>Expands the configured path; falls back to claude.exe on PATH.</summary>
    public string? ResolveClaudePath()
    {
        var expanded = Environment.ExpandEnvironmentVariables(ClaudePath ?? "");
        if (!string.IsNullOrWhiteSpace(expanded) && File.Exists(expanded)) return expanded;
        return GuardPaths.FindOnPath("claude.exe");
    }
}

public sealed class GuardedApp
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
}
