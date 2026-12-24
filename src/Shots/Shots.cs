// Снимки всех окон с выдуманными данными: Shots.exe папка. Telegram не нужен.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dedup.App;

internal static class Shots
{
    [STAThread]
    private static void Main(string[] args)
    {
        var dir = args[0];
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "task.xml"), Autorun.Xml(new(14, 0), Path.Combine(AppContext.BaseDirectory, "Папка & имя.exe")), System.Text.Encoding.Unicode);
        var app = Program.NewApp();
        app.DispatcherUnhandledException += (_, e) => { e.Handled = true; File.AppendAllText(Path.Combine(dir, "error.txt"), e.Exception + "\n"); };
        app.Startup += async (_, _) =>
        {
            try { foreach (var dark in new[] { false, true }) { app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light; await All(dir, dark ? "dark-" : ""); } }
            catch (Exception e) { File.AppendAllText(Path.Combine(dir, "error.txt"), e + "\n"); }
            app.Shutdown();
        };
        app.Run();
    }

    private static async Task All(string dir, string prefix)
    {
        var data = Directory.CreateTempSubdirectory("shots").FullName;
        string[] names = ["Новости города", "Книги и статьи", "Рецепты на каждый день", "Чат соседей", "Фотографии природы с очень длинным названием, которое не помещается в строку 🌲", "Клуб путешественников"];
        var list = new ChatList { Saved = new(2026, 12, 24, 10, 0, 0) };
        list.Chats.Add(new(-1000000000009, "Корзина дублей", ChatKind.Channel, 9, 1));
        for (var i = 0; i < 180; i++) list.Chats.Add(new(-1000000000100 - i, i < names.Length ? names[i] : $"{names[i % names.Length]} {i}", i % 2 == 0 ? ChatKind.Channel : ChatKind.Supergroup, 100 + i, 1));
        list.Save(Path.Combine(data, "chats_cache.json"));
        var chat = new Chat(104, ChatKind.Supergroup, names[4], 1);
        var cfg = new Settings { ApiId = 1, ApiHash = "x", Chat = chat.Id, Types = [.. Kinds.All], Trash = -1000000000009, PythonFolder = @"D:\Программы\Dedup", SimilarPremark = true };

        var report = new Table(Path.Combine(data, $"duplicates_report_{chat.Id}.csv"), "Тип", "ID дубля", "Дата", "Размер, МБ", "Длительность, с", "ID оригинала", "Ссылка на оригинал", "Ссылка на дубль", "Имя файла", "Подпись", "Удалить");
        for (var i = 0; i < 700; i++)
        {
            var orig = 1000 + i / 3 * 10;
            var why = i % 7 == 3 ? Planned.OwnCaption : i % 11 == 5 ? "часть альбома (повторяется не весь альбом)" : "";
            report.Rows.Add([i % 6 < 3 ? "фото" : "видео", $"{50000 + i}", "2026-12-23 18:05", i % 6 < 3 ? "0,21" : "14,80", "0", $"{orig}", chat.Link(orig), chat.Link(50000 + i), i % 6 < 3 ? "" : "Поездка в горы, день второй.mp4", why, why == "" ? "да" : ""]);
        }
        report.Save(_ => { });
        var alike = new Table(Path.Combine(data, $"similar_{chat.Id}.csv"), "Группа", "ID сообщения", "Дата", "Размер, МБ", "Длительность, с", "Имя файла", "Ссылка", "Удалить");
        for (var i = 0; i < 50; i++) alike.Rows.Add([$"{i / 2 + 1}", $"{70000 + i}", "2026-12-20 09:12", "0,34", "0", "", chat.Link(70000 + i), i % 2 == 1 ? Table.Auto : ""]);
        alike.Save(_ => { });

        var shell = new Shell(data, new NoTelegram(), cfg, chat);
        var main = shell.Window;
        main.Show();
        foreach (var s in (string[])["Вход выполнен: Тест.", $"Проверка: «{chat.Title}». Сравнение по ID файла, оставляю самую раннюю копию.", "Известно файлов: 210400, просмотрено до сообщения № 390000. Читаю новые…",
            "Новых сообщений: 81240, новых файлов: 64105 (за 14 мин 05 с).", "Проверяю, на месте ли дубли и их оригиналы: 1284.", "Сообщений выбранных типов: 429315.", "  фото: 240118, из них дублей 512", "  видео: 189197, из них дублей 188",
            "Дублей к удалению: 565 (~1.9 ГБ).", "Не отмечены: 100 со своей подписью, чтобы не потерять текст."]) shell.Say(s);
        main.EndJob();
        await Take(main, dir, prefix + "1-main", close: false);
        shell.Run("Проверка…", ct => Task.Delay(-1, ct));
        shell.Progress(0.42, "Прочитано новых сообщений: 34100, файлов: 27012 (42 %, осталось ~8 мин 10 с)");
        await Take(main, dir, prefix + "2-running", close: false);
        (main.Width, main.Height) = (main.MinWidth, main.MinHeight);
        shell.NewVersion = new("1.2.0", "a.exe", "");
        main.Refresh();
        await Take(main, dir, prefix + "2-smallest", close: false);
        shell.NewVersion = null;
        (main.Width, main.Height) = (900, 720);
        shell.Stop();
        await Task.Delay(200);
        await Take(SetupDialog.Build(main, new(), @"D:\Программы\Dedup", _ => { }), dir, prefix + "3-setup");
        await Take(InputDialog.Build(main, "Вход в Telegram", "Код из Telegram", "", "Telegram прислал его в приложение на другом вашем устройстве.", false, null, _ => { }).Window, dir, prefix + "4-login");
        await Take(ChatPicker.Build(main, shell, "Где искать дубли", _ => { }), dir, prefix + "5-picker");
        await Take(ReviewDialog.Build(main, shell, shell.Engine.ReviewReport(chat)!, Pictures), dir, prefix + "6-review", wait: 1500);
        await Take(ReviewDialog.Build(main, shell, shell.Engine.ReviewSimilar(chat)!, Pictures), dir, prefix + "6-similar", wait: 1500);
        var pairs = Enumerable.Range(0, 10).Select(i => (chat.Link(1000 + i * 10), chat.Link(50000 + i * 3))).ToList();
        await Take(QuestionDialog.Build(main, new("Удаление дублей", $"Удалить 565 сообщений из «{chat.Title}» у всех участников?\nКопии останутся в канале «Корзина дублей», оттуда их можно вернуть.", "Удалить", pairs), () => { }), dir, prefix + "7-question");
        await Take(QuestionDialog.Build(main, new("Стоп-кран", "Это намного больше обычного: к удалению 5200, это больше предела 2000.\nВы открыли несколько пар и убедились, что это одно и то же?", "Да, удалить все 5200", pairs, true), () => { }), dir, prefix + "7-alarm");
        await Take(WatchDialog.Build(main, cfg, "Корзина дублей", _ => { }), dir, prefix + "8-watch");
        await Take(TextDialog.Build(main, "Сводка удалённого", Stats.Summary(data, chat.Id, chat.Title, DateTime.Now)), dir, prefix + "8-summary");
        for (var i = 0; i < SettingsDialog.Tabs.Length; i++)
        {
            var w = SettingsDialog.Build(main, shell, true, true);
            ((TabControl)((DockPanel)w.Content).Children[1]).SelectedIndex = i;
            await Take(w, dir, $"{prefix}9-settings{i + 1}");
        }
        main.Hide();
    }

    /// <summary>Нарисованные «фотографии»: у одинаковых дублей одна и та же картинка.</summary>
    private static Task Pictures(IReadOnlyList<int> ids, Action<int, byte[]?, bool> show, CancellationToken ct)
    {
        foreach (var id in ids)
        {
            var group = id >= 70000 ? (id - 70000) / 2 : id >= 50000 ? (id - 50000) / 3 : (id - 1000) / 10;
            if (group % 6 == 5) { show(id, null, group % 12 == 5); continue; }
            const int W = 320, H = 240;
            var (r, px) = (new Random(group + 7), new byte[W * H * 3]);
            var (a, b, hill) = (new byte[3], new byte[3], r.Next(90, 180));
            r.NextBytes(a);
            r.NextBytes(b);
            for (var y = 0; y < H; y++)
                for (var x = 0; x < W; x++)
                    for (var c = 0; c < 3; c++)
                        px[(y * W + x) * 3 + c] = y > hill + 30 * Math.Sin(x / (20.0 + group % 5 * 8)) ? (byte)(b[c] / 2) : (byte)(a[c] * (H - y / 2) / H);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgr24, null, px, W * 3)) } };
            using var m = new MemoryStream();
            png.Save(m);
            show(id, m.ToArray(), false);
        }
        return Task.CompletedTask;
    }

    private static async Task Take(Window w, string dir, string name, bool close = true, int wait = 350)
    {
        if (!w.IsVisible) w.Show();
        await Task.Delay(wait);
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)w.Content;
        var (cx, cy) = ((int)w.ActualWidth, (int)w.ActualHeight);
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.DrawRectangle(new SolidColorBrush(Application.Current.ThemeMode == ThemeMode.Dark ? Color.FromRgb(32, 32, 32) : Color.FromRgb(243, 243, 243)), null, new(0, 0, cx, cy));
            d.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, cx, cy) }, null, new(root.Margin.Left, root.Margin.Top, cx, cy));
        }
        var bmp = new RenderTargetBitmap(cx, cy, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        using (var f = File.Create(Path.Combine(dir, name + ".png"))) png.Save(f);
        if (close) w.Close();
    }
}
