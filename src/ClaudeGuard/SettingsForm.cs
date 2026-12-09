using System.Globalization;

namespace ClaudeGuard;

/// <summary>
/// One window for both "Settings" and "Open Claude Code".
/// Every route setting can be changed here right before launch.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly bool _launchMode;
    private readonly GuardConfig _cfg;

    private readonly ComboBox _folder = new() { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Fill };
    private readonly TextBox _host = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Width = 90 };
    private readonly ComboBox _country = new() { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Fill };
    private readonly ComboBox _zone = new() { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Fill };
    private readonly Label _zoneClock = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left };
    private readonly TextBox _noProxy = new() { Dock = DockStyle.Fill };
    private readonly TextBox _claudePath = new() { Dock = DockStyle.Fill };
    private readonly TextBox _probeUrl = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown _interval = new() { Minimum = 10, Maximum = 3600, Width = 90 };
    private readonly CheckBox _useWt = new() { Text = "Open in Windows Terminal", AutoSize = true };
    private readonly Label _result = new() { AutoSize = true, MaximumSize = new Size(460, 0), Text = "Route not checked yet." };
    private readonly Button _test = new() { Text = "Test route", AutoSize = true };

    /// <summary>Set when the user chose Launch; the probe that passed (or was accepted).</summary>
    public string? ChosenFolder { get; private set; }

    public RouteState? LastProbe { get; private set; }

    public SettingsForm(GuardConfig cfg, bool launchMode)
    {
        _cfg = cfg;
        _launchMode = launchMode;

        Text = launchMode ? "Claude Guard: Open Claude Code" : "Claude Guard: Settings";
        Icon = Icons.Ok;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = SystemFonts.MessageBoxFont ?? Font;

        var grid = new TableLayoutPanel
        {
            ColumnCount = 3,
            AutoSize = true,
            Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        if (launchMode)
        {
            var browse = new Button { Text = "Browse...", AutoSize = true };
            browse.Click += (_, _) => BrowseFolder();
            AddRow(grid, "Project folder", _folder, browse);
        }

        AddRow(grid, "Proxy host (HTTP)", _host);
        AddRow(grid, "Proxy port", _port, new Label { Text = "v2rayN mixed/HTTP port", AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left });
        AddRow(grid, "Expected exit country", _country);
        AddRow(grid, "Time zone (TZ)", _zone, _zoneClock);
        AddRow(grid, "No proxy for", _noProxy);
        var browseClaude = new Button { Text = "Browse...", AutoSize = true };
        browseClaude.Click += (_, _) => BrowseClaude();
        AddRow(grid, "Claude executable", _claudePath, browseClaude);
        AddRow(grid, "Probe URL", _probeUrl);
        AddRow(grid, "Probe every (seconds)", _interval);
        AddRow(grid, "", _useWt);
        AddRow(grid, "", _result, _test);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 0),
        };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var primary = new Button { Text = launchMode ? "Save && Launch" : "Save", AutoSize = true };
        primary.Click += async (_, _) => await OnPrimaryAsync(primary);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(primary);
        AcceptButton = primary;
        CancelButton = cancel;

        var outer = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        outer.Controls.Add(grid);
        outer.Controls.Add(buttons);
        Controls.Add(outer);

        _test.Click += async (_, _) => await TestAsync();
        _zone.TextChanged += (_, _) => UpdateClock();

        FillLists();
        LoadValues();
    }

    private static void AddRow(TableLayoutPanel grid, string label, Control field, Control? extra = null)
    {
        var row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 10, 6),
        }, 0, row);
        field.Margin = new Padding(0, 3, 6, 3);
        grid.Controls.Add(field, 1, row);
        if (extra != null)
        {
            extra.Margin = new Padding(0, 3, 0, 3);
            grid.Controls.Add(extra, 2, row);
        }
    }

    private void FillLists()
    {
        var countries = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(c => { try { return new RegionInfo(c.Name); } catch { return null; } })
            .Where(r => r != null && r.TwoLetterISORegionName.Length == 2 && r.TwoLetterISORegionName.All(char.IsAsciiLetterUpper))
            .GroupBy(r => r!.TwoLetterISORegionName)
            .Select(g => $"{g.Key}  {g.First()!.EnglishName}")
            .OrderBy(s => s)
            .ToArray();
        _country.Items.AddRange(countries);

        var zones = TimeZoneInfo.GetSystemTimeZones()
            .Select(z => TimeZoneInfo.TryConvertWindowsIdToIanaId(z.Id, out var iana) ? iana : null)
            .Where(z => z != null && z.Contains('/') && !z.StartsWith("Etc/"))
            .Distinct()
            .OrderBy(z => z)
            .Cast<object>()
            .ToArray();
        _zone.Items.AddRange(zones);
        _zone.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _zone.AutoCompleteSource = AutoCompleteSource.ListItems;
    }

    private void LoadValues()
    {
        _folder.Items.AddRange(_cfg.RecentFolders.Cast<object>().ToArray());
        _folder.Text = _cfg.RecentFolders.FirstOrDefault() ?? "";
        _host.Text = _cfg.ProxyHost;
        _port.Value = Math.Clamp(_cfg.ProxyPort, 1, 65535);
        _country.Text = _country.Items.Cast<string>().FirstOrDefault(i => i.StartsWith(_cfg.ExpectedCountry + " ")) ?? _cfg.ExpectedCountry;
        _zone.Text = _cfg.TimeZone;
        _noProxy.Text = _cfg.NoProxy;
        _claudePath.Text = _cfg.ClaudePath;
        _probeUrl.Text = _cfg.ProbeUrl;
        _interval.Value = Math.Clamp(_cfg.ProbeIntervalSeconds, 10, 3600);
        _useWt.Checked = _cfg.UseWindowsTerminal;
        UpdateClock();
    }

    private GuardConfig ReadValues()
    {
        var country = _country.Text.Trim();
        if (country.Length > 2) country = country[..2];
        return new GuardConfig
        {
            ProxyHost = _host.Text,
            ProxyPort = (int)_port.Value,
            ExpectedCountry = country,
            TimeZone = _zone.Text,
            NoProxy = _noProxy.Text.Trim(),
            ClaudePath = _claudePath.Text.Trim(),
            ProbeUrl = _probeUrl.Text.Trim(),
            ProbeIntervalSeconds = (int)_interval.Value,
            UseWindowsTerminal = _useWt.Checked,
            RecentFolders = _cfg.RecentFolders,
            Apps = _cfg.Apps,
        }.Normalize();
    }

    private void UpdateClock()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(_zone.Text.Trim());
            _zoneClock.Text = $"now {TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz):HH:mm} (UTC{FormatOffset(tz.GetUtcOffset(DateTimeOffset.UtcNow))})";
        }
        catch (Exception)
        {
            _zoneClock.Text = "unknown zone";
        }
    }

    private static string FormatOffset(TimeSpan o) => (o < TimeSpan.Zero ? "-" : "+") + o.ToString(@"hh\:mm");

    private void BrowseFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Project folder for Claude Code", UseDescriptionForTitle = true };
        if (Directory.Exists(_folder.Text)) dlg.InitialDirectory = _folder.Text;
        if (dlg.ShowDialog(this) == DialogResult.OK) _folder.Text = dlg.SelectedPath;
    }

    private void BrowseClaude()
    {
        using var dlg = new OpenFileDialog { Filter = "claude.exe|claude.exe|Programs|*.exe", Title = "Claude executable" };
        if (dlg.ShowDialog(this) == DialogResult.OK) _claudePath.Text = dlg.FileName;
    }

    private async Task<RouteState?> TestAsync()
    {
        var cfg = ReadValues();
        var errors = cfg.Validate();
        if (errors.Count > 0)
        {
            ShowResult(string.Join(Environment.NewLine, errors), Color.Firebrick);
            return null;
        }
        _test.Enabled = false;
        ShowResult($"Checking {cfg.ProbeUrl} via {cfg.ProxyUrl} ...", SystemColors.GrayText);
        try
        {
            var state = await RouteProbe.RunAsync(cfg);
            state.Save();
            LastProbe = state;
            ShowResult(state.Ok ? $"OK: {state.Summary}" : $"FAILED: {state.Error}",
                state.Ok ? Color.ForestGreen : Color.Firebrick);
            return state;
        }
        finally
        {
            _test.Enabled = true;
        }
    }

    private void ShowResult(string text, Color color)
    {
        _result.Text = text;
        _result.ForeColor = color;
    }

    private async Task OnPrimaryAsync(Button primary)
    {
        var cfg = ReadValues();
        var errors = cfg.Validate();
        if (_launchMode && !Directory.Exists(_folder.Text.Trim()))
            errors.Add("Project folder does not exist.");
        if (errors.Count > 0)
        {
            ShowResult(string.Join(Environment.NewLine, errors), Color.Firebrick);
            return;
        }

        if (_launchMode)
        {
            primary.Enabled = false;
            try
            {
                var state = await TestAsync();
                if (state == null) return;
                if (!state.Ok && !TrayApp.ConfirmUnsafeLaunch(this, state)) return;
                ChosenFolder = Path.GetFullPath(_folder.Text.Trim());
                cfg.AddRecent(ChosenFolder);
            }
            finally
            {
                primary.Enabled = true;
            }
        }

        cfg.Save();
        CopyInto(cfg, _cfg);
        DialogResult = DialogResult.OK;
        Close();
    }

    private static void CopyInto(GuardConfig from, GuardConfig to)
    {
        to.ProxyHost = from.ProxyHost;
        to.ProxyPort = from.ProxyPort;
        to.ExpectedCountry = from.ExpectedCountry;
        to.TimeZone = from.TimeZone;
        to.NoProxy = from.NoProxy;
        to.ClaudePath = from.ClaudePath;
        to.ProbeUrl = from.ProbeUrl;
        to.ProbeIntervalSeconds = from.ProbeIntervalSeconds;
        to.UseWindowsTerminal = from.UseWindowsTerminal;
        to.RecentFolders = from.RecentFolders;
        to.Apps = from.Apps;
    }
}
