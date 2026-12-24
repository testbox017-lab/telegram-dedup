using System.Diagnostics;
using System.Text;

namespace Dedup.App;

/// <summary>Главное окно: группа, действия, ход работы и журнал.</summary>
public sealed class MainWindow : Window
{
    private const int MaxLines = 2000;
    private readonly Shell _shell;
    private readonly TextBlock _chat = Ui.Text("", 18, true), _info = Ui.Small(""), _rules = Ui.Small(""), _status = Ui.Text(""), _news = Ui.Text("");
    private readonly Border _newsCard;
    private readonly ProgressBar _bar = new() { Maximum = 1, Height = 6 };
    private readonly TextBox _logBox = new()
    {
        IsReadOnly = true, IsUndoEnabled = false, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalContentAlignment = VerticalAlignment.Top, MinHeight = 120,
    };
    private readonly Queue<string> _lines = new();
    private readonly Button _login, _update, _stop, _look, _delete;
    private readonly MenuItem _lookSimilar, _deleteSimilar, _openReport;
    private readonly List<Control> _needChat = [], _needReady = [];
    private (string Path, DateTime At, int Count) _pending;

    /// <summary>Последнее сказанное, даже если в журнале оно ещё не показалось.</summary>
    public string LastLine { get; set; } = "";

