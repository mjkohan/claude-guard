using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;

namespace ClaudeGuard;

/// <summary>Result of one route check, also persisted to state.json.</summary>
public sealed class RouteState
{
    public DateTimeOffset CheckedAt { get; set; }
    public bool Ok { get; set; }
    public string? Ip { get; set; }
    public string? Country { get; set; }
    public string? Colo { get; set; }
    public long Ms { get; set; }
    public string? Error { get; set; }
    public string Proxy { get; set; } = "";
    public string ExpectedCountry { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public TimeSpan Age => DateTimeOffset.UtcNow - CheckedAt;

    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary => Ok
        ? $"{Country} {Ip} {Colo} {Ms}ms"
        : Error ?? "unknown failure";

    public static RouteState? Load()
    {
        try
        {
            return File.Exists(GuardPaths.StateFile)
                ? JsonSerializer.Deserialize<RouteState>(File.ReadAllText(GuardPaths.StateFile), GuardConfig.Json)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Save()
    {
        try { GuardPaths.WriteAtomic(GuardPaths.StateFile, JsonSerializer.Serialize(this, GuardConfig.Json)); }
        catch (Exception) { /* state is advisory only */ }
    }
}

public static class RouteProbe
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Fetches the Cloudflare trace of the probe host through the configured proxy.
    /// The trace shows the IP and country that the Anthropic edge sees for this route.
    /// An unknown country always counts as failure.
    /// </summary>
    public static async Task<RouteState> RunAsync(GuardConfig cfg, CancellationToken ct = default)
    {
        var state = new RouteState
        {
            CheckedAt = DateTimeOffset.UtcNow,
            Proxy = cfg.ProxyUrl,
            ExpectedCountry = cfg.ExpectedCountry,
        };
        var sw = Stopwatch.StartNew();
        try
        {
            using var handler = new HttpClientHandler
            {
                Proxy = new WebProxy(new Uri(cfg.ProxyUrl)),
                UseProxy = true,
                AllowAutoRedirect = false,
            };
            using var http = new HttpClient(handler) { Timeout = Timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ClaudeGuard-Windows/0.1");
            using var resp = await http.GetAsync(cfg.ProbeUrl, ct).ConfigureAwait(false);
            state.Ms = sw.ElapsedMilliseconds;
            if ((int)resp.StatusCode is >= 300 and < 400)
                return Fail(state, $"probe redirected (HTTP {(int)resp.StatusCode})");
            if (!resp.IsSuccessStatusCode)
                return Fail(state, $"probe HTTP {(int)resp.StatusCode}");

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var fields = ParseTrace(body);
            fields.TryGetValue("ip", out var ip);
            fields.TryGetValue("loc", out var loc);
            fields.TryGetValue("colo", out var colo);
            state.Ip = ip;
            state.Country = loc?.ToUpperInvariant();
            state.Colo = colo;

            if (string.IsNullOrEmpty(state.Ip) || string.IsNullOrEmpty(state.Country) || state.Country.Length != 2)
                return Fail(state, "probe response has no ip/country");
            if (!string.Equals(state.Country, cfg.ExpectedCountry, StringComparison.OrdinalIgnoreCase))
                return Fail(state, $"exit country {state.Country}, expected {cfg.ExpectedCountry}");

            state.Ok = true;
            return state;
        }
        catch (Exception ex)
        {
            state.Ms = sw.ElapsedMilliseconds;
            return Fail(state, Classify(ex, cfg));
        }
    }

    public static Dictionary<string, string> ParseTrace(string body)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in body.Split('\n'))
        {
            var i = line.IndexOf('=');
            if (i > 0) d[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return d;
    }

    private static RouteState Fail(RouteState s, string error)
    {
        s.Ok = false;
        s.Error = error;
        return s;
    }

    private static string Classify(Exception ex, GuardConfig cfg)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            switch (e)
            {
                case SocketException se when se.SocketErrorCode == SocketError.ConnectionRefused:
                    return $"proxy unreachable ({cfg.ProxyHost}:{cfg.ProxyPort} refused)";
                case SocketException se:
                    return $"network error ({se.SocketErrorCode})";
                case AuthenticationException:
                    return "TLS error";
                case TaskCanceledException or TimeoutException:
                    return $"timeout after {Timeout.TotalSeconds:0}s";
            }
        }
        return ex.GetType().Name + ": " + ex.Message;
    }
}
