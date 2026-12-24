namespace Dedup.App;

/// <summary>Одно поле и «OK».</summary>
public static class InputDialog
{
    /// <param name="check">null — всё верно, иначе что не так</param>
    public static string? Ask(Window owner, string title, string text, string value = "", string? note = null, bool secret = false, Func<string, string?>? check = null)
    {
        string? result = null;
        var (w, _) = Build(owner, title, text, value, note, secret, check, s => result = s);
        w.ShowDialog();
        return result;
    }

    public static (Window Window, Button Ok) Build(Window owner, string title, string text, string value, string? note, bool secret, Func<string, string?>? check, Action<string> done)
    {
        Window w = null!;
        var box = new TextBox { Text = value, FontSize = 16 };
        var hidden = new PasswordBox { FontSize = 16 };
        var error = Ui.Text("", 13, brush: "SystemFillColorCriticalBrush");
        var ok = Ui.Button("OK", () =>
        {
            var s = secret ? hidden.Password : box.Text.Trim();
            error.Text = s == "" ? "Поле пустое." : check?.Invoke(s) ?? "";
            if (error.Text != "") return;
            done(s);
            w.Close();
        }, true);
        ok.IsDefault = true;
        FrameworkElement field = secret ? hidden : box;
        var body = Ui.Column(Ui.Text(text).With(bottom: 8), field, error.With(top: 6));
        if (note != null) body.Children.Insert(1, Ui.Text(note, 13, brush: "TextFillColorSecondaryBrush").With(bottom: 8));
        w = Ui.Dialog(owner, title, 460, double.NaN, body, ok, Ui.Button("Отмена", () => w.Close()));
        w.Loaded += (_, _) => { field.Focus(); box.SelectAll(); };
        return (w, ok);
    }
}

public static class LoginDialog
{
    private static (string Text, string Note) Words(string what) => what switch
    {
        "phone_number" => ("Номер телефона вашего аккаунта Telegram", "Вместе с кодом страны, например +79001234567. Номер и код уходят только в Telegram."),
        "verification_code" => ("Код из Telegram", "Telegram прислал его в приложение на другом вашем устройстве, а если его нет, то в SMS."),
        _ => ("Облачный пароль", "У аккаунта включена двухэтапная проверка. Это пароль, который вы сами задали в Telegram."),
    };

    public static string? Ask(Window owner, string what, int attempt)
    {
        var (text, note) = Words(what);
        return InputDialog.Ask(owner, "Вход в Telegram", text, note: (attempt > 1 ? "Не подошло, попробуйте ещё раз.\n" : "") + note, secret: what == "password");
    }
}

/// <summary>Первый запуск: перенести настройки из версии на Python или ввести ключи.</summary>
public static class SetupDialog
{
    public static Settings? Show(Window owner, string dir, Settings cfg)
    {
        Settings? result = null;
        Build(owner, cfg, PythonLink.Find(dir), s => result = s).ShowDialog();
        return result;
    }