    public MainWindow(Shell shell)
    {
        _shell = shell;
        (Title, Width, Height, MinWidth, MinHeight) = ($"{Program.Title} {Program.Version}", 900, 720, 760, 520);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Button B(List<Control>? group, string text, Action click, bool accent = false, string? tip = null)
        {
            var b = Ui.Button(text, click, accent, tip);
            ToolTipService.SetShowOnDisabled(b, true);
            group?.Add(b);
            return b;
        }

        MenuItem M(List<Control>? group, string text, Action click, string? tip = null)
        {
            var m = new MenuItem { Header = text, ToolTip = tip };
            ToolTipService.SetShowOnDisabled(m, true);
            m.Click += (_, _) => click();
            group?.Add(m);
            return m;
        }

        foreach (var t in (TextBlock[])[_chat, _info]) (t.TextTrimming, t.TextWrapping) = (TextTrimming.CharacterEllipsis, TextWrapping.NoWrap);
        var pick = B(_needReady, "Выбрать…", Pick);
        pick.Margin = new(12, 0, 0, 0);
        var card = new DockPanel();
        DockPanel.SetDock(pick, Dock.Right);
        card.Children.Add(pick);
        card.Children.Add(Ui.Column(_chat.With(bottom: 2), _info));

        _login = B(null, "Войти в Telegram", _shell.AskKeysAndConnect, true);
        _update = B(null, "Обновить", _shell.UpdateNow, true);
        _look = B(_needChat, "Посмотреть найденное", () => Look(false), tip: "Картинки оригиналов и дублей. Здесь можно снять отметку с того, что нужно оставить");
        _delete = B(_needChat, "Удалить дубли…", () => _shell.Work("Удаление дублей…", (c, ct) => _shell.Engine.DeleteReport(c, _shell.Ask, ct)), tip: "Удаляет то, что отмечено в последнем отчёте. Сначала сверит каждую пару и спросит");
        _stop = B(null, "Стоп", () => { _shell.Stop(); SetStatus("Останавливаю: жду ответа Telegram…"); });
        _lookSimilar = M(_needChat, "Посмотреть похожие фото", () => Look(true));
        _deleteSimilar = M(_needChat, "Удалить отмеченные похожие…", () => _shell.Work("Удаление похожих…", (c, ct) => _shell.Engine.DeleteSimilar(c, _shell.Ask, ct)));
        _openReport = M(null, "Открыть отчёт таблицей", () => { if (_shell.Chat is { } c && _shell.Engine.Report(c.Id) is { } t) Open(t.Path); });
        var menu = new ContextMenu();
        foreach (var item in (Control[])[
            M(_needChat, "Наблюдать за новыми сообщениями…", Watch, "Находит дубли сразу, как только они появляются"),
            M(_needChat, "Сравнить с другой группой…", Cross, "Удалить здесь то, что уже есть в другой группе"),
            M(_needChat, "Проверить всё заново", () => _shell.Work("Проверка заново…", (c, ct) => _shell.Engine.Check(c, true, ct)), "Прочитать всю историю группы ещё раз. В большой группе это часы"),
            new Separator(),
            M(_needChat, "Найти похожие фото", () => _shell.Work("Поиск похожих…", (c, ct) => _shell.Engine.FindSimilar(c, ct), ok => { if (ok && _shell.Engine.ReviewSimilar(_shell.Chat!) is { Groups.Count: > 0 } && IsVisible) Look(true); })),
            _lookSimilar, _deleteSimilar,
            new Separator(),
            M(_needChat, "Вернуть из корзины…", Restore), M(null, "Сводка удалённого", Summary), _openReport, M(null, "Открыть файл журнала", () => Open(_shell.LogPath))]) menu.Items.Add(item);
        Button more = null!;
        more = B(null, "Ещё ▾", () =>
        {
            (menu.PlacementTarget, menu.Placement) = (more, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            menu.IsOpen = true;
        });
        var newsRow = new DockPanel();
        DockPanel.SetDock(_update, Dock.Right);
        newsRow.Children.Add(_update.With(left: 12));
        newsRow.Children.Add(_news);
        _newsCard = Ui.Card(newsRow).With(bottom: 12);
        _newsCard.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        // Шрифт строки заголовка задаёт Windows, поэтому крупное название — в самом окне
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        var version = Ui.Text($"версия {Program.Version}", 14, brush: "TextFillColorSecondaryBrush");
        version.VerticalAlignment = VerticalAlignment.Bottom;
        head.Children.Add(Ui.Text(Program.Title, 24, true));
        head.Children.Add(version.With(left: 12, bottom: 4));
        var actions = new DockPanel();
        var side = Ui.Row(more, B(_needReady, "Настройки…", () => SettingsDialog.Show(this, _shell)).With(bottom: 8));
        DockPanel.SetDock(side, Dock.Right);
        actions.Children.Add(side);
        actions.Children.Add(Ui.Row(_login, B(_needChat, "Проверить", () => _shell.Work("Проверка…", (c, ct) => _shell.Engine.Check(c, false, ct)), true, "Ищет дубли и пишет отчёт. Ничего не удаляет"), _look, _delete, _stop));

        var top = Ui.Column(head.With(bottom: 12), _newsCard, Ui.Card(card), _rules.With(top: 8, left: 2), actions.With(top: 12), _status.With(top: 4, bottom: 6, left: 2), _bar.With(bottom: 8));
        var dock = new DockPanel { Margin = new(18) };
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(_logBox);
        Content = dock;
        Closing += (_, e) =>
        {
            if (!_shell.HideInsteadOfClose()) return;
            e.Cancel = true;
            Hide();
        };
        Refresh();
    }

    // ---------------------------------------------------------------- состояние

    public void Refresh()
    {
        var (chat, busy, ready, cfg) = (_shell.Chat, _shell.Busy, _shell.Ready, _shell.Cfg);
        _chat.Text = chat?.Title ?? "Группа не выбрана";
        _chat.ToolTip = _chat.Text;
        var (count, made) = Pending(chat?.Id);
        _info.Text = chat == null ? "Выберите группу или канал, где искать дубли" : $"{(chat.Kind == ChatKind.Channel ? "Канал" : "Группа")}. " + (made is { } at ? $"Проверка {at:dd.MM.yyyy HH:mm}, к удалению: {count}" : "Проверок ещё не было");
        _delete.Content = count > 0 ? $"Удалить дубли ({count})…" : "Удалить дубли…";
        _rules.Text = $"Ищу: {(cfg.TypeSet.Count == Kinds.All.Length ? "сообщения всех типов" : string.Join(", ", cfg.TypeSet.Order().Select(k => k.Title())))}. Сравниваю {cfg.CompareName}. Оставляю {cfg.KeepName}. "
            + (cfg.Trash == 0 ? "Корзина выключена." : $"Копии удалённого: «{_shell.Engine.SavedChats?.ById(cfg.Trash)?.Name ?? "корзина"}».");
        _logBox.FontSize = Math.Clamp(cfg.LogFontSize, 10, 30);
        _bar.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        _login.Visibility = ready || busy ? Visibility.Collapsed : Visibility.Visible;
        _update.Visibility = _shell.NewVersion != null && !_shell.UpdateWanted && !cfg.AutoUpdate ? Visibility.Visible : Visibility.Collapsed;
        _newsCard.Visibility = _shell.NewVersion != null ? Visibility.Visible : Visibility.Collapsed;
        _news.Text = $"Есть новая версия {_shell.NewVersion?.Version}." + (_shell.UpdateWanted || cfg.AutoUpdate ? " Поставлю её, как только программа освободится." : "");
        foreach (var b in _needReady) b.IsEnabled = ready && !busy;
        foreach (var b in _needChat) b.IsEnabled = ready && !busy && chat != null;
        _look.IsEnabled &= made != null;
        _delete.IsEnabled &= count > 0;
        _openReport.IsEnabled = made != null;
        _lookSimilar.IsEnabled &= File.Exists(_shell.Engine.SimilarPath(chat?.Id ?? 0));
        _deleteSimilar.IsEnabled &= _lookSimilar.IsEnabled;
        _stop.IsEnabled = busy;
    }

    /// <summary>Отчёт бывает большим: читаем его, только когда он изменился.</summary>
    private (int Count, DateTime? Made) Pending(long? id)
    {
        if (id is not { } chat) return (0, null);
        var path = _shell.Engine.ReportPath(chat);
        var other = path[..^4] + "_new.csv";
        var at = ((string[])[path, other]).Select(File.GetLastWriteTimeUtc).Max();
        if (at.Year < 2000) return (0, null);
        if (!_shell.Busy && (_pending.Path != path || _pending.At != at))
            try { _pending = (path, at, _shell.Engine.Pending(chat).Count); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (0, at.ToLocalTime()); }
        return _pending.Path == path ? (_pending.Count, at.ToLocalTime()) : (0, null);
    }

    public void EndJob()
    {
        Refresh();
        SetProgress(null, !_shell.Ready ? "Вход в Telegram не выполнен." : "Готово к работе.");
        _bar.IsIndeterminate = false;
    }

    public void SetStatus(string text) => _status.Text = text;

    /// <summary>null — сколько осталось, неизвестно.</summary>
    public void SetProgress(double? fraction, string note)
    {
        _bar.Value = fraction ?? 0;
        if (note != "") _status.Text = note;
    }

    public void AddLine(string text)
    {
        var line = $"{DateTime.Now:HH:mm}  {text}\n";
        _lines.Enqueue(line);
        // Прокрутку вниз не навязываем, если человек читает строки выше
        var follow = _logBox.VerticalOffset + _logBox.ViewportHeight >= _logBox.ExtentHeight - 4;
        if (_lines.Count > MaxLines)
        {
            while (_lines.Count > MaxLines * 3 / 4) _lines.Dequeue();
            _logBox.Text = new StringBuilder().AppendJoin("", _lines).ToString();
        }
        else _logBox.AppendText(line);
        if (follow) _logBox.ScrollToEnd();
    }

    public void Post(Action action) => Dispatcher.BeginInvoke(action);

    // ---------------------------------------------------------------- действия

    private void Pick()
    {
        if (ChatPicker.Pick(this, _shell, "Где искать дубли") is not { } c) return;
        _shell.Run("Открываю группу…", async ct =>
        {
            if (await _shell.Engine.Open(c.Id, ct) is not { } chat) return;
            (_shell.Chat, _shell.Cfg.Chat) = (chat, chat.Id);
            _shell.Save();
            _shell.Say($"Группа: {chat.Title}.");
            if (!chat.CanDelete) _shell.Say("У вас нет права удалять чужие сообщения здесь: удаляться смогут только ваши.");
        });
    }

    private void Look(bool similar)
    {
        Review? review;
        try { review = similar ? _shell.Engine.ReviewSimilar(_shell.Chat!) : _shell.Engine.ReviewReport(_shell.Chat!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui.Warn(this, $"Отчёт не читается: {e.Message}"); return; }
        if (review is not { Groups.Count: > 0 }) { _shell.Say(similar ? "Похожих фото для просмотра нет." : "В отчёте нет дублей."); return; }
        ReviewDialog.Show(this, _shell, review);
        Refresh();
    }

    private void Watch()
    {
        var trash = _shell.Cfg.Trash == 0 ? null : _shell.Engine.SavedChats?.ById(_shell.Cfg.Trash)?.Name ?? "корзина";
        if (WatchDialog.Ask(this, _shell.Cfg, trash) is { } delete) _shell.StartWatch(delete);
    }

    private void Cross()
    {
        if (ChatPicker.Pick(this, _shell, "Где лежат оригиналы (эта группа не изменится)") is not { } c) return;
        _shell.Work("Сравниваю группы…", async (chat, ct) => { if (await _shell.Engine.Open(c.Id, ct) is { } source) await _shell.Engine.Cross(chat, source, _shell.Ask, ct); });
    }

    private void Restore()
    {
        var what = InputDialog.Ask(this, "Вернуть из корзины", "Что вернуть?", "24ч", "За последние часы, например 24ч, или номера удалённых сообщений через запятую. Сообщения придут в конец группы.",
            check: s => Engine.ParseRestore(s) == null ? "Напишите, например, 24ч или номера сообщений." : null);
        if (what != null) _shell.Work("Возвращаю из корзины…", (c, ct) => _shell.Engine.Restore(c, what, _shell.Ask, ct));
    }

    private void Summary()
    {
        if (_shell.Chat is { } c) TextDialog.Build(this, "Сводка удалённого", Stats.Summary(Program.Dir, c.Id, c.Title, DateTime.Now)).ShowDialog();
    }

    private void Open(string path)
    {
        try { if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception e) { Ui.Warn(this, $"Файл не открылся: {e.Message}\n{path}"); }
    }
}
