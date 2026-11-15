using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using osu.Game.Beatmaps;

namespace SwaetPet
{
    /// <summary>播放模式。顺序 = 播到列表末尾停；列表 = 循环整个队列。</summary>
    public enum SwaetPlayMode
    {
        Sequential,
        RepeatAll,
        Shuffle,
        RepeatOne,
    }

    /// <summary>
    /// 一首歌的轻量存档。只存稳定标识和展示用的文本，谱面被删掉后歌单里还能显示名字。
    /// </summary>
    internal sealed class SwaetMusicTrack
    {
        public int OnlineID { get; set; }
        public string Hash { get; set; } = string.Empty;
        public Guid ID { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Creator { get; set; } = string.Empty;
        public string DifficultyName { get; set; } = string.Empty;
        public double Length { get; set; }
        public int BeatmapCount { get; set; }

        [JsonIgnore]
        public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "未知曲目" : Title;

        [JsonIgnore]
        public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "未知艺术家" : Artist;

        public SwaetMusicTrack Clone() => (SwaetMusicTrack)MemberwiseClone();

        public bool Matches(SwaetMusicTrack? other)
        {
            if (other == null)
                return false;

            if (OnlineID > 0 && other.OnlineID > 0 && OnlineID == other.OnlineID)
                return true;

            if (!string.IsNullOrEmpty(Hash) && string.Equals(Hash, other.Hash, StringComparison.Ordinal))
                return true;

            return ID != Guid.Empty && ID == other.ID;
        }
    }

    internal sealed class SwaetMusicPlaylist
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "新歌单";
        public List<SwaetMusicTrack> Tracks { get; set; } = new List<SwaetMusicTrack>();

        [JsonIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "未命名歌单" : Name;
    }

    /// <summary>music.json：收藏、歌单、上次的播放模式和音量。</summary>
    internal sealed class SwaetMusicStore
    {
        public List<SwaetMusicTrack> Favorites { get; set; } = new List<SwaetMusicTrack>();
        public List<SwaetMusicPlaylist> Playlists { get; set; } = new List<SwaetMusicPlaylist>();
        public string Mode { get; set; } = nameof(SwaetPlayMode.Sequential);
        public double Volume { get; set; } = 1;

        [JsonIgnore]
        public string? Path { get; private set; }

        [JsonIgnore]
        public SwaetPlayMode PlayMode
        {
            get => Enum.TryParse<SwaetPlayMode>(Mode, true, out var mode) ? mode : SwaetPlayMode.Sequential;
            set => Mode = value.ToString();
        }

        public static SwaetMusicStore Load(string? path)
        {
            var store = new SwaetMusicStore { Path = path };

            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return store;

                var loaded = JsonSerializer.Deserialize<SwaetMusicStore>(File.ReadAllText(path, Encoding.UTF8),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (loaded == null)
                    return store;

                loaded.Path = path;
                loaded.Favorites ??= new List<SwaetMusicTrack>();
                loaded.Playlists ??= new List<SwaetMusicPlaylist>();

                foreach (var playlist in loaded.Playlists)
                {
                    playlist.Id = string.IsNullOrWhiteSpace(playlist.Id) ? Guid.NewGuid().ToString("N") : playlist.Id;
                    playlist.Name = string.IsNullOrWhiteSpace(playlist.Name) ? "未命名歌单" : playlist.Name;
                    playlist.Tracks ??= new List<SwaetMusicTrack>();
                }

                if (double.IsNaN(loaded.Volume) || loaded.Volume < 0)
                    loaded.Volume = 1;

                return loaded;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读取 music.json 失败，使用空音乐库");
                return store;
            }
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(Path))
                return;

            try
            {
                string? directory = System.IO.Path.GetDirectoryName(Path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(Path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "保存 music.json 失败（已忽略）");
            }
        }
    }

    /// <summary>运行时的一首歌：谱面对象 + 轻量存档 + 搜索文本。</summary>
    internal sealed class SwaetMusicEntry
    {
        public BeatmapSetInfo Set { get; }
        public BeatmapInfo Difficulty { get; }
        public SwaetMusicTrack Track { get; }
        public string SearchText { get; }

