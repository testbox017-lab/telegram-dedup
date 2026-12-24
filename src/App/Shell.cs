using TL;
using Chat = Dedup.Core.Chat;

namespace Dedup.App;

/// <summary>Всё приложение без самих окон: настройки, подключение, текущее действие (одно за раз).</summary>
public sealed class Shell : IOutput
{
    private readonly string _dir;
    private readonly LogFile _log;
    private readonly SettingsStore _store;
    private TelegramConnection? _telegram;
    private CancellationTokenSource? _stop;
    private Task _job = Task.CompletedTask;
    private Tray? _tray;
    private bool _dropSession;      // вход сброшен на стороне Telegram: файл входа больше не годится
    private bool _opened;           // окно показывали: программа нужна человеку, сама не закрывается
    private bool _waiting;          // ждём сеть при входе
    private bool _watching;
    private string? _copyFrom;      // папка версии на Python, данные которой ещё не скопированы

    public Settings Cfg { get; private set; }
    public Engine Engine { get; private set; }
    public MainWindow Window { get; }
    public Chat? Chat { get; set; }
    /// <summary>Вход выполнен.</summary>
    public bool Ready { get; private set; }
    public bool Quitting { get; private set; }
    public bool Busy => _stop != null;
    /// <summary>Идёт работа, а не пауза и не ожидание сети: значок в трее движется.</summary>
    public bool Working => Busy && !Engine.Resting && !_waiting;
    public string LogPath => _log.Path;
    private string SessionPath => Path.Combine(_dir, "telegram.session");

    public Shell(string dir, LogFile log)
    {
        (_dir, _log) = (dir, log);
        _store = new(Path.Combine(dir, "settings.json"), Dpapi.Protect, Dpapi.Unprotect);
        Cfg = _store.Load();
        TelegramConnection.LogTo(log.Write);
        Engine = NewEngine(new NoTelegram());
        Window = new(this);
    }

    /// <summary>Для снимков экранов: готовое состояние без Telegram.</summary>
    public Shell(string dir, ITelegram tg, Settings cfg, Chat chat)
    {
        (_dir, _log) = (dir, new(Path.Combine(dir, "dedup.log")));
        _store = new(Path.Combine(dir, "settings.json"), s => s, s => s);
        (Cfg, Chat, Ready) = (cfg, chat, true);
        Engine = NewEngine(tg);
        Window = new(this);
    }

    private Engine NewEngine(ITelegram tg) => new(tg, Cfg, _dir, this, _log.Write, Save);
    public void Save() => _store.Save(Cfg);

    // ---------------------------------------------------------------- запуск

    /// <param name="args">--auto — по расписанию; --watch — вместе с Windows: наблюдение из трея; после обновления --updated, --tray, --resume delete|log</param>
    public void Start(string[] args)
    {
        var (auto, watch) = (args.Contains("--auto"), args.Contains("--watch"));
        _tray = new(this);
        if (args.Contains("--updated")) Say($"Программа обновлена до версии {Program.Version}.");
        var tray = args.Contains("--tray");
        if (watch || tray) _opened = true;   // остаётся в трее
        else if (!auto) ShowWindow();
        _ = Updates();
        if (Cfg.ApiId == 0 || Cfg.ApiHash == "")
        {
            if (auto || watch) { Quit(1); return; }
            if (!Setup()) { Quit(); return; }
        }
        if (Array.IndexOf(args, "--resume") is >= 0 and var at) Connect(ask: false, then: () => StartWatch(args.ElementAtOrDefault(at + 1) == "delete", false));
        else Connect(ask: !auto && !watch && !tray, then: auto ? () => Auto() : watch ? () => StartWatch(Cfg.WatchDelete, false) : null);
    }

    // ---------------------------------------------------------------- обновление

    private readonly Updater _updater = new(Program.UpdateSource, new(Program.Version));
    private bool _downloaded, _checking;
    /// <summary>Найдена новая версия. Задают снаружи только для снимков.</summary>
    public UpdateInfo? NewVersion { get; set; }
    /// <summary>Человек согласился обновить (или включено автоматическое обновление).</summary>
    public bool UpdateWanted { get; private set; }

    private async Task Updates()
    {
        await Install.Clean();
        _ = WatchFree();
        // Нет связи — повторяем через полчаса, иначе раз в шесть часов
        await Task.Delay(TimeSpan.FromSeconds(5));
        while (!Quitting) await Task.Delay(await CheckUpdate() ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(30));
    }

