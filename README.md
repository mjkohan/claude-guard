# Claude Guard for Windows

**One fixed network route and one fixed time zone for Claude Code, whatever your system is doing.**

If your work means switching VPNs, proxies and system time zones all day, every app on your
machine sees a different IP and clock every few hours. Claude Guard pins Claude Code to **one
proxy route** and **one time zone** that you choose. It checks that route before each launch and
shows its state in the tray and in Claude Code's status line.

The system time zone is never changed. Other apps are not affected.

---

## Features

- **Tray app with live route check.** Every *N* seconds it asks the API edge, through your
  proxy, which IP and country it sees. A green shield means the route matches your expected
  country. A red shield means the proxy is down or the exit country is different. You get a
  notification when the state changes.
- **Edit everything before launch.** One window holds the project folder, proxy host and port,
  expected country, time zone (with a live clock), no-proxy list, Claude path, probe URL, probe
  interval and terminal choice.
- **Preflight check.** The route is checked again right before each launch. If it fails, you see
  the reason (*proxy unreachable*, *exit country FR, expected DE*, *timeout*) and decide whether
  to continue. The default is **No**.
- **Per-process environment.** The session gets `HTTPS_PROXY` / `HTTP_PROXY`, `NO_PROXY` and
  `TZ`. Tools that Claude runs (git, npm, node, MCP servers) inherit the same settings. Nothing is
  written to your user or system environment.
- **Status line badge** for Claude Code:
  - `🛡 DE 203.0.113.10 · Berlin 18:17`: guarded session, route verified
  - `⚠ route DE? proxy unreachable`: guarded session, route failed or stale
  - `○ unguarded`: a session started without Claude Guard
- **`claude-de` terminal command.** The same preflight and launch, from any terminal.
- **No telemetry.** The only network request the app makes is the route probe, sent through your
  own proxy.

## How it works

```
 ┌──────────────┐   preflight probe    ┌─────────────┐      ┌──────────────────────────┐
 │ ClaudeGuard  │ ───────────────────▶ │ your proxy  │ ───▶ │ api.anthropic.com        │
 │ (tray)       │                      │ (v2rayN,    │      │ /cdn-cgi/trace           │
 └──────┬───────┘                      │ Clash, ...) │      │ → ip=…  loc=DE  colo=FRA │
        │ launch                       └─────────────┘      └──────────────────────────┘
        ▼                                     ▲
 ┌──────────────┐  HTTPS_PROXY, TZ, ...       │
 │ cg --launch  │ ──────▶ claude.exe ─────────┘  (and every child process it runs)
 └──────────────┘
```

The probe URL is a small Cloudflare diagnostic page on the API domain. Its answer shows the exit
IP and country that the API server sees for this route, so it tests the real path, not a separate
IP-lookup service.

## Requirements

- Windows 10 or 11
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)
- [Claude Code](https://docs.claude.com/en/docs/claude-code) (native install, `claude.exe`)
- A local **HTTP** proxy. Claude Code does not support SOCKS proxies. A v2rayN "mixed" port
  (default `10808`) accepts HTTP.
- Optional: Windows Terminal

## Install

1. Download `ClaudeGuard-win-x64.zip` from [Releases](../../releases) and extract it anywhere.
   Keep `ClaudeGuard.exe` and `cg.exe` in the same folder.
2. Run `ClaudeGuard.exe`. A shield appears in the tray.
3. Right-click the shield, choose **Settings...**, and set your proxy port, country and time zone.
4. Optional, from the tray menu:
   - **Install status line badge**: adds one `statusLine` key to `~/.claude/settings.json` and
     saves a `settings.json.bak` copy first. It never replaces an existing status line.
   - **Install 'claude-de' terminal command**: writes `%USERPROFILE%\.local\bin\claude-de.cmd`.

## Usage

| Action | How |
|---|---|
| Start a session | Double-click the tray icon, or **Open Claude Code...** |
| Reopen a recent project | Tray, then **Recent folders** |
| From a terminal | `claude-de` (all arguments go to `claude`, e.g. `claude-de --continue`) |
| Check the route now | Tray, then **Check route now**, or `cg --probe` |

### Command line (`cg.exe`)

```
cg --launch [--cg-dir DIR] [--cg-no-preflight] [claude args...]
cg --probe [--quiet]        # exit code 0 = route OK, 1 = failed
cg --statusline             # used by Claude Code's status line
```

## Configuration

`%APPDATA%\ClaudeGuard\config.json`. Edit it in **Settings...** or by hand.

| Key | Default | Meaning |
|---|---|---|
| `proxyHost` | `127.0.0.1` | HTTP proxy host |
| `proxyPort` | `10808` | HTTP proxy port |
| `expectedCountry` | `DE` | ISO country code the exit must match |
| `timeZone` | `Europe/Berlin` | IANA zone passed as `TZ` |
| `noProxy` | `localhost,127.0.0.1,::1` | Hosts that bypass the proxy |
| `probeUrl` | `https://api.anthropic.com/cdn-cgi/trace` | Route check endpoint; must return `ip=` and `loc=` lines |
| `probeIntervalSeconds` | `30` | Tray check interval |
| `claudePath` | `%USERPROFILE%\.local\bin\claude.exe` | Falls back to `claude.exe` on `PATH` |
| `useWindowsTerminal` | `true` | Open sessions in `wt.exe`; otherwise a console window |

The last route check is stored in `%APPDATA%\ClaudeGuard\state.json`.

## Build from source

```powershell
dotnet publish src\ClaudeGuard\ClaudeGuard.csproj -c Release -o dist
dotnet publish src\cg\cg.csproj -c Release -o dist
```

Project layout:

```
src/Shared/       config, route probe, launch environment, Claude settings integration
src/ClaudeGuard/  WinForms tray app and settings window
src/cg/           console launcher, probe and status line
```

## Limits

- Only sessions started through Claude Guard (tray, `claude-de`, `cg --launch`) use the route.
  These do not: plain `claude`, IDE extensions, and the browser window opened by `/login`. The
  `○ unguarded` badge makes those sessions visible.
- This is a launcher and route checker, **not a firewall or VPN**. If the proxy drops in the
  middle of a session, requests fail instead of going direct, because the proxy variables stay
  set. Nothing blocks other apps.
- Time zone pinning uses the `TZ` variable, which Node and Bun based tools honor. Native tools
  that ignore `TZ` still see the system zone.

## Roadmap

- More apps besides Claude Code (`apps` in the config is reserved for this)
- Optional start with Windows
- Signed releases

## Disclaimer

An independent open-source project, not affiliated with or endorsed by Anthropic. "Claude" is a
trademark of Anthropic. Use it in line with the terms of the services you access.

## License

[MIT](LICENSE)
