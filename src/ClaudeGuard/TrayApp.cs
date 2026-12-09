using System.Diagnostics;

namespace ClaudeGuard;

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _status = new("Route: checking...") { Enabled = false };
    private readonly ToolStripMenuItem _recent = new("Recent folders");
    private readonly ToolStripMenuItem _statusLine = new();
    private readonly ToolStripMenuItem _shim = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    private GuardConfig _cfg;
    private RouteState? _last;
    private bool _probing;
    private SettingsForm? _openForm;

    public TrayApp()
    {
        _cfg = GuardConfig.Load();
        if (!File.Exists(GuardPaths.ConfigFile)) _cfg.Save();

        _menu.Items.Add(_status);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Open Claude Code...", null, (_, _) => ShowForm(launch: true));
        _menu.Items.Add(_recent);
        _menu.Items.Add("Check route now", null, async (_, _) => await ProbeAsync(notify: true));
        _menu.Items.Add("Settings...", null, (_, _) => ShowForm(launch: false));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_statusLine);
        _menu.Items.Add(_shim);
        _menu.Items.Add("Open data folder", null, (_, _) => OpenPath(GuardPaths.DataDir));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Exit", null, (_, _) => ExitThread());
        _menu.Opening += (_, _) => RefreshMenu();
        _statusLine.Click += (_, _) => ToggleStatusLine();
        _shim.Click += (_, _) => InstallShim();

        _icon = new NotifyIcon
        {
            Icon = Icons.Unknown,
            Text = "Claude Guard: checking route",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowForm(launch: true);

        _timer.Tick += async (_, _) => await ProbeAsync(notify: true);
        ApplyInterval();
        _timer.Start();
        _ = ProbeAsync(notify: false);
    }

    private void ApplyInterval() => _timer.Interval = Math.Max(10, _cfg.ProbeIntervalSeconds) * 1000;

    private async Task ProbeAsync(bool notify)
    {
        if (_probing) return;
        _probing = true;
        try
        {
            _cfg = GuardConfig.Load();
            ApplyInterval();
            var state = await RouteProbe.RunAsync(_cfg);
            state.Save();
            var changed = _last == null || _last.Ok != state.Ok;
            _last = state;
            ShowState(state);
            if (notify && changed)
            {
                _icon.ShowBalloonTip(5000, state.Ok ? "Claude Guard: route OK" : "Claude Guard: route FAILED",
                    state.Ok ? state.Summary : state.Error ?? "unknown", state.Ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
            }
        }
        finally
        {
            _probing = false;
        }
    }

    private void ShowState(RouteState s)
    {
        _icon.Icon = s.Ok ? Icons.Ok : Icons.Bad;
        var text = s.Ok
            ? $"Claude Guard: {s.Country} {s.Ip} {s.Colo} {s.Ms}ms"
            : $"Claude Guard: {s.Error}";
        _icon.Text = text.Length > 127 ? text[..127] : text; // NotifyIcon limit
        _status.Text = (s.Ok ? "Route OK: " : "Route FAILED: ") + s.Summary;
    }

    private void RefreshMenu()
    {
        _cfg = GuardConfig.Load();
        _recent.DropDownItems.Clear();
        foreach (var folder in _cfg.RecentFolders)
        {
            var f = folder;
            _recent.DropDownItems.Add(f, null, async (_, _) => await QuickLaunchAsync(f));
        }
        _recent.Enabled = _recent.DropDownItems.Count > 0;

        _statusLine.Text = ClaudeIntegration.StatusLineInstalled()
            ? "Remove status line badge"
            : "Install status line badge";
        _shim.Text = ClaudeIntegration.ShimInstalled()
            ? "Reinstall 'claude-de' terminal command"
            : "Install 'claude-de' terminal command";
    }

    private void ShowForm(bool launch)
    {
        if (_openForm != null)
        {
            _openForm.Activate();
            return;
        }
        _cfg = GuardConfig.Load();
        using var form = new SettingsForm(_cfg, launch);
        _openForm = form;
        try
        {
            if (form.ShowDialog() != DialogResult.OK) return;
            ApplyInterval();
            if (form.LastProbe != null)
            {
                _last = form.LastProbe;
                ShowState(form.LastProbe);
            }
            if (launch && form.ChosenFolder != null) StartSession(form.ChosenFolder);
        }
        finally
        {
            _openForm = null;
        }
    }

    private async Task QuickLaunchAsync(string folder)
    {
        if (!Directory.Exists(folder))
        {
            MessageBox.Show($"Folder not found:\n{folder}", "Claude Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _cfg = GuardConfig.Load();
        var errors = _cfg.Validate();
        if (errors.Count > 0)
        {
            MessageBox.Show(string.Join("\n", errors), "Claude Guard: fix settings first", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            ShowForm(launch: false);
            return;
        }
        var state = await RouteProbe.RunAsync(_cfg);
        state.Save();
        _last = state;
        ShowState(state);
        if (!state.Ok && !ConfirmUnsafeLaunch(null, state)) return;
        _cfg.AddRecent(folder);
        _cfg.Save();
        StartSession(folder);
    }

    internal static bool ConfirmUnsafeLaunch(IWin32Window? owner, RouteState state) =>
        MessageBox.Show(owner,
            $"The route check failed:\n\n{state.Error}\n\nProxy: {state.Proxy}\nExpected country: {state.ExpectedCountry}\n\n" +
            "Launch Claude Code anyway?",
            "Claude Guard: route not verified",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    /// <summary>
    /// Starts cg.exe --launch in a terminal. cg sets the env itself, so the result does not
    /// depend on which Windows Terminal process ends up hosting the tab.
    /// </summary>
    private void StartSession(string folder)
    {
        var cg = GuardPaths.CliExe;
        if (!File.Exists(cg))
        {
            MessageBox.Show($"cg.exe not found next to ClaudeGuard.exe:\n{cg}", "Claude Guard", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        try
        {
            ProcessStartInfo psi;
            var wt = _cfg.UseWindowsTerminal ? GuardPaths.FindOnPath("wt.exe") : null;
            if (wt != null)
            {
                psi = new ProcessStartInfo(wt) { UseShellExecute = false };
                foreach (var a in new[] { "-d", folder, cg, "--launch", "--cg-no-preflight", "--cg-dir", folder })
                    psi.ArgumentList.Add(a);
            }
            else
            {
                psi = new ProcessStartInfo(cg) { UseShellExecute = false, WorkingDirectory = folder };
                foreach (var a in new[] { "--launch", "--cg-no-preflight", "--cg-dir", folder })
                    psi.ArgumentList.Add(a);
            }
            LaunchEnv.Apply(psi.Environment, _cfg);
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Claude Guard: launch failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ToggleStatusLine()
    {
        try
        {
            var error = ClaudeIntegration.StatusLineInstalled()
                ? ClaudeIntegration.RemoveStatusLine()
                : ClaudeIntegration.InstallStatusLine();
            if (error != null)
                MessageBox.Show(error, "Claude Guard", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else
                _icon.ShowBalloonTip(3000, "Claude Guard", "Updated ~/.claude/settings.json (backup: settings.json.bak). Applies to new Claude sessions.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Claude Guard: settings.json not changed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void InstallShim()
    {
        try
        {
            ClaudeIntegration.InstallShim();
            _icon.ShowBalloonTip(3000, "Claude Guard", $"Installed {ClaudeIntegration.ShimPath}. Run 'claude-de' in any terminal.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Claude Guard", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void OpenPath(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true })?.Dispose();
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _icon.Visible = false;
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
