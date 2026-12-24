using System.Globalization;

namespace Dedup.App;

/// <summary>Настройки по вкладкам. Меняется копия, в дело она идёт только по «Сохранить».</summary>
public static class SettingsDialog
{
    public static readonly string[] Tabs = ["Что искать", "Что не удалять", "Корзина", "Запуск", "Прочее", "Аккаунт", "Обновление"];

    public static void Show(Window owner, Shell shell) => Build(owner, shell, Autorun.HasTask(), Autorun.HasPythonTask()).ShowDialog();

    private static TextBox Box(string value, double width = 90) => new() { Text = value, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
    private static CheckBox Check(string text, bool on, string? note = null)
    {
        var body = Ui.Column(Ui.Text(text));
        if (note != null) body.Children.Add(Ui.Small(note));
        return new CheckBox { Content = body, IsChecked = on, Margin = new(0, 3, 0, 3) };
    }
    private static RadioButton Radio(string group, string text, bool on, string? note = null)
    {
        var body = Ui.Column(Ui.Text(text));
        if (note != null) body.Children.Add(Ui.Small(note));
        return new RadioButton { Content = body, IsChecked = on, GroupName = group, Margin = new(0, 3, 0, 3) };
    }

    private static string Num(double v) => v.ToString("0.##", CultureInfo.CurrentCulture);
    private static double Read(TextBox b, string name, double min, double max) =>
        double.TryParse(b.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max
            ? v : throw new FormatException($"«{name}»: нужно число от {Num(min)} до {Num(max)}.");

    /// <param name="task">задача Планировщика уже есть</param>
    /// <param name="python">версия на Python тоже запускается по расписанию</param>
    public static Window Build(Window owner, Shell shell, bool task, bool python)
    {
        Window w = null!;
        var s = shell.Cfg.Clone();

        // Что искать
        var types = new WrapPanel();
        foreach (var k in Kinds.All) types.Children.Add(new CheckBox { Content = k.Title(), Tag = k, IsChecked = s.Types.Contains(k), MinWidth = 160, FontSize = 14 });
        var exact = Radio("compare", "По ID файла", !s.Loose, "Точно и быстро: тот же файл, пересланный или отправленный снова из Telegram.");
        var loose = Radio("compare", "Ещё и по размеру", s.Loose, "Найдёт и файлы, загруженные заново. Видео сравниваются по размеру, длительности и превью; фото только если совпали размер, разрешение и превью.");
        var keep = new ComboBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var k in Enum.GetValues<Keep>()) keep.Items.Add(Settings.Name(k));
        keep.SelectedIndex = (int)s.Keep;
        var find = Ui.Column(Ui.Head("Какие сообщения сравнивать").With(bottom: 4), types, Ui.Head("Как сравнивать"), exact, loose, Ui.Head("Какую копию оставлять"), keep);

        // Что не удалять
        var caption = Check("Дубли со своей подписью", s.CaptionCheck, "Попадут в отчёт без отметки, чтобы не потерять текст.");
        var pinned = Check("Закреплённые", s.ProtectPinned);
        var replied = Check("Сообщения, на которые ответили", s.ProtectReplied);
        var reactions = Check("Сообщения с реакциями", s.ProtectReactions);
        var authors = Box(string.Join(", ", s.ProtectAuthors), double.NaN);
        authors.HorizontalAlignment = HorizontalAlignment.Stretch;
        var (max, share) = (Box($"{s.MaxDelete}"), Box(Num(s.MaxDupShare)));
        var protect = Ui.Column(Ui.Head("Никогда не удалять").With(bottom: 4), caption, pinned, replied, reactions, Ui.Field("Сообщения этих авторов", authors, 220), Ui.Small("@имена или номера через запятую."),
            Ui.Head("Стоп-кран"), Ui.Small("Если дублей подозрительно много, программа спросит второй раз, а без вас удалять не станет. 0 выключает.").With(bottom: 6),
            Ui.Field("Больше стольких за раз", max), Ui.Field("Больше такой доли группы, %", share));

        // Корзина
        var trashNow = Ui.Text("", 15, true);
        void Trash() => trashNow.Text = s.Trash == 0 ? "Выключена: удалённое не вернуть" : $"Канал «{shell.Engine.SavedChats?.ById(s.Trash)?.Name ?? $"{s.Trash}"}»";
        Trash();
        var create = Ui.Button("Создать канал", () =>
        {
            if (!Ui.Ask(w, "Создать в вашем аккаунте закрытый канал «Корзина дублей»?")) return;
            shell.Run("Создаю канал…", ct => shell.Engine.CreateTrash(ct), ok => { if (ok) { s.Trash = shell.Cfg.Trash; Trash(); } else Ui.Warn(w, shell.Window.LastLine); });
        });
        var trash = Ui.Column(Ui.Text("Перед удалением сообщение пересылается в ваш закрытый канал. Если пересылка не удалась, оно не удаляется.").With(bottom: 12), trashNow.With(bottom: 12),
            Ui.Row(create, Ui.Button("Выбрать канал…", () =>
            {
                if (ChatPicker.Pick(w, shell, "Канал для удалённого") is not { } c) return;
                if (c.Id == s.Chat) { Ui.Warn(w, "Это та же группа, где ищутся дубли."); return; }
                s.Trash = c.Id;
                Trash();
            }), Ui.Button("Выключить", () => { s.Trash = 0; Trash(); })));

        // Запуск
        var daily = Check("Проверять каждый день", task);
        var at = Box(s.AutoAt);
        var autoDelete = Check("И сразу удалять найденное", s.AutoDelete, "Стоп-кран действует: слишком много дублей без вас не удалится.");
        var notify = Check("Писать итог в «Избранное»", s.AutoNotify);
        var logon = Check("Наблюдать за новыми сообщениями с входа в Windows", Autorun.AtLogon, "Программа работает в трее.");
        var watchDelete = Check("При таком наблюдении сразу удалять новые дубли", s.WatchDelete);
        var remote = Check("Слушать команды из «Избранного» во время наблюдения", s.RemoteCommands, "Напишите себе «помощь», чтобы увидеть список.");
        var start = Ui.Column(Ui.Head("По расписанию").With(bottom: 4), daily, Ui.Field("Время (ЧЧ:ММ)", at), autoDelete, notify,
            Ui.Head("Вместе с Windows"), logon, watchDelete, remote);
        if (python) start.Children.Insert(1, Ui.Text("Версия на Python тоже запускается по расписанию, её задача не изменится. Выберите другое время, хотя бы на час позже.", 13, brush: "SystemFillColorCautionBrush").With(bottom: 6));

        // Прочее
        var (photo, video, similar) = (Box($"{s.PhotoHashDist}"), Box($"{s.VideoHashDist}"), Box($"{s.PhotoSimilarDist}"));
        var (groups, text) = (Box($"{s.MaxGroups}"), Box($"{s.TextMinLen}"));
        var premark = Check("Сразу отмечать похожие фото, кроме одного", s.SimilarPremark, "Удалятся, только если вы посмотрели их и сохранили отметки.");
        var (history, pause, recheck, every, font) = (Box(Num(s.HistoryWait)), Box(Num(s.DeleteWait)), Box(Num(s.RecheckHours)), Box(Num(s.WatchEvery)), Box(Num(s.LogFontSize)));
        var other = Ui.Column(Ui.Head("Точность").With(bottom: 4), Ui.Small("Насколько превью могут отличаться. Меньше число, строже сравнение.").With(bottom: 4),
            Ui.Field("Одинаковые фото (0–10)", photo), Ui.Field("Одинаковые видео (0–20)", video), Ui.Field("Похожие фото (0–7)", similar), premark,
            Ui.Field("Тексты не короче, знаков", text), Ui.Field("Групп в окне просмотра", groups),
            Ui.Head("Скорость"), Ui.Field("Пауза между запросами, с", history), Ui.Field("Пауза между удалениями, с", pause), Ui.Field("Не перепроверять, часов", recheck), Ui.Field("Наблюдение: раз в, с", every),
            Ui.Head("Окно"), Ui.Field("Размер шрифта журнала (10–30)", font));

        // Аккаунт
        var account = Ui.Column(Ui.Text("Вход в Telegram хранится рядом с программой, в файле telegram.session. Он даёт полный доступ к аккаунту: никому не передавайте этот файл.").With(bottom: 12),
            Ui.Row(Ui.Button("Войти заново…", () =>
            {
                if (!Ui.Ask(w, "Забыть текущий вход и войти заново? Понадобится код из Telegram.\n\nПрежний вход останется в списке устройств Telegram, его можно завершить там.")) return;
                w.Close();
                shell.LoginAgain();
            })),
            Ui.Small(s.PythonFolder == "" ? "" : $"Связана с версией на Python: {s.PythonFolder}. Пока та работает, здесь ничего не удаляется, чтобы не пропали обе копии."));

        // Обновление
        var autoUpdate = Check("Обновлять программу автоматически", s.AutoUpdate, "Новая версия ставится, когда программа свободна. Проверку и удаление она не прерывает, наблюдение после обновления продолжится само.");
        var checkedInfo = Ui.Text("");
        Button check = null!;
        check = Ui.Button("Проверить сейчас", async () =>
        {
            check.IsEnabled = false;
            checkedInfo.Text = "Проверяю…";
            await shell.CheckUpdate(text => checkedInfo.Text = text);
            if (shell.NewVersion != null && shell.UpdateWanted) checkedInfo.Text += "\nПока открыты настройки, она не установится.";
            check.IsEnabled = true;
        });
        var update = Ui.Column(Ui.Text($"Установлена версия {Program.Version}.").With(bottom: 8), autoUpdate, Ui.Row(check).With(top: 10), checkedInfo.With(top: 2));

        bool Save()
        {
            try
            {
                s.Types = [.. types.Children.Cast<CheckBox>().Where(c => c.IsChecked == true).Select(c => (Kind)c.Tag)];
                if (s.Types.Count == 0) throw new FormatException("Отметьте хотя бы один тип сообщений.");
                (s.Loose, s.Keep) = (loose.IsChecked == true, (Keep)keep.SelectedIndex);
                (s.CaptionCheck, s.ProtectPinned, s.ProtectReplied, s.ProtectReactions) = (caption.IsChecked == true, pinned.IsChecked == true, replied.IsChecked == true, reactions.IsChecked == true);
                s.ProtectAuthors = [.. authors.Text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)];
                (s.MaxDelete, s.MaxDupShare) = ((int)Read(max, "Больше стольких за раз", 0, 1_000_000), Read(share, "Больше такой доли группы", 0, 100));
                (s.PhotoHashDist, s.VideoHashDist, s.PhotoSimilarDist) = ((int)Read(photo, "Одинаковые фото", 0, 10), (int)Read(video, "Одинаковые видео", 0, 20), (int)Read(similar, "Похожие фото", 0, 7));
                (s.MaxGroups, s.TextMinLen, s.SimilarPremark) = ((int)Read(groups, "Групп в окне просмотра", 1, 5000), (int)Read(text, "Тексты не короче", 1, 4096), premark.IsChecked == true);
                (s.HistoryWait, s.DeleteWait) = (Read(history, "Пауза между запросами", 0, 60), Read(pause, "Пауза между удалениями", 0, 60));
                (s.RecheckHours, s.WatchEvery) = (Read(recheck, "Не перепроверять", 0, 8760), Read(every, "Наблюдение: раз в", 5, 86400));
                s.AutoUpdate = autoUpdate.IsChecked == true;
                s.LogFontSize = Read(font, "Размер шрифта журнала", 10, 30);
                (s.AutoDelete, s.AutoNotify, s.WatchDelete, s.RemoteCommands) = (autoDelete.IsChecked == true, notify.IsChecked == true, watchDelete.IsChecked == true, remote.IsChecked == true);
                if (!TimeOnly.TryParseExact(at.Text.Trim(), ["HH:mm", "H:mm"], out var time)) throw new FormatException("Время нужно в виде 14:00.");
                s.AutoAt = time.ToString("HH:mm");
                if ((s.AutoDelete && daily.IsChecked == true && !shell.Cfg.AutoDelete || s.WatchDelete && logon.IsChecked == true && !shell.Cfg.WatchDelete)
                    && !Ui.Ask(w, "Программа будет сама удалять дубли без вопросов" + (s.Trash == 0 ? ", а корзина выключена, вернуть удалённое будет нельзя" : "") + ". Включить?")) return false;
                var (ok, why) = daily.IsChecked == true ? Autorun.Daily(time) : task ? Autorun.RemoveTask() : (true, "");
                if (!ok) { Ui.Warn(w, "Планировщик Windows не принял задачу: " + why); return false; }
                if (Autorun.AtLogon != (logon.IsChecked == true)) Autorun.AtLogon = logon.IsChecked == true;
                shell.Apply(s);
                return true;
            }
            catch (Exception e) when (e is FormatException or SaveException or IOException or UnauthorizedAccessException) { Ui.Warn(w, e.Message); return false; }
        }

        var tabs = new TabControl();
        foreach (var (name, body) in Tabs.Zip((UIElement[])[find, protect, trash, start, other, account, update]))
            tabs.Items.Add(new TabItem { Header = name, Content = Ui.Scroll(new Border { Child = body, Padding = new(4, 14, 0, 8) }) });
        var save = Ui.Button("Сохранить", () => { if (Save()) w.Close(); }, true);
        return w = Ui.Dialog(owner, "Настройки", 720, 640, tabs, save, Ui.Button("Отмена", () => w.Close()));
    }
}