    public static Window Build(Window owner, Settings cfg, string? python, Action<Settings> done)
    {
        Window w = null!;
        void Import(string folder)
        {
            if (Path.GetFullPath(folder).TrimEnd('\\').Equals(Program.Dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) { Ui.Warn(w, "Эта программа лежит в папке версии на Python. Переложите TelegramDedup.exe в отдельную папку: у программ свои базы."); return; }
            try
            {
                var s = PythonLink.ReadSettings(folder);
                if (s.ApiId == 0 || s.ApiHash == "") { Ui.Warn(w, "В config.ini этой папки нет api_id и api_hash."); return; }
                using (PythonLink.Hold(folder)) { }   // открыта — её данные сейчас не скопировать
                done(s);
                w.Close();
            }
            catch (PythonBusyException) { Ui.Warn(w, "Сейчас версия на Python открыта или работает. Закройте её и нажмите ещё раз."); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or BrokenFileException) { Ui.Warn(w, $"Не удалось прочитать настройки: {e.Message}"); }
        }

        void Choose()
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Папка версии на Python (в ней лежит config.ini)" };
            if (d.ShowDialog(w) != true) return;
            if (PythonLink.Looks(d.FolderName)) Import(d.FolderName);
            else Ui.Warn(w, "В этой папке нет версии на Python (нужны tg_dedup.py и config.ini).");
        }

        var id = new TextBox { Text = cfg.ApiId == 0 ? "" : $"{cfg.ApiId}" };
        var hash = new PasswordBox();
        var ok = Ui.Button("Продолжить", () =>
        {
            if (!int.TryParse(id.Text.Trim(), out var n) || n <= 0) { Ui.Warn(w, "api_id — это число."); return; }
            var h = hash.Password.Trim();
            if (h.Length != 32 || !h.All(char.IsAsciiHexDigit)) { Ui.Warn(w, "api_hash — это 32 знака: цифры и буквы a–f."); return; }
            var s = cfg.Clone();
            (s.ApiId, s.ApiHash) = (n, h);
            done(s);
            w.Close();
        }, python == null);

        var first = Ui.Column(Ui.Text(python != null ? "Версия на Python уже настроена" : "Есть настроенная версия на Python?", 15, true).With(bottom: 4),
            Ui.Text("Перенесу ключи, выбранную группу, правила, корзину и всё, что уже известно о сообщениях: читать группу заново не придётся. Сама та версия не изменится и останется рабочей.").With(bottom: 10));
        if (python != null)
        {
            first.Children.Add(Ui.Small("Нашёл рядом: " + python).With(bottom: 8));
            first.Children.Add(Ui.Row(Ui.Button("Перенести настройки", () => Import(python), true), Ui.Button("Другая папка…", Choose)));
        }
        else first.Children.Add(Ui.Row(Ui.Button("Выбрать папку…", Choose)));

        var second = Ui.Column(Ui.Text("Или ввести ключи вручную", 15, true).With(bottom: 4),
            Ui.Text("Их выдаёт Telegram в разделе API development tools на странице:"), Ui.Link("my.telegram.org", "https://my.telegram.org").With(bottom: 6),
            Ui.Field("api_id", id, 90), Ui.Field("api_hash", hash, 90));
        w = Ui.Dialog(owner, "Первый запуск", 560, double.NaN, Ui.Column(Ui.Card(first).With(bottom: 12), Ui.Card(second)), ok, Ui.Button("Отмена", () => w.Close()));
        return w;
    }
}

/// <summary>Список групп и каналов с поиском.</summary>
public static class ChatPicker
{
    public static SavedChat? Pick(Window owner, Shell shell, string title)
    {
        SavedChat? result = null;
        Build(owner, shell, title, c => result = c).ShowDialog();
        return result;
    }

    public static Window Build(Window owner, Shell shell, string title, Action<SavedChat> done)
    {
        Window w = null!;
        var box = new TextBox();
        var list = new ListBox();
        var info = Ui.Small("");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        Button refresh = null!;
        refresh = Ui.Button("Обновить список", () => Load(true), tip: "Загрузить список групп и каналов из Telegram");
        var ok = Ui.Button("Выбрать", Accept, true);
        ok.IsDefault = true;

        void Accept()
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not SavedChat chat) { info.Text = "Выберите группу или канал в списке."; return; }
            done(chat);
            w.Close();
        }

        void Fill()
        {
            list.Items.Clear();
            if (shell.Engine.SavedChats is not { } all) return;
            var text = box.Text.Trim();
            foreach (var c in all.Chats.Where(c => text == "" || c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)))
            {
                var kind = Ui.Small(c.KindName);
                DockPanel.SetDock(kind, Dock.Right);
                var name = Ui.Text(c.Name);
                (name.TextTrimming, name.TextWrapping) = (TextTrimming.CharacterEllipsis, TextWrapping.NoWrap);
                var item = new ListBoxItem { Tag = c, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = new DockPanel { Children = { kind, name } } };
                item.MouseDoubleClick += (_, _) => { item.IsSelected = true; Accept(); };
                list.Items.Add(item);
            }
            info.Text = $"Показано: {list.Items.Count} из {all.Chats.Count}. Список от {all.Saved:dd.MM.yyyy HH:mm}.";
            if (list.Items.Count == 1) list.SelectedIndex = 0;
        }

        void Load(bool again)
        {
            refresh.IsEnabled = false;
            info.Text = "Загружаю список из Telegram, это может занять несколько минут…";
            shell.Run("Загружаю список групп…", ct => shell.Engine.Chats(again, ct), good =>
            {
                refresh.IsEnabled = true;
                Fill();
                if (!good) info.Text = "Список не загрузился: " + shell.Window.LastLine;
            });
        }

        box.TextChanged += (_, _) => Fill();
        var bottom = new DockPanel { Margin = new(0, 8, 0, 0) };
        DockPanel.SetDock(refresh, Dock.Right);
        refresh.Margin = new(8, 0, 0, 0);
        bottom.Children.Add(refresh);
        bottom.Children.Add(info);
        var body = new DockPanel();
        foreach (var (e, d) in ((FrameworkElement, Dock)[])[(Ui.Small("Поиск по названию").With(bottom: 4), Dock.Top), (box.With(bottom: 10), Dock.Top), (bottom, Dock.Bottom)]) { DockPanel.SetDock(e, d); body.Children.Add(e); }
        body.Children.Add(list);
        w = Ui.Dialog(owner, title, 620, 600, body, ok, Ui.Button("Отмена", () => w.Close()));
        Fill();
        w.Loaded += (_, _) =>
        {
            box.Focus();
            if (shell.Engine.SavedChats == null) Load(false);
        };
        return w;
    }
}

