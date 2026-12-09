namespace ClaudeGuard;

/// <summary>Environment given to guarded child processes. Never written to user or system env.</summary>
public static class LaunchEnv
{
    public const string GuardFlag = "CLAUDE_GUARD";

    public static void Apply(IDictionary<string, string?> env, GuardConfig cfg)
    {
        var proxy = cfg.ProxyUrl;
        foreach (var key in new[] { "HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy" })
            env[key] = proxy;
        env["NO_PROXY"] = cfg.NoProxy;
        env["no_proxy"] = cfg.NoProxy;

        // A SOCKS ALL_PROXY from the parent shell could take another route; drop it.
        env.Remove("ALL_PROXY");
        env.Remove("all_proxy");

        env["TZ"] = cfg.TimeZone;

        env[GuardFlag] = "1";
        env["CLAUDE_GUARD_ROUTE"] = proxy;
        env["CLAUDE_GUARD_COUNTRY"] = cfg.ExpectedCountry;
    }

    public static bool IsGuardedSession() => Environment.GetEnvironmentVariable(GuardFlag) == "1";
}
