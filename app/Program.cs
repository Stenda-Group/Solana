namespace Solana;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Solana.exe --self-test <report file>: checks the settings editor, the launch lines and the updater
        // on throw-away folders, then exits (0 when everything holds).
        if (args.Length == 2 && args[0] == "--self-test") return SelfTest.Run(args[1]);

        // SOLANA_APP_FOLDER: a trial instance with its own preferences, beside the one already open.
        string? trial = Environment.GetEnvironmentVariable("SOLANA_APP_FOLDER");
        if (!string.IsNullOrWhiteSpace(trial)) AppSettings.AppFolder = Path.GetFullPath(trial);
        using var instance = new Mutex(true, @"Local\Solana" + (trial == null ? "" : "-trial"), out bool first);
        if (!first) return 0;  // already open
        ApplicationConfiguration.Initialize();
        // A newer Solana on its site replaces this one before the window opens (SelfUpdate); not a trial instance.
        if (trial == null && SelfUpdate.Run(args, instance.Dispose)) return 0;
        Application.Run(new MainWindow());
        return 0;
    }
}
