using System.Diagnostics;
using System.Text;
using ClaudeGuard;

namespace ClaudeGuard.Cli;

/// <summary>
/// Console side of Claude Guard.
///   cg --launch [--cg-dir DIR] [--cg-no-preflight] [claude args...]
///   cg --probe [--quiet]
///   cg --statusline
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var mode = args.Length > 0 ? args[0] : "--help";
        var rest = args.Skip(1).ToArray();
        try
        {
            return mode switch
            {
                "--launch" => Launch(rest),
                "--probe" => Probe(rest),
                "--statusline" => StatusLine(),
                _ => Help(),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"claude-guard: {ex.Message}");
            return 2;
        }
    }

    private static int Help()
    {
        Console.WriteLine("""
            Claude Guard (Windows) - fixed proxy route and time zone for Claude Code

              cg --launch [--cg-dir DIR] [--cg-no-preflight] [claude args...]
                  Check the route, then run claude with proxy + TZ set. Other args go to claude.
              cg --probe [--quiet]      Check the route now and update state.json.
              cg --statusline           Badge for the Claude Code status line.

            Settings: %APPDATA%\ClaudeGuard\config.json (edit in the tray app: Settings...)
            """);
        return 0;
    }

    private static int Launch(string[] args)
    {
        string? dir = null;
        var preflight = true;
        var claudeArgs = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--cg-dir" when i + 1 < args.Length: dir = args[++i]; break;
                case "--cg-no-preflight": preflight = false; break;
                default: claudeArgs.Add(args[i]); break;
            }
        }

        var cfg = GuardConfig.Load();
        var problems = cfg.Validate();
        if (problems.Count > 0)
        {
            Console.Error.WriteLine("claude-guard: settings are not valid:");
            foreach (var p in problems) Console.Error.WriteLine("  - " + p);
            Console.Error.WriteLine("Fix them in the tray app (Settings...) or in " + GuardPaths.ConfigFile);
            return 2;
        }

        var workDir = Path.GetFullPath(dir ?? Environment.CurrentDirectory);
        if (!Directory.Exists(workDir))
        {
            Console.Error.WriteLine($"claude-guard: folder not found: {workDir}");
            return 2;
        }

        if (preflight)
        {
            Dim($"claude-guard: checking route via {cfg.ProxyUrl} ...");
            var state = RouteProbe.RunAsync(cfg).GetAwaiter().GetResult();
            state.Save();
            if (!state.Ok)
            {
                Warn($"claude-guard: route check FAILED: {state.Error}");
                if (!AskContinue()) return 3;
            }
            else
            {
                Dim($"claude-guard: route ok  {state.Summary}");
            }
        }

        try
        {
            var latest = GuardConfig.Load();
            latest.AddRecent(workDir);
            latest.Save();
        }
        catch (Exception) { /* recent list is cosmetic */ }

        Dim($"claude-guard: TZ={cfg.TimeZone}  proxy={cfg.ProxyUrl}  dir={workDir}");

        var psi = new ProcessStartInfo(cfg.ResolveClaudePath()!)
        {
            UseShellExecute = false,
            WorkingDirectory = workDir,
        };
        foreach (var a in claudeArgs) psi.ArgumentList.Add(a);
        LaunchEnv.Apply(psi.Environment, cfg);

        // Ctrl+C belongs to claude (interrupt); the wrapper only waits.
        Console.CancelKeyPress += (_, e) => e.Cancel = true;
        using var child = Process.Start(psi) ?? throw new InvalidOperationException("claude did not start");
        child.WaitForExit();
        return child.ExitCode;
    }

    private static bool AskContinue()
    {
        if (Console.IsInputRedirected)
        {
            Warn("claude-guard: not interactive, so not continuing.");
            return false;
        }
        Console.Write("Continue anyway? [y/N] ");
        var answer = Console.ReadLine()?.Trim();
        return string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static int Probe(string[] args)
    {
        var quiet = args.Contains("--quiet");
        var cfg = GuardConfig.Load();
        var state = RouteProbe.RunAsync(cfg).GetAwaiter().GetResult();
        state.Save();
        if (!quiet) Console.WriteLine(state.Ok ? $"ok {state.Summary}" : $"fail {state.Error}");
        return state.Ok ? 0 : 1;
    }

    /// <summary>
    /// Fast badge: reads state.json only, never touches the network itself.
    /// When the state is stale it starts a hidden background probe (at most once per 20s).
    /// </summary>
    private static int StatusLine()
    {
        if (!LaunchEnv.IsGuardedSession())
        {
            Console.Write("○ unguarded");
            return 0;
        }

        var cfg = GuardConfig.Load();
        var state = RouteState.Load();
        var staleAfter = TimeSpan.FromSeconds(Math.Max(90, cfg.ProbeIntervalSeconds * 3));
        var stale = state == null || state.Age > staleAfter || state.Proxy != cfg.ProxyUrl;
        if (stale) SpawnBackgroundProbe();

        var country = cfg.ExpectedCountry;
        if (state is { Ok: true } && !stale)
        {
            Console.Write($"🛡 {state.Country} {state.Ip} · {ClockIn(cfg.TimeZone)}");
        }
        else if (state != null && !state.Ok && !stale)
        {
            Console.Write($"⚠ route {country}? {state.Error}");
        }
        else
        {
            Console.Write($"⚠ route {country} unverified · {ClockIn(cfg.TimeZone)}");
        }
        return 0;
    }

    private static string ClockIn(string zone)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(zone);
            var city = zone.Contains('/') ? zone[(zone.LastIndexOf('/') + 1)..].Replace('_', ' ') : zone;
            return $"{city} {TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz):HH:mm}";
        }
        catch (Exception)
        {
            return zone;
        }
    }

    private static void SpawnBackgroundProbe()
    {
        try
        {
            var stamp = GuardPaths.ProbeLockFile;
            if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < TimeSpan.FromSeconds(20))
                return;
            Directory.CreateDirectory(GuardPaths.DataDir);
            File.WriteAllText(stamp, DateTime.UtcNow.ToString("O"));

            // ShellExecute: the child does not inherit our stdout pipe, so Claude is not kept waiting.
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--probe --quiet")
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch (Exception) { /* badge must never fail */ }
    }

    private static void Dim(string s) => WriteColored(s, ConsoleColor.DarkGray);
    private static void Warn(string s) => WriteColored(s, ConsoleColor.Yellow);

    private static void WriteColored(string s, ConsoleColor color)
    {
        var old = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Error.WriteLine(s);
        Console.ForegroundColor = old;
    }
}