/// <summary>Вопрос перед удалением: сколько, и несколько случайных пар, чтобы сравнить своими глазами.</summary>
public static class QuestionDialog
{
    public static bool Ask(Window owner, Question q)
    {
        var yes = false;
        Build(owner, q, () => yes = true).ShowDialog();
        return yes;
    }

    public static Window Build(Window owner, Question q, Action yes)
    {
        Window w = null!;
        var ok = Ui.Button(q.Yes, () => { yes(); w.Close(); }, !q.Alarm);
        var no = Ui.Button("Отмена", () => w.Close());
        no.IsDefault = true;   // Enter ничего не удаляет
        var body = Ui.Column(Ui.Text(q.Text, 15));
        if (q.Pairs.Count > 0)
        {
            body.Children.Add(Ui.Text("Откройте несколько пар и сравните, что это одно и то же:", 14, true).With(top: 14, bottom: 4));
            foreach (var (keep, delete) in q.Pairs)
                body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 3, 0, 3), Children = { Link("оставить", keep), Link("удалить", delete) } });
        }
        if (q.Alarm)
        {
            var sure = new CheckBox { Content = "Да, пары проверены", FontSize = 14, Margin = new(0, 14, 0, 0) };
            ok.IsEnabled = false;
            sure.Click += (_, _) => ok.IsEnabled = sure.IsChecked == true;
            body.Children.Add(sure);
        }
        w = Ui.Dialog(owner, q.Title, 560, double.NaN, body, ok, no);
        w.Loaded += (_, _) => no.Focus();
        return w;
    }

    private static StackPanel Link(string word, string url)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Width = 250, Children = { Ui.Small(word + " ") } };
        p.Children.Add(url.StartsWith("https://") ? Ui.Link(url[(url.IndexOf("t.me/") + 5)..], url) : Ui.Small("ссылки нет"));
        return p;
    }
}

/// <summary>Текст, который можно выделить и скопировать.</summary>
public static class TextDialog
{
    public static Window Build(Window owner, string title, string text)
    {
        Window w = null!;
        var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
        var ok = Ui.Button("Закрыть", () => w.Close(), true);
        ok.IsDefault = true;
        return w = Ui.Dialog(owner, title, 520, 600, box, ok);
    }
}

/// <summary>Наблюдение: только записывать или сразу удалять.</summary>
public static class WatchDialog
{
    public static bool? Ask(Window owner, Settings cfg, string? trash)
    {
        bool? result = null;
        Build(owner, cfg, trash, d => result = d).ShowDialog();
        return result;
    }

    public static Window Build(Window owner, Settings cfg, string? trash, Action<bool> done)
    {
        Window w = null!;
        var only = new RadioButton { Content = "Только записывать найденное", IsChecked = !cfg.WatchDelete, FontSize = 14 };
        var delete = new RadioButton { Content = "Сразу удалять новые дубли", IsChecked = cfg.WatchDelete, FontSize = 14 };
        var ok = Ui.Button("Начать", () => { done(delete.IsChecked == true); w.Close(); }, true);
        return w = Ui.Dialog(owner, "Наблюдение за новыми сообщениями", 540, double.NaN, Ui.Column(
            Ui.Text($"Программа будет каждые {cfg.WatchEvery:0.#} с проверять новые сообщения, пока вы не нажмёте «Стоп». Окно можно закрыть, она останется в трее.").With(bottom: 10),
            only, Ui.Small("Группа не меняется. Начните с этого и посмотрите журнал.").With(left: 28, bottom: 8),
            delete, Ui.Small(trash != null ? $"Копии останутся в канале «{trash}»." : "Корзина выключена, вернуть удалённое будет нельзя.").With(left: 28)), ok, Ui.Button("Отмена", () => w.Close()));
    }
}