        public SwaetMusicEntry(BeatmapSetInfo set, BeatmapInfo difficulty)
        {
            Set = set;
            Difficulty = difficulty;

            var metadata = set.Metadata;
            string title = Prefer(metadata.TitleUnicode, metadata.Title);
            string artist = Prefer(metadata.ArtistUnicode, metadata.Artist);
            string creator = metadata.Author?.Username ?? string.Empty;
            double length = difficulty.Length > 0 ? difficulty.Length : set.MaxLength;

            Track = new SwaetMusicTrack
            {
                OnlineID = set.OnlineID,
                Hash = set.Hash ?? string.Empty,
                ID = set.ID,
                Title = title,
                Artist = artist,
                Creator = creator,
                DifficultyName = difficulty.DifficultyName ?? string.Empty,
                Length = length,
                BeatmapCount = set.Beatmaps.Count,
            };

            string difficulties = string.Join(" ", set.Beatmaps.Select(b => b.DifficultyName ?? string.Empty));
            SearchText = ($"{title} {metadata.Title} {artist} {metadata.Artist} {creator} {metadata.Source} {metadata.Tags} {difficulties}")
                .ToLowerInvariant();
        }

        private static string Prefer(string? unicode, string? ascii)
            => !string.IsNullOrWhiteSpace(unicode) ? unicode! : (ascii ?? string.Empty);
    }

    /// <summary>本地谱面索引。展开播放器时刷新一次，之后搜索只查内存。</summary>
    internal sealed class SwaetMusicLibrary
    {
        private List<SwaetMusicEntry> entries = new List<SwaetMusicEntry>();
        private readonly Dictionary<int, SwaetMusicEntry> byOnlineId = new Dictionary<int, SwaetMusicEntry>();
        private readonly Dictionary<string, SwaetMusicEntry> byHash = new Dictionary<string, SwaetMusicEntry>(StringComparer.Ordinal);
        private readonly Dictionary<Guid, SwaetMusicEntry> byId = new Dictionary<Guid, SwaetMusicEntry>();

        public IReadOnlyList<SwaetMusicEntry> All => entries;
        public int Count => entries.Count;

        public void Refresh(BeatmapManager beatmaps)
        {
            var sets = beatmaps.GetAllUsableBeatmapSets()
                               .Where(s => s != null && !s.Protected && s.Beatmaps.Count > 0)
                               .ToList();

            var list = new List<SwaetMusicEntry>(sets.Count);

            foreach (var set in sets)
            {
                BeatmapInfo? difficulty = set.Beatmaps.FirstOrDefault();

                if (difficulty == null)
                    continue;

                try
                {
                    list.Add(new SwaetMusicEntry(set, difficulty));
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "读取谱面信息失败（已跳过一首）");
                }
            }

            entries = list.OrderBy(e => e.Track.DisplayTitle, StringComparer.OrdinalIgnoreCase).ToList();

            byOnlineId.Clear();
            byHash.Clear();
            byId.Clear();

            foreach (var entry in entries)
            {
                if (entry.Track.OnlineID > 0)
                    byOnlineId.TryAdd(entry.Track.OnlineID, entry);

                if (!string.IsNullOrEmpty(entry.Track.Hash))
                    byHash.TryAdd(entry.Track.Hash, entry);

                if (entry.Track.ID != Guid.Empty)
                    byId.TryAdd(entry.Track.ID, entry);
            }
        }

        public SwaetMusicEntry? Resolve(SwaetMusicTrack? track)
        {
            if (track == null)
                return null;

            if (track.OnlineID > 0 && byOnlineId.TryGetValue(track.OnlineID, out var byOnline))
                return byOnline;

            if (!string.IsNullOrEmpty(track.Hash) && byHash.TryGetValue(track.Hash, out var byHashEntry))
                return byHashEntry;

            if (track.ID != Guid.Empty && byId.TryGetValue(track.ID, out var byIdEntry))
                return byIdEntry;

            return null;
        }

        public SwaetMusicEntry? Find(BeatmapSetInfo? set)
        {
            if (set == null)
                return null;

            if (set.OnlineID > 0 && byOnlineId.TryGetValue(set.OnlineID, out var byOnline))
                return byOnline;

            if (!string.IsNullOrEmpty(set.Hash) && byHash.TryGetValue(set.Hash, out var byHashEntry))
                return byHashEntry;

            return byId.TryGetValue(set.ID, out var byIdEntry) ? byIdEntry : null;
        }

        public List<SwaetMusicEntry> Search(string? query, int limit = 80)
        {
            if (string.IsNullOrWhiteSpace(query))
                return entries.Take(limit).ToList();

            string[] tokens = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (tokens.Length == 0)
                return entries.Take(limit).ToList();

            return entries.Where(e => tokens.All(t => e.SearchText.Contains(t)))
                          .Take(limit)
                          .ToList();
        }
    }
}
