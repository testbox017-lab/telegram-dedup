namespace Dedup.App;

public static class Program
{
    public const string Title = "Дубликаты в Telegram";
    public static string Version => typeof(Program).Assembly.GetName().Version!.ToString(3);

    /// <summary>Ветка updates открытого хранилища: только готовый .exe и update.json. Переменная среды — для проверки обновления.</summary>
    public static string UpdateSource => Environment.GetEnvironmentVariable("DEDUP_UPDATE_SOURCE")
        ?? "https://raw.githubusercontent.com/testbox017-lab/telegram-dedup/updates/";

    /// <summary>Папка, где лежит .exe: рядом с ним все файлы программы.</summary>
    public static string Dir => Path.GetDirectoryName(Environment.ProcessPath)!;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--selftest", var report]) return SelfTest.Run(report);

        var auto = args.Contains("--auto");
        var log = new LogFile(Path.Combine(Dir, "dedup.log"));
        if (args is ["--install", var pid, .. var restart]) return Install.Run(int.Parse(pid), restart, log);
        // Имя зависит от папки: копии в разных папках — разные программы со своими настройками
        var name = @"Local\TelegramDedup-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Dir.ToLowerInvariant())))[..16];
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, name, out var first);
        using var tick = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-auto");
        if (!first)
        {
            if (!args.Contains("--watch")) (auto ? tick : show).Set();   // уже открытая программа покажет окно или сама выполнит запуск по расписанию
            return 2;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => log.Write("Сбой: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { log.Write("Сбой в фоне: " + e.Exception); e.SetObserved(); };
        var app = NewApp();
        app.DispatcherUnhandledException += (_, e) =>
        {
            log.Write("Сбой окна: " + e.Exception);
            e.Handled = true;   // идущая работа важнее одного окна
            MessageBox.Show($"Ошибка: {e.Exception.Message}\n\nПодробности в файле dedup.log.", Title);
        };
        Shell shell;
        try { shell = new Shell(Dir, log); }
        catch (Exception e) when (e is BrokenFileException or SaveException or IOException or UnauthorizedAccessException)
        {
            log.Write("Запуск: " + e.Message);
            if (!auto) MessageBox.Show(e.Message, Title);
            return 1;
        }
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(shell.ShowWindow), null, -1, false);
        var wait2 = ThreadPool.RegisterWaitForSingleObject(tick, (_, _) => app.Dispatcher.BeginInvoke(shell.AutoWhileOpen), null, -1, false);
        app.SessionEnding += (_, _) => shell.Quit(install: false);   // выключение ПК: сделанное уже записано, а замену .exe могут прервать
        app.Startup += (_, _) => shell.Start(args);
        var code = app.Run();
        wait.Unregister(null);
        wait2.Unregister(null);
        return code;
    }

    public static Application NewApp() => new() { ThemeMode = ThemeMode.System, ShutdownMode = ShutdownMode.OnExplicitShutdown };
}