    /// <summary>Не DispatcherTimer: у него низкий приоритет, и занятое окно может его надолго отложить.</summary>
    private async Task WatchFree()
    {
        while (!Quitting)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            InstallWhenFree();
        }
    }

    /// <summary>false — проверить не удалось.</summary>
    /// <param name="tell">куда, кроме журнала, написать итог: проверку попросил человек</param>
    public async Task<bool> CheckUpdate(Action<string>? tell = null)
    {
        void Tell(string text) { Say(text); tell?.Invoke(text); }
        if (_checking) { tell?.Invoke("Проверка уже идёт, итог будет в журнале."); return true; }
        _checking = true;
        try
        {
            if (!_downloaded && await _updater.Check() is { } found && found != NewVersion)
            {
                NewVersion = found;
                Window.Refresh();
                Tell($"Вышла новая версия {found.Version}." + (Cfg.AutoUpdate ? " Поставлю её, как только программа освободится." : " Нажмите «Обновить»."));
            }
            else if (tell != null) Tell(NewVersion == null ? $"У вас последняя версия, {Program.Version}." : $"Версия {NewVersion.Version} уже найдена.");
            if (NewVersion != null && (Cfg.AutoUpdate || UpdateWanted)) await Download();
            return true;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _log.Write($"Обновление: {e.Message}");
            if (tell != null || UpdateWanted) Tell("Не удалось проверить или скачать обновление. Попробую позже.");
            return false;
        }
        finally
        {
            _checking = false;
            Window.Refresh();
        }
    }

    private async Task Download()
    {
        UpdateWanted = true;
        if (_downloaded) return;
        await _updater.Download(NewVersion!, Install.Fresh);
        _downloaded = true;
    }

    /// <summary>Кнопка «Обновить».</summary>
    public async void UpdateNow()
    {
        UpdateWanted = true;
        Window.Refresh();
        if (Busy && !_watching) Say("Обновлю программу, когда закончится текущая работа.");
        await CheckUpdate();
        InstallWhenFree();
    }

    /// <summary>Проверку и удаление не прерываем: ждём конца, а при наблюдении паузы, и потом продолжаем его в том же режиме.</summary>
    private void InstallWhenFree()
    {
        if (!_downloaded || Quitting || _autoWaits || Window.OwnedWindows.Count > 0) return;
        if (Busy && !(_watching && Engine.Resting && !Engine.AutoAsked)) return;
        Say($"Ставлю версию {NewVersion!.Version}, программа откроется снова…");
        Quit(restart: [.. _watching ? ["--resume", Engine.WatchDeletes ? "delete" : "log"] : (string[])[], .. Window.IsVisible ? (string[])[] : ["--tray"]]);
    }

    /// <summary>Первый запуск: ключи или перенос из версии на Python. false — отменили.</summary>
    private bool Setup()
    {
        var r = SetupDialog.Show(Window, _dir, Cfg);
        if (r == null) return false;
        Cfg = r;
        if (r.PythonFolder != "") _copyFrom = r.PythonFolder;
        Save();
        Engine = NewEngine(new NoTelegram());
        Window.Refresh();
        return true;
    }

    /// <summary>Подключение, вход и открытие выбранной группы.</summary>
    public void Connect(bool ask = true, Action? then = null)
    {
        Ready = false;
        Run("Подключение…", async ct =>
        {
            if (_copyFrom != null)
            {
                Say("Копирую то, что версия на Python уже знает о группах…");
                Say($"Скопировано файлов: {PythonLink.CopyData(_copyFrom, _dir)}. Файлы той версии не изменились.");
                _copyFrom = null;
            }
            if (_dropSession) { await DropConnection(); File.Delete(SessionPath); _dropSession = false; }
            await DropConnection();
            _telegram = new(Cfg.ApiId, Cfg.ApiHash, SessionPath);
            Engine = NewEngine(_telegram);
            Say("Подключаюсь к Telegram…");
            var me = await Login(ask ? Prompt : null, ct);
            Say($"Вход выполнен: {$"{me.first_name} {me.last_name}".Trim()}.");
            Chat = await Engine.Open(Cfg.Chat, ct);
            Ready = true;
        }, ok =>
        {
            if (ok) then?.Invoke();
            else if (!ask) ShowWindow();   // запуск по расписанию без входа: пусть человек увидит, что нужно войти
        });
    }

    private async Task<User> Login(LoginPrompt? prompt, CancellationToken ct)
    {
        for (var (pause, said) = (3, false); ; pause = Math.Min(pause * 2, 60))
        {
            // Вопросы при входе задаёт поток библиотеки, поэтому сам вход — тоже не в потоке окна
            try { return await Task.Run(() => _telegram!.Login(prompt), ct).WaitAsync(ct); }
            catch (BrokenFileException) { _dropSession = true; throw; }
            catch (RpcException e) when (e.Message is "PHONE_NUMBER_INVALID" or "PHONE_NUMBER_UNOCCUPIED" && prompt != null)
            {
                Say("Telegram не знает такого номера, введите ещё раз.");
            }
            catch (Exception e) when (Errors.Kind(e) is Trouble.Network or Trouble.Telegram && !ct.IsCancellationRequested)
            {
                _log.Write($"Подключение: {e.GetType().Name}: {e.Message}");
                if (!said) Say("Нет связи с Telegram. Жду, пока появится интернет…");
                said = true;
                _waiting = true;
                try { await Task.Delay(TimeSpan.FromSeconds(pause), ct); }
                finally { _waiting = false; }
            }
        }
    }

    private string? Prompt(string what, int attempt) => Window.Dispatcher.Invoke(() =>
    {
        ShowWindow();
        return LoginDialog.Ask(Window, what, attempt);
    });

    private async Task DropConnection()
    {
        if (_telegram is { } t) await t.DisposeAsync();
        _telegram = null;
    }

    // ---------------------------------------------------------------- действия

    /// <summary>Запускает действие в фоне. done вызывается в потоке окна.</summary>
    public void Run(string name, Func<CancellationToken, Task> job, Action<bool>? done = null)
    {
        if (Busy || Quitting) return;
        var stop = _stop = new();
        Window.Refresh();
        Window.SetStatus(name);
        _tray?.Tip(name);
        _job = Go();

        async Task Go()
        {
            var ok = false;
            try
            {
                await Task.Run(() => job(stop.Token));
                ok = true;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { Say("Остановлено."); }
            catch (Exception e) { Explain(e); }
            _stop = null;
            stop.Dispose();
            if (Quitting) return;
            Window.EndJob();
            _tray?.Tip(Program.Title);
            done?.Invoke(ok);
        }
    }

    /// <summary>Действие с группой: сообщает о конце, если окно скрыто.</summary>
    public void Work(string name, Func<Chat, CancellationToken, Task> job, Action<bool>? done = null)
    {
        if (Chat is not { } chat) return;
        Run(name, ct => job(chat, ct), ok =>
        {
            if (!Window.IsVisible) _tray?.Say(Window.LastLine);
            done?.Invoke(ok);
        });
    }

    /// <summary>Вопрос из фоновой работы задаётся в потоке окна.</summary>
    public Task<bool> Ask(Question q) => Window.Dispatcher.InvokeAsync(() =>
    {
        if (Quitting) return false;
        ShowWindow();
        return QuestionDialog.Ask(Window, q);
    }).Task;

    private void Explain(Exception e)
    {
        if (Errors.NeedsLogin(e))
        {
            Ready = false;
            _dropSession = e is RpcException;
            Say("Вход в аккаунт сброшен или не выполнен. Нажмите «Войти в Telegram».");
            return;
        }
        switch (e)
        {
            case LoginCancelledException: Say("Вход отменён. Чтобы войти, нажмите «Войти в Telegram»."); break;
            case RpcException { Message: "API_ID_INVALID" or "API_ID_PUBLISHED_FLOOD" }:
                Say("Telegram не принимает api_id и api_hash. Нажмите «Войти в Telegram» и введите их заново.");
                Cfg.ApiHash = "";
                _dropSession = true;
                break;
            case RpcException { Code: 420 } r: Say($"Слишком много попыток. Telegram просит подождать {Fmt.Duration(r.X)}."); break;
            case RpcException r: Say($"Ошибка Telegram: {Errors.Text(r)}."); break;
            case BrokenFileException when _dropSession: Say(e.Message.TrimEnd('.') + ". Нажмите «Войти в Telegram», чтобы войти заново."); break;
            case StopException or PythonBusyException or SaveException or BrokenFileException: Say(e.Message.TrimEnd('.') + "."); break;
            default:
                _log.Write("Сбой: " + e);
                Say($"Ошибка: {e.Message.TrimEnd('.')}. Подробности в журнале.");
                break;
        }
    }

    /// <param name="ask">спросить перед удалением; при запуске вместе с Windows человек согласился в настройках</param>
    public void StartWatch(bool delete, bool ask = true)
    {
        if (Chat == null) { Say("Группа не выбрана, наблюдать не за чем."); return; }
        if (delete && ask && !QuestionDialog.Ask(Window, new("Наблюдение с удалением",
            $"Новые дубли в «{Chat.Title}» будут удаляться сразу, без вопросов.\n" + (Cfg.Trash != 0 ? "Копии останутся в корзине." : "Корзина выключена, вернуть их будет нельзя."), "Начать", []))) return;
        _watching = true;
        Work("Наблюдение…", (chat, ct) => Engine.Watch(chat, delete, ct), _ => _watching = false);
    }

    /// <summary>Работа по расписанию. Была закрыта — после работы закроется снова.</summary>
    private void Auto()
    {
        if (Chat == null) { Say("Группа не выбрана, проверять нечего."); if (!_opened) ShowWindow(); return; }
        Work("Проверка по расписанию…", Engine.Auto, ok => { if (!_opened) Quit(ok ? 0 : 1); });
    }

    private bool _autoWaits;
    /// <summary>Пришло время по расписанию, а программа уже открыта: выполняем в ней, как только она освободится.</summary>
    public async void AutoWhileOpen()
    {
        if (_watching) { Engine.AskAuto(); return; }
        if (_autoWaits) return;
        _autoWaits = true;
        // Не DispatcherTimer: у него низкий приоритет, и занятое окно может его надолго отложить
        for (var i = 0; i < 360 && !Quitting && (!Ready || Busy || Window.OwnedWindows.Count > 0); i++) await Task.Delay(TimeSpan.FromSeconds(10));
        _autoWaits = false;
        if (Quitting) return;
        if (Ready && !Busy && Window.OwnedWindows.Count == 0) Auto();
        else Say("Проверка по расписанию пропущена: программа целый час была занята.");
    }

    public void Stop() => _stop?.Cancel();

    public void LoginAgain()
    {
        _dropSession = true;
        AskKeysAndConnect();
    }

    /// <summary>Настройки заменяются целиком и только пока программа свободна.</summary>
    public void Apply(Settings s)
    {
        Cfg = Engine.Cfg = s;
        Save();
        Window.Refresh();
    }

    public void AskKeysAndConnect()
    {
        if ((Cfg.ApiId == 0 || Cfg.ApiHash == "") && !Setup()) return;
        Connect();
    }

    // ---------------------------------------------------------------- окно и выход

    public void ShowWindow()
    {
        _opened = true;
        Window.Show();
        if (Window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(Window);
        Window.Activate();
    }

    /// <summary>Крестик прячет окно в трей, выход — в меню значка. true — окно только спрятать.</summary>
    public bool HideInsteadOfClose()
    {
        if (Quitting || _tray == null) return false;
        if (!Cfg.TrayHintShown)
        {
            Cfg.TrayHintShown = true;
            Save();
            _tray.Say("Программа осталась в трее. Открыть её можно щелчком по значку, закрыть — правой кнопкой по нему.");
        }
        return true;
    }

    /// <param name="restart">с чем снова открыть программу после обновления; null — не открывать</param>
    public async void Quit(int code = 0, string[]? restart = null, bool install = true)
    {
        if (Quitting) return;
        Quitting = true;
        foreach (Window w in Window.OwnedWindows) w.Close();
        Window.Hide();
        Stop();
        // Ждём, пока запишется итог уже ушедшего запроса
        await Task.WhenAny(_job, Task.Delay(TimeSpan.FromSeconds(12)));
        await Task.WhenAny(DropConnection(), Task.Delay(TimeSpan.FromSeconds(3)));
        _tray?.Dispose();
        // Скачанное обновление ставим и при обычном выходе, но программу тогда не открываем
        try { if (_downloaded && install) Install.Begin(restart); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { _log.Write("Обновление не запустилось: " + e.Message); }
        Application.Current.Shutdown(code);
    }

    // ---------------------------------------------------------------- вывод (из любого потока)

    public void Say(string text)
    {
        _log.Write(text);
        Window.LastLine = text;
        Window.Post(() => Window.AddLine(text));
    }

    public void Progress(double? fraction, string note) => Window.Post(() => { if (Busy) { Window.SetProgress(fraction, note); _tray?.Tip(note); } });
    public void KeepAwake(bool on) => Window.Post(() => Sleep.Prevent(on));
}

/// <summary>До подключения: любой запрос — «вход не выполнен».</summary>
public sealed class NoTelegram : ITelegram
{
    private static Exception No => new LoginRequiredException();
    public Task Reconnect() => throw No;
    public Task<MessageBase[]> History(InputPeer peer, int offsetId, int addOffset, int limit) => throw No;
    public Task<MessageBase[]> ById(InputPeer peer, int[] ids) => throw No;
    public Task<int> Delete(InputPeer peer, int[] ids) => throw No;
    public Task<Dictionary<long, int>> Forward(InputPeer from, int[] ids, long[] randomIds, InputPeer to, bool dropAuthor) => throw No;
    public Task SendToSelf(string text, long randomId) => throw No;
    public Task<Chat?> Open(InputPeer peer) => throw No;
    public Task<long?> ResolveId(string username) => throw No;
    public Task<Chat?> CreateChannel(string title, string about) => throw No;
    public Task<ChatList> LoadChats() => throw No;
    public Task<byte[]?> Thumb(Message message) => throw No;
}
