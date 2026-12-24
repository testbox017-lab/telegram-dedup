using System.Globalization;

namespace Dedup.Core;

/// <summary>Версия на Python осталась на ПК и работает по своему расписанию. Её файлы только читаем и копируем,
/// а удаляем, лишь пока она не запущена.</summary>
public static class PythonLink
{
    /// <summary>Блокировка на время удаления. Нет папки — нечего и держать.</summary>
    public static IDisposable? Hold(string folder) =>
        folder == "" || !Directory.Exists(folder) ? null : FileLock.TryTake(Path.Combine(folder, "dedup.lock")) ?? throw new PythonBusyException();

    /// <summary>Id сообщений, которые та версия уже удалила.</summary>
    public static HashSet<int> Deleted(string folder, long chat) => Directory.Exists(folder) ? [.. Stats.Deleted(folder, chat).Select(r => r.Id)] : [];

    public static bool Looks(string folder) => File.Exists(Path.Combine(folder, "config.ini")) && File.Exists(Path.Combine(folder, "tg_dedup.py"));

    /// <summary>Ищет папку той версии рядом с программой и в соседней prg_py.</summary>
    public static string? Find(string appFolder)
    {
        for (var (d, i) = (new DirectoryInfo(appFolder), 0); d != null && i < 4; d = d.Parent, i++)
            foreach (var f in (string[])[d.FullName, Path.Combine(d.FullName, "Dedup"), Path.Combine(d.FullName, "prg_py", "Dedup")])
                if (Looks(f)) return f;
        return null;
    }

    public static Settings ReadSettings(string folder)
    {
        var ini = ParseIni(Files.Read(Path.Combine(folder, "config.ini")) ?? "");
        string S(string sec, string key, string def = "") => ini.GetValueOrDefault((sec, key), def);
        double T(string key, double def) => double.TryParse(S("tuning", key).Split(';', '#')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
        bool B(string key, bool def) => T(key, def ? 1 : 0) != 0;
        long L(string sec, string key) => long.TryParse(S(sec, key), out var v) ? v : 0;
        var s = new Settings();
        // Настройки окна; если их нет — расписания
        var from = S("gui", "types") != "" ? "gui" : "schedule";
        var types = Kinds.ParseList(S(from, "types"));
        return new Settings
        {
            ApiId = (int)L("telegram", "api_id"), ApiHash = S("telegram", "api_hash"),
            Chat = L("gui", "group") is var g and not 0 ? g : L("schedule", "chat"), Trash = L("trash", "chat"),
            Types = types.Count > 0 ? [.. types.Order()] : s.Types,
            Loose = S(from, "compare") == "loose",
            Keep = Enum.TryParse<Keep>(S(from, "keep"), true, out var k) && Enum.IsDefined(k) ? k : Keep.Earliest,
            CaptionCheck = B("caption_check", s.CaptionCheck), ProtectPinned = B("protect_pinned", s.ProtectPinned), ProtectReplied = B("protect_replied", s.ProtectReplied),
            ProtectReactions = B("protect_reactions", s.ProtectReactions),
            ProtectAuthors = [.. S("tuning", "protect_authors").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)],
            MaxDelete = (int)T("max_delete", s.MaxDelete), MaxDupShare = T("max_dup_share", s.MaxDupShare),
            PhotoHashDist = (int)Math.Clamp(T("photo_hash_dist", s.PhotoHashDist), 0, 10), VideoHashDist = (int)Math.Clamp(T("video_hash_dist", s.VideoHashDist), 0, 20),
            PhotoSimilarDist = (int)Math.Clamp(T("photo_similar_dist", s.PhotoSimilarDist), 0, 7), TextMinLen = (int)T("text_min_len", s.TextMinLen),
            MaxGroups = (int)T("similar_max_groups", s.MaxGroups), SimilarPremark = B("similar_premark", s.SimilarPremark),
            HistoryWait = T("history_wait", s.HistoryWait), DeleteWait = T("delete_wait", s.DeleteWait), SaveEvery = T("save_every", s.SaveEvery),
            RecheckHours = T("recheck_hours", s.RecheckHours), WatchEvery = Math.Max(5, T("watch_every", s.WatchEvery)), RemoteCommands = B("remote_commands", true),
            AutoAt = Later(S("schedule", "time", s.AutoAt)), PythonFolder = folder,
        };
    }

    /// <summary>На час позже: в одно время с той версией удалять нельзя.</summary>
    private static string Later(string time) => (TimeOnly.TryParse(time, CultureInfo.InvariantCulture, out var t) ? t : new(13, 0)).AddHours(1).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Копирует то, что та версия уже узнала о группах, чтобы не читать всю историю заново. Возвращает, сколько файлов.</summary>
    public static int CopyData(string from, string to)
    {
        using var hold = Hold(from);   // пока она пишет в базу, копировать нельзя
        var n = 0;
        foreach (var mask in (string[])["scan_*.db", "dups_keep_*.json", "restored_*.json", "deleted_*.csv"])
            foreach (var f in Directory.GetFiles(from, mask)) n += Copy(f, to);
        var archive = Path.Combine(from, "archive");
        if (Directory.Exists(archive))
            foreach (var f in Directory.GetFiles(archive, "deleted_*.csv")) n += Copy(f, Path.Combine(to, "archive"));
        return n;
    }

    private static int Copy(string file, string folder)
    {
        var to = Path.Combine(folder, Path.GetFileName(file));
        if (File.Exists(to)) return 0;   // свои данные не затираем
        Directory.CreateDirectory(folder);
        File.Copy(file, to + ".tmp", true);
        File.Move(to + ".tmp", to);
        return 1;
    }

    private static Dictionary<(string Section, string Key), string> ParseIni(string text)
    {
        var o = new Dictionary<(string, string), string>();
        var section = "";
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.Trim();
            if (line == "" || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line.EndsWith(']')) { section = line[1..^1].Trim().ToLowerInvariant(); continue; }
            var at = line.IndexOfAny(['=', ':']);
            if (at > 0) o[(section, line[..at].Trim().ToLowerInvariant())] = line[(at + 1)..].Trim();
        }
        return o;
    }
}
