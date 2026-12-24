using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dedup.Core;

/// <summary>Всё, что хранится в settings.json.</summary>
public sealed class Settings
{
    public int ApiId { get; set; }
    [JsonIgnore] public string ApiHash { get; set; } = "";
    public string ApiHashProtected { get; set; } = "";

    /// <summary>Выбранная группа.</summary>
    public long Chat { get; set; }
    public List<Kind> Types { get; set; } = [Kind.Video, Kind.Round, Kind.Gif];
    /// <summary>false — по ID файла, true — ещё и по размеру, длительности, разрешению и превью.</summary>
    public bool Loose { get; set; }
    public Keep Keep { get; set; } = Keep.Earliest;

    /// <summary>Канал-корзина; 0 — выключена.</summary>
    public long Trash { get; set; }

    // Что не удалять
    public bool CaptionCheck { get; set; } = true;
    public bool ProtectPinned { get; set; } = true;
    public bool ProtectReplied { get; set; } = true;
    public bool ProtectReactions { get; set; }
    public List<string> ProtectAuthors { get; set; } = [];
    /// <summary>Стоп-кран: больше стольких за раз — только со вторым вопросом. 0 — выключен.</summary>
    public int MaxDelete { get; set; } = 2000;
    /// <summary>Стоп-кран: доля дублей среди просмотренных файлов, %. 0 — выключен.</summary>
    public double MaxDupShare { get; set; } = 20;

    // Точность и скорость
    public int PhotoHashDist { get; set; } = 3;
    public int VideoHashDist { get; set; } = 8;
    public int PhotoSimilarDist { get; set; } = 3;
    public int TextMinLen { get; set; } = 20;
    /// <summary>Сколько групп показывать на экране за раз.</summary>
    public int MaxGroups { get; set; } = 300;
    public bool SimilarPremark { get; set; }
    public double HistoryWait { get; set; } = 0.3;
    public double DeleteWait { get; set; } = 0.3;
    public double SaveEvery { get; set; } = 60;
    public double RecheckHours { get; set; } = 72;
    public double WatchEvery { get; set; } = 30;
    public bool RemoteCommands { get; set; } = true;

    // Запуск по расписанию и вместе с Windows
    public string AutoAt { get; set; } = "13:00";
    public bool AutoDelete { get; set; }
    public bool AutoNotify { get; set; } = true;
    public bool WatchAtLogon { get; set; }
    public bool WatchDelete { get; set; }

    /// <summary>Папка версии на Python: пока та работает, ничего не удаляем.</summary>
    public string PythonFolder { get; set; } = "";
    /// <summary>Ставить новые версии без вопроса.</summary>
    public bool AutoUpdate { get; set; } = true;
    public double LogFontSize { get; set; } = 14;
    public bool TrayHintShown { get; set; }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
    };

    [JsonIgnore] public HashSet<Kind> TypeSet => [.. Types];
    [JsonIgnore] public string CompareName => Loose ? "по размеру и длительности; фото — ещё по разрешению и превью" : "по ID файла";
    [JsonIgnore] public string KeepName => Name(Keep);
    public static string Name(Keep k) => k switch { Keep.Newest => "самую новую копию", Keep.Largest => "самую большую копию", _ => "самую раннюю копию" };

    public Settings Clone()
    {
        var c = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this, Json), Json)!;
        c.ApiHash = ApiHash;
        return c;
    }
}

/// <summary>Чтение и запись settings.json. protect/unprotect — шифрование ключа (в Windows DPAPI).</summary>
public sealed class SettingsStore(string path, Func<string, string> protect, Func<string, string?> unprotect)
{
    public Settings Load()
    {
        var text = Files.Read(path);
        if (text == null) return new Settings();
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(text, Settings.Json) ?? new Settings(); }
        catch (JsonException e) { throw new BrokenFileException($"Файл настроек {Path.GetFileName(path)} испорчен: {e.Message}"); }
        s.ApiHash = s.ApiHashProtected == "" ? "" : unprotect(s.ApiHashProtected) ?? "";
        return s;
    }

    public void Save(Settings s)
    {
        s.ApiHashProtected = s.ApiHash == "" ? "" : protect(s.ApiHash);
        Files.WriteAtomic(path, JsonSerializer.Serialize(s, Settings.Json));
    }
}
