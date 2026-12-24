using System.Text.Json;
using System.Text.Json.Serialization;
using TL;

namespace Dedup.Core;

public enum ChatKind { Channel, Supergroup, Group }

/// <summary>Группа или канал со свежими правами из Telegram.</summary>
public sealed record Chat(long RawId, ChatKind Kind, string Title, long AccessHash = 0)
{
    public string? Username { get; init; }
    /// <summary>Пересылка запрещена (защищённый контент): корзина не сработает.</summary>
    public bool Protected { get; init; }
    /// <summary>Можно удалять чужие сообщения. Свои — можно всегда.</summary>
    public bool CanDelete { get; init; } = true;

    public long Id => FullId(Kind, RawId);
    public string KindName => Kind == ChatKind.Channel ? "канал" : "группа";

    public InputPeer Peer => Kind == ChatKind.Group ? new InputPeerChat(RawId) : new InputPeerChannel(RawId, AccessHash);

    /// <summary>Полный id, как в версии на Python: -100… у каналов и супергрупп, минус у обычных групп.</summary>
    public static long FullId(ChatKind kind, long raw) => kind == ChatKind.Group ? -raw : -1_000_000_000_000 - raw;

    /// <summary>Id автора в том же виде.</summary>
    public static long FullId(Peer p) => p switch
    {
        PeerChannel c => FullId(ChatKind.Channel, c.channel_id),
        PeerChat c => FullId(ChatKind.Group, c.chat_id),
        _ => p.ID,
    };

    /// <summary>Ссылка на сообщение. У обычных групп таких ссылок нет.</summary>
    public string Link(int id) => Kind == ChatKind.Group ? "нет (обычная группа)"
        : Username != null ? $"https://t.me/{Username}/{id}" : $"https://t.me/c/{RawId}/{id}";

    public static Chat? From(IPeerInfo? info) => info switch
    {
        Channel c => new(c.id, c.flags.HasFlag(Channel.Flags.broadcast) ? ChatKind.Channel : ChatKind.Supergroup, c.title, c.access_hash)
        {
            Username = c.MainUsername, Protected = c.flags.HasFlag(Channel.Flags.noforwards),
            CanDelete = c.flags.HasFlag(Channel.Flags.creator) || c.admin_rights?.flags.HasFlag(ChatAdminRights.Flags.delete_messages) == true,
        },
        TL.Chat c => new(c.id, ChatKind.Group, c.title)
        {
            Protected = c.flags.HasFlag(TL.Chat.Flags.noforwards),
            CanDelete = c.flags.HasFlag(TL.Chat.Flags.creator) || c.admin_rights?.flags.HasFlag(ChatAdminRights.Flags.delete_messages) == true,
        },
        _ => null,
    };
}

/// <summary>Чат из сохранённого списка (chats_cache.json).</summary>
public sealed record SavedChat(long Id, string Name, ChatKind Kind, long RawId, long AccessHash)
{
    [JsonIgnore] public InputPeer Peer => new Chat(RawId, Kind, Name, AccessHash).Peer;
    [JsonIgnore] public string KindName => Kind == ChatKind.Channel ? "канал" : "группа";
}

/// <summary>Список групп и каналов. Загружать его из Telegram долго, поэтому он хранится в файле.</summary>
public sealed class ChatList
{
    public DateTime Saved { get; set; }
    public List<SavedChat> Chats { get; set; } = [];

    public SavedChat? ById(long id) => Chats.FirstOrDefault(c => c.Id == id);

    public static ChatList? Load(string path)
    {
        try { return JsonSerializer.Deserialize<ChatList>(Files.Read(path) ?? "null", Settings.Json); }
        catch (JsonException) { return null; }   // загрузится из Telegram заново
    }

    public void Save(string path) => Files.WriteAtomic(path, JsonSerializer.Serialize(this, Settings.Json));

    public static ChatList Build(IEnumerable<IPeerInfo?> infos)
    {
        var list = new ChatList { Saved = DateTime.Now };
        foreach (var info in infos)
            if (info is not TL.Chat { flags: var f } || !f.HasFlag(TL.Chat.Flags.deactivated))   // группа, ставшая супергруппой, уже не нужна
                if (Chat.From(info) is { } c && list.ById(c.Id) == null) list.Chats.Add(new(c.Id, c.Title, c.Kind, c.RawId, c.AccessHash));
        return list;
    }
}
