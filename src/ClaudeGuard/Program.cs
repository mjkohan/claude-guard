namespace ClaudeGuard;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(true, @"Local\ClaudeGuardTray", out var first);
        if (!first)
        {
            MessageBox.Show("Claude Guard is already running (see the tray icon).", "Claude Guard",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
