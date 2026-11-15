using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Overlays;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace SwaetPet
{
    /// <summary>
    /// 版本号旁边的 CD 展开的本地音乐播放器。
    ///
    /// 只接管「当前全局谱面」的播放：选歌时把 lazer 的 current beatmap 切过去，
    /// 再用 <see cref="MusicController"/> 播放它自带的 track。这样播放器、选歌界面、
    /// 游戏内音乐始终是同一首歌，不会出现两路音频叠在一起。
    /// </summary>
    public partial class SwaetMusicPlayer : CompositeDrawable
    {
        private const float now_height = 118;
        private const float tabs_y = 46;
        private const float content_y = 80;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private MusicController musicController { get; set; } = null!;

        [Resolved]
        private Bindable<WorkingBeatmap> gameBeatmap { get; set; } = null!;

        [Resolved]
        private AudioManager audio { get; set; } = null!;

        public event Action<bool>? OpenChanged;

        public bool IsOpen { get; private set; }

        private SwaetMusicStore store = new SwaetMusicStore();
        private readonly SwaetMusicLibrary library = new SwaetMusicLibrary();
        private readonly List<SwaetMusicEntry> queue = new List<SwaetMusicEntry>();
        private SwaetMusicEntry? current;

        /// <summary>
        /// 从歌单 / 收藏 / 当前列表「播放全部」时的来源快照。
        /// 队列播空后：列表循环回到这里、顺序播放在这里停；单曲点播没有来源，
        /// 仍按原来的全曲库继续。
        /// </summary>
        private List<SwaetMusicEntry>? playSource;
        private string playSourceLabel = "";

        private SwaetPlayMode mode = SwaetPlayMode.Sequential;
        private int queueIndex = -1;
        private bool ownsPlayback;
        private bool libraryLoop;
        private bool libraryLoaded;
        private double libraryRefreshedAt;
        private double lastTrackTime;
        private double lastAutoAdvance;
        private double lastNowUpdate;
        private string lastTimeText = string.Empty;
        private int statusToken;
        private int saveToken;
        private int libraryRebuildToken;
        private int playToken;
        private bool rebuildQueued;
        private Vector2 lastLayoutSize = new Vector2(-1, -1);

        private Container body = null!;
        private Container contentHost = null!;
        private Container libraryView = null!;
        private Container favoritesView = null!;
        private Container playlistsView = null!;
        private Container playlistDetailView = null!;
        private Container queueView = null!;

        private SwaetMusicScroll libraryScroll = null!;
        private SwaetMusicScroll favoritesScroll = null!;
        private SwaetMusicScroll playlistsScroll = null!;
        private SwaetMusicScroll detailScroll = null!;
        private SwaetMusicScroll queueScroll = null!;

        private FillFlowContainer libraryFlow = null!;
        private FillFlowContainer favoritesFlow = null!;
        private FillFlowContainer playlistsFlow = null!;
        private FillFlowContainer detailFlow = null!;
        private FillFlowContainer queueFlow = null!;

        private SwaetIconButton? clearQueueButton;

        private SwaetMusicTextBox librarySearch = null!;
        private SwaetMusicTextBox detailSearch = null!;
        private SwaetMusicTextBox playlistNameBox = null!;
        private SwaetIconButton libraryClear = null!;
        private SwaetIconButton detailClear = null!;

        private Container createPlaylistRow = null!;
        private SwaetIconButton newPlaylistButton = null!;
        private SwaetIconButton? createPlaylistButton;

        private SwaetIconButton libraryTab = null!;
        private SwaetIconButton favoritesTab = null!;
        private SwaetIconButton playlistsTab = null!;
        private SwaetIconButton queueTab = null!;
        private SwaetTextButton playPauseButton = null!;
        private SwaetTextButton modeButton = null!;
        private SwaetIconButton playAllButton = null!;
        private SwaetIconButton? deletePlaylistButton;
        private Container deleteConfirmLayer = null!;
        private Container deleteConfirmCard = null!;
        private OsuSpriteText deleteConfirmText = null!;
        private SwaetMusicPlaylist? deleteConfirmPlaylist;

        private SwaetIconButton backButton = null!;
        private OsuSpriteText detailName = null!;
        private OsuSpriteText detailCount = null!;

        private Container nowCard = null!;
        private SwaetDiscVisual nowDisc = null!;
        private OsuSpriteText nowTitle = null!;
        private OsuSpriteText nowArtist = null!;
        private OsuSpriteText nowTime = null!;
        private OsuSpriteText countText = null!;
        private OsuSpriteText queueText = null!;
        private OsuSpriteText statusText = null!;
        private OsuSpriteText volumeText = null!;

        private SwaetSlider progressSlider = null!;
        private SwaetSlider volumeSlider = null!;
        private SwaetMusicMenu musicMenu = null!;

        private SwaetMusicPlaylist? detailPlaylist;

        private PlayerTab activeTab = PlayerTab.Library;

        [BackgroundDependencyLoader]
        private void load()
        {
            Masking = true;
            CornerRadius = SwaetTheme.CardCorner;
            CornerExponent = 2.2f;
            BorderThickness = 1;
            BorderColour = SwaetTheme.Border;
            EdgeEffect = new EdgeEffectParameters
            {
                Type = EdgeEffectType.Shadow,
                Radius = 14,
                Colour = new Color4(0, 0, 0, 110),
                Offset = new Vector2(0, 6),
            };

            string? path = SwaetPlugin.Instance.Storage?.GetFullPath("music.json");
            store = SwaetMusicStore.Load(path);
            mode = store.PlayMode;

            BuildUi();

            gameBeatmap.BindValueChanged(onGameBeatmapChanged, true);
            audio.VolumeTrack.BindValueChanged(onVolumeChanged, true);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Alpha = 0;
            Hide();
        }

        protected override void Dispose(bool isDisposing)
        {
            if (isDisposing)
            {
                gameBeatmap.ValueChanged -= onGameBeatmapChanged;
                audio.VolumeTrack.ValueChanged -= onVolumeChanged;
            }

            base.Dispose(isDisposing);
        }

        // ==================== 给标题栏迷你播放条的状态 ====================

        public string CurrentTitle => current?.Track.DisplayTitle ?? "还没有播放";

        public string CurrentArtist => current?.Track.DisplayArtist ?? "点 CD 展开曲库";

        /// <summary>
        /// 给聊天 / [[info]] 用的一段本地音乐资料：曲库多少、收藏 / 歌单几个、当前这首是谁。
        /// 只读已缓存的字段，不去碰 MusicController / 音频线程。
        /// </summary>
        public string DescribeForPrompt()
        {
            var sb = new StringBuilder();
            sb.Append("【本地音乐播放器】");

            if (libraryLoaded)
                sb.Append($"曲库 {library.Count} 首，收藏 {store.Favorites.Count} 首，歌单 {store.Playlists.Count} 个");
            else
                sb.Append("曲库还没加载（别当成 0 首）");

            if (current != null)
                sb.Append($"，当前曲目：{current.Track.DisplayArtist} - {current.Track.DisplayTitle}");

            if (queue.Count > 0)
                sb.Append($"，待播队列 {queue.Count} 首");

            sb.Append('。');
            return sb.ToString();
        }

        /// <summary>
        /// 「现在放的什么歌」的**确定性回答**：本地播放器知道，就别让模型猜 / 联网。
        /// 没有选中曲目时如实说没有；曲库没加载也不要谎报 0 首。
        /// </summary>
        public string DescribeNowForChat()
        {
            if (current == null)
                return libraryLoaded
                    ? "现在没放歌，播放器里没有选中的曲目。"
                    : "现在没放歌；曲库我还没展开，没看。";

            string song = $"{current.Track.DisplayArtist} - {current.Track.DisplayTitle}".Trim();

            return IsPlaying
                ? $"现在放的是 {song}。"
                : $"现在没在放，播放器停在 {song}。";
        }

        public bool IsPlaying
        {
            get
            {
                try
                {
                    return current != null && musicController != null && musicController.IsPlaying;
                }
                catch
                {
                    return false;
                }
            }
        }

        internal SwaetPlayMode PlayMode => mode;

        public double ProgressRatio
        {
            get
            {
                if (current == null)
                    return 0;

                double length = currentLength;
                return length <= 0 ? 0 : Math.Clamp(currentPosition / length, 0, 1);
            }
        }

        public string TimeText => current == null
            ? "0:00 / 0:00"
            : $"{FormatTime(currentPosition)} / {FormatTime(currentLength)}";

        private double currentPosition
        {
            get
            {
                try
                {
                    return musicController.CurrentTrack.CurrentTime;
                }
                catch
                {
                    return 0;
                }
            }
        }

        private double currentLength
        {
            get
            {
                try
                {
                    double length = musicController.CurrentTrack.Length;

                    if (length <= 0 && current != null)
                        length = current.Track.Length;

                    return length;
                }
                catch
                {
                    return current?.Track.Length ?? 0;
                }
            }
        }

        public void TogglePlayback() => togglePlay();

        public void PlayNext() => next(false);

        public void PlayPrevious() => previous();

        public void CyclePlayMode() => cycleMode();

        public void SeekToRatio(double ratio) => seekTo(ratio);

        /// <summary>标题栏迷你播放条右键：对当前曲目弹收藏 / 下一首 / 加歌单菜单。</summary>
        internal void ShowCurrentContextMenu(Vector2 screenPosition)
        {
            if (current == null)
            {
                if (!IsOpen)
                    Open();

                showStatus("先在曲库里选一首歌");
                return;
            }

            if (!IsOpen)
                Open();

            Scheduler.AddDelayed(() =>
            {
                if (current != null)
                    openEntryMenu(current, screenPosition, null);
            }, 40);
        }

        // ==================== 对外展开 / 收起 ====================

        public void Open()
        {
            if (IsOpen)
                return;

            IsOpen = true;

            if (!libraryLoaded || Time.Current - libraryRefreshedAt > 30000)
                RefreshLibrary(announce: false);

            syncCurrentFromGame();

            Show();
            Alpha = 0.01f;
            Scale = new Vector2(0.985f);
            this.FadeTo(1, 180, Easing.OutQuint);
            this.ScaleTo(1, 220, Easing.OutQuint);

            OpenChanged?.Invoke(true);
            SwaetLog.Log($"音乐播放器：展开（曲库 {library.Count} 首，收藏 {store.Favorites.Count} 首，歌单 {store.Playlists.Count} 个）");
        }

        public void Close(bool instant = false)
        {
            if (!IsOpen)
                return;

            HideDeleteConfirm();
            IsOpen = false;
            OpenChanged?.Invoke(false);
            musicMenu?.Close();

            if (instant)
            {
                Alpha = 0;
                Scale = Vector2.One;
                return;
            }

            this.FadeOut(160, Easing.OutQuint);
            this.ScaleTo(0.985f, 160, Easing.OutQuint);

            Scheduler.AddDelayed(() =>
            {
                if (!IsOpen)
                    Scale = Vector2.One;
            }, 180);

            SwaetLog.Log("音乐播放器：收起");
        }

        // ==================== 界面 ====================

        private void BuildUi()
        {
            AddInternal(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = ColourInfo.GradientVertical(new Color4(20, 10, 17, 252), new Color4(8, 5, 9, 254)),
            });

            AddInternal(new Box
            {
                RelativeSizeAxes = Axes.X,
                Height = 1,
                Colour = new Color4(255, 190, 220, 48),
            });

            AddInternal(body = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Horizontal = 14, Vertical = 12 },
            });

            var title = new OsuSpriteText
            {
                Text = "MUSIC",
                Font = SwaetTheme.Display(17, FontWeight.Bold),
                Colour = SwaetTheme.Text,
            };
            title.Anchor = Anchor.TopLeft;
            title.Origin = Anchor.TopLeft;
            body.Add(title);

            var subtitle = SwaetTheme.Label("本地曲库 · 歌单 · 播放", 9.5f, SwaetTheme.TextFaint);
            subtitle.Anchor = Anchor.TopLeft;
            subtitle.Origin = Anchor.TopLeft;
            subtitle.Position = new Vector2(0, 21);
            body.Add(subtitle);

            countText = SwaetTheme.Label("共 0 首", 9f, SwaetTheme.TextFaint);
            countText.Anchor = Anchor.TopRight;
            countText.Origin = Anchor.TopRight;
            countText.Position = new Vector2(-66, 1);
            body.Add(countText);

            queueText = SwaetTheme.Label("队列空", 8.5f, SwaetTheme.PinkSoft);
            queueText.Anchor = Anchor.TopRight;
            queueText.Origin = Anchor.TopRight;
            queueText.Position = new Vector2(-66, 18);
            body.Add(queueText);

            body.Add(new SwaetIconButton(FontAwesome.Solid.Sync, () => RefreshLibrary(), 22)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Position = new Vector2(-30, 0),
            });

            body.Add(new SwaetIconButton(OsuIcon.Cross, () => Close(), 22)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
            });

            var tabs = new FillFlowContainer
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Position = new Vector2(0, tabs_y),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
            };

            libraryTab = new SwaetIconButton(OsuIcon.Music, () => SelectTab(PlayerTab.Library), 26);
            favoritesTab = new SwaetIconButton(FontAwesome.Solid.Star, () => SelectTab(PlayerTab.Favorites), 26);
            playlistsTab = new SwaetIconButton(FontAwesome.Solid.List, () => SelectTab(PlayerTab.Playlists), 26);
            queueTab = new SwaetIconButton(FontAwesome.Solid.Bars, () => SelectTab(PlayerTab.Queue), 26);
            tabs.Add(libraryTab);
            tabs.Add(favoritesTab);
            tabs.Add(playlistsTab);
            tabs.Add(queueTab);
            body.Add(tabs);

            var volume = new FillFlowContainer
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Position = new Vector2(0, tabs_y + 2),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(4, 0),
            };

            volume.Add(new Container
            {
                Size = new Vector2(14, 18),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Child = new SpriteIcon
                {
                    Icon = FontAwesome.Solid.VolumeUp,
                    Size = new Vector2(11),
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Colour = SwaetTheme.TextFaint,
                },
            });

            volumeSlider = new SwaetSlider
            {
                Width = 64,
                Height = 16,
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            };
            volumeSlider.ValueChanged += v =>
            {
                audio.VolumeTrack.Value = Math.Clamp(v, 0, 1);
                store.Volume = Math.Clamp(v, 0, 1);
                scheduleStoreSave();
            };
            volume.Add(volumeSlider);

            volumeText = SwaetTheme.Label("100%", 8.5f, SwaetTheme.TextFaint);
            volumeText.Anchor = Anchor.CentreLeft;
            volumeText.Origin = Anchor.CentreLeft;
            volumeText.Width = 30;
            volume.Add(volumeText);
            body.Add(volume);

            statusText = SwaetTheme.Label("", 9.5f, SwaetTheme.PinkSoft, FontWeight.SemiBold);
            statusText.Anchor = Anchor.BottomLeft;
            statusText.Origin = Anchor.BottomLeft;
            statusText.Position = new Vector2(2, -1);
            statusText.RelativeSizeAxes = Axes.X;
            statusText.Width = 1;
            statusText.Alpha = 0;
            body.Add(statusText);

            body.Add(new Box
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 1,
                Position = new Vector2(0, 75),
                Colour = SwaetTheme.Divider,
            });

            contentHost = new Container
            {
                RelativeSizeAxes = Axes.X,
                Width = 1,
            };
            body.Add(contentHost);

            BuildLibraryView();
            BuildFavoritesView();
            BuildPlaylistsView();
            BuildPlaylistDetailView();
            BuildQueueView();

            contentHost.Add(libraryView);
            contentHost.Add(favoritesView);
            contentHost.Add(playlistsView);
            contentHost.Add(playlistDetailView);
            contentHost.Add(queueView);

            musicMenu = new SwaetMusicMenu();
            AddInternal(musicMenu);

            SelectTab(PlayerTab.Library, instant: true);
            RebuildLibrary();
            RebuildFavorites();
            RebuildPlaylists();
            RebuildQueue();
        }

        private void BuildLibraryView()
        {
            libraryView = new Container
            {
                RelativeSizeAxes = Axes.Both,
            };

            var searchRow = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 34,
            };

            var searchHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Right = 88 },
            };

            librarySearch = new SwaetMusicTextBox
            {
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 32,
                FontSize = 12.5f,
                PlaceholderText = "搜索歌曲 / 歌手 / 谱师 / 难度…",
                OnEscape = () => Close(),
                Masking = true,
                CornerRadius = SwaetTheme.ControlCorner,
            };

            librarySearch.Current.BindValueChanged(v =>
            {
                if (libraryClear != null)
                    libraryClear.Alpha = string.IsNullOrEmpty(v.NewValue) ? 0 : 1;

                ScheduleLibraryRebuild();
            }, true);

            searchHost.Add(librarySearch);
            searchRow.Add(searchHost);

            libraryClear = new SwaetIconButton(OsuIcon.Cross, () => librarySearch.Text = "", 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-30, 0),
                Alpha = 0,
            };
            searchRow.Add(libraryClear);

            searchRow.Add(new SwaetIconButton(OsuIcon.Play, () => PlayAllLibrary(), 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-58, 0),
            });

            searchRow.Add(new SwaetIconButton(FontAwesome.Solid.Random, () => PlayAllLibrary(shuffle: true), 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
            });

            libraryView.Add(searchRow);

            var scrollHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Top = 42 },
            };

            libraryScroll = new SwaetMusicScroll
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = true,
                ScrollbarOverlapsContent = false,
            };

            libraryFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 4),
                Padding = new MarginPadding { Right = 12, Bottom = 8 },
            };

            libraryScroll.Add(libraryFlow);
            scrollHost.Add(libraryScroll);
            libraryView.Add(scrollHost);
        }

        private void BuildFavoritesView()
        {
            favoritesView = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                X = 10000,
            };

            var header = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 30,
            };

            var label = SwaetTheme.Label("收藏", 11, SwaetTheme.TextMuted, FontWeight.SemiBold);
            label.Anchor = Anchor.CentreLeft;
            label.Origin = Anchor.CentreLeft;
            label.X = 2;
            header.Add(label);

            header.Add(new SwaetIconButton(FontAwesome.Solid.Random, () => PlayAllFavorites(shuffle: true), 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
            });

            header.Add(new SwaetIconButton(OsuIcon.Play, () => PlayAllFavorites(), 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-30, 0),
            });

            favoritesView.Add(header);

            favoritesScroll = new SwaetMusicScroll
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = true,
                ScrollbarOverlapsContent = false,
            };

            favoritesFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 4),
                Padding = new MarginPadding { Right = 12, Bottom = 8 },
            };

            favoritesScroll.Add(favoritesFlow);

            var scrollHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Top = 34 },
            };

            scrollHost.Add(favoritesScroll);
            favoritesView.Add(scrollHost);
        }

        private void BuildPlaylistsView()
        {
            playlistsView = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                X = 10000,
            };

            newPlaylistButton = new SwaetIconButton(FontAwesome.Solid.Plus, BeginCreatePlaylist, 28)
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
            };
            playlistsView.Add(newPlaylistButton);

            createPlaylistRow = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 30,
                Alpha = 0,
                X = 10000,
            };

            var nameHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Right = 62 },
            };

            playlistNameBox = new SwaetMusicTextBox
            {
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 30,
                FontSize = 12,
                PlaceholderText = "歌单名称，回车创建",
                OnEscape = CancelCreatePlaylist,
                Masking = true,
                CornerRadius = 9,
            };

            playlistNameBox.OnCommit += (_, _) => CreatePlaylistFromBox();
            nameHost.Add(playlistNameBox);
            createPlaylistRow.Add(nameHost);

            createPlaylistButton = new SwaetIconButton(FontAwesome.Solid.Check, CreatePlaylistFromBox, 26)
            {
                Accent = true,
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-30, 0),
            };
            createPlaylistRow.Add(createPlaylistButton);
            createPlaylistRow.Add(new SwaetIconButton(OsuIcon.Cross, CancelCreatePlaylist, 26)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
            });

            playlistsView.Add(createPlaylistRow);

            var scrollHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Top = 38 },
            };

            playlistsScroll = new SwaetMusicScroll
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = true,
                ScrollbarOverlapsContent = false,
            };

            playlistsFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 5),
                Padding = new MarginPadding { Right = 12, Bottom = 8 },
            };

            playlistsScroll.Add(playlistsFlow);
            scrollHost.Add(playlistsScroll);
            playlistsView.Add(scrollHost);
        }

        private void BuildPlaylistDetailView()
        {
            playlistDetailView = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                X = 10000,
            };

            backButton = new SwaetIconButton(OsuIcon.LeftCircle, BackToPlaylists, 26)
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
            };
            playlistDetailView.Add(backButton);

            detailName = SwaetTheme.Label("", 13, SwaetTheme.Text, FontWeight.SemiBold);
            detailName.Anchor = Anchor.TopLeft;
            detailName.Origin = Anchor.TopLeft;
            detailName.Position = new Vector2(34, 0);
            detailName.RelativeSizeAxes = Axes.X;
            detailName.Width = 0.55f;
            playlistDetailView.Add(detailName);

            detailCount = SwaetTheme.Label("", 9, SwaetTheme.TextFaint);
            detailCount.Anchor = Anchor.TopLeft;
            detailCount.Origin = Anchor.TopLeft;
            detailCount.Position = new Vector2(34, 17);
            playlistDetailView.Add(detailCount);

            playAllButton = new SwaetIconButton(OsuIcon.Play, () => PlayPlaylist(detailPlaylist), 28)
            {
                Accent = true,
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Position = new Vector2(-34, 0),
            };
            playlistDetailView.Add(playAllButton);

            playlistDetailView.Add(new SwaetIconButton(FontAwesome.Solid.Random, () => PlayPlaylist(detailPlaylist, shuffle: true), 28)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Position = new Vector2(-66, 0),
            });

            deletePlaylistButton = new SwaetIconButton(FontAwesome.Solid.Trash, () => AskDeletePlaylist(detailPlaylist), 28)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
            };
            playlistDetailView.Add(deletePlaylistButton);

            var searchHost = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 32,
                Y = 34,
            };

            var searchBoxHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Right = 30 },
            };

            detailSearch = new SwaetMusicTextBox
            {
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 32,
                FontSize = 12,
                PlaceholderText = "搜索并添加歌曲…",
                OnEscape = () => BackToPlaylists(),
                Masking = true,
                CornerRadius = 9,
            };

            detailSearch.Current.BindValueChanged(v =>
            {
                if (detailClear != null)
                    detailClear.Alpha = string.IsNullOrEmpty(v.NewValue) ? 0 : 1;

                RebuildDetail();
            }, true);

            searchBoxHost.Add(detailSearch);
            searchHost.Add(searchBoxHost);

            detailClear = new SwaetIconButton(OsuIcon.Cross, () => detailSearch.Text = "", 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Alpha = 0,
            };
            searchHost.Add(detailClear);
            playlistDetailView.Add(searchHost);

            var scrollHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Top = 74 },
            };

            detailScroll = new SwaetMusicScroll
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = true,
                ScrollbarOverlapsContent = false,
            };

            detailFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 4),
                Padding = new MarginPadding { Right = 12, Bottom = 8 },
            };

            detailScroll.Add(detailFlow);
            scrollHost.Add(detailScroll);
            playlistDetailView.Add(scrollHost);

            // ★ 2026-11-08：删除歌单先弹确认，防止误点垃圾桶。
            deleteConfirmLayer = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                X = 10000,
            };

            deleteConfirmLayer.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(0, 0, 0, 150),
            });

            deleteConfirmCard = new Container
            {
                Size = new Vector2(306, 142),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Masking = true,
                CornerRadius = SwaetTheme.CardCorner,
                BorderThickness = 1,
                BorderColour = new Color4(255, 155, 180, 76),
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = 18,
                    Colour = new Color4(0, 0, 0, 150),
                },
            };

            deleteConfirmCard.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = ColourInfo.GradientVertical(new Color4(36, 17, 29, 252), new Color4(16, 8, 14, 254)),
            });

            var confirmTitle = SwaetTheme.Label("删除这个歌单？", 14, SwaetTheme.Text, FontWeight.Bold);
            confirmTitle.Anchor = Anchor.TopLeft;
            confirmTitle.Origin = Anchor.TopLeft;
            confirmTitle.Position = new Vector2(18, 16);
            deleteConfirmCard.Add(confirmTitle);

            deleteConfirmText = SwaetTheme.Label("", 10.5f, SwaetTheme.TextMuted);
            deleteConfirmText.Anchor = Anchor.TopLeft;
            deleteConfirmText.Origin = Anchor.TopLeft;
            deleteConfirmText.Position = new Vector2(18, 42);
            deleteConfirmText.RelativeSizeAxes = Axes.X;
            deleteConfirmText.Width = 0.9f;
            deleteConfirmCard.Add(deleteConfirmText);

            var confirmButtons = new FillFlowContainer
            {
                Anchor = Anchor.BottomRight,
                Origin = Anchor.BottomRight,
                Position = new Vector2(-16, -14),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(8, 0),
            };

            confirmButtons.Add(new SwaetTextButton("取消", HideDeleteConfirm, height: 30, minWidth: 78));
            confirmButtons.Add(new SwaetTextButton("删除", ConfirmDeletePlaylist, height: 30, minWidth: 78, danger: true));
            deleteConfirmCard.Add(confirmButtons);

            deleteConfirmLayer.Add(new SwaetMusicDismissLayer(HideDeleteConfirm,
                position => deleteConfirmCard.ReceivePositionalInputAt(position)));
            deleteConfirmLayer.Add(deleteConfirmCard);

            playlistDetailView.Add(deleteConfirmLayer);
        }

        private void BuildQueueView()
        {
            queueView = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                X = 10000,
            };

            clearQueueButton = new SwaetIconButton(FontAwesome.Solid.Trash, clearQueue, 28)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
            };
            queueView.Add(clearQueueButton);

            var scrollHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Top = 32 },
            };

            queueScroll = new SwaetMusicScroll
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = true,
                ScrollbarOverlapsContent = false,
            };

            queueFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 4),
                Padding = new MarginPadding { Right = 12, Bottom = 8 },
            };

            queueScroll.Add(queueFlow);
            scrollHost.Add(queueScroll);
            queueView.Add(scrollHost);
        }

        private void BuildNowCard()
        {
            nowCard = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = now_height,
                Anchor = Anchor.BottomLeft,
                Origin = Anchor.BottomLeft,
                Masking = true,
                CornerRadius = 12,
                BorderThickness = 1,
                BorderColour = new Color4(255, 174, 211, 58),
            };

            nowCard.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(9, 5, 9, 226),
            });

            var nowBody = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Horizontal = 10, Vertical = 8 },
            };
            nowCard.Add(nowBody);

            nowDisc = new SwaetDiscVisual(38)
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
            };
            nowBody.Add(nowDisc);

            nowTitle = SwaetTheme.Label("还没有播放", 12.5f, SwaetTheme.Text, FontWeight.SemiBold);
            nowTitle.Anchor = Anchor.TopLeft;
            nowTitle.Origin = Anchor.TopLeft;
            nowTitle.Position = new Vector2(48, 0);
            nowTitle.RelativeSizeAxes = Axes.X;
            nowTitle.Width = 0.62f;
            nowBody.Add(nowTitle);

            nowArtist = SwaetTheme.Label("从曲库或歌单里选一首", 10, SwaetTheme.TextFaint);
            nowArtist.Anchor = Anchor.TopLeft;
            nowArtist.Origin = Anchor.TopLeft;
            nowArtist.Position = new Vector2(48, 20);
            nowArtist.RelativeSizeAxes = Axes.X;
            nowArtist.Width = 0.62f;
            nowBody.Add(nowArtist);

            nowTime = SwaetTheme.Label("0:00 / 0:00", 9.5f, SwaetTheme.TextMuted);
            nowTime.Anchor = Anchor.TopRight;
            nowTime.Origin = Anchor.TopRight;
            nowTime.Position = new Vector2(0, 26);
            nowBody.Add(nowTime);

            var progressHost = new Container
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 18,
                Y = 44,
                Padding = new MarginPadding { Right = 80 },
            };

            progressSlider = new SwaetSlider
            {
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 18,
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            };
            progressSlider.ValueChanged += seekTo;
            progressHost.Add(progressSlider);
            nowBody.Add(progressHost);

            var transport = new FillFlowContainer
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Position = new Vector2(0, 68),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
            };

            transport.Add(new SwaetIconButton(OsuIcon.Prev, previous, 28)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            });

            playPauseButton = new SwaetTextButton("播放", togglePlay, accent: true, height: 28, minWidth: 62, fontSize: 11);
            playPauseButton.Anchor = Anchor.CentreLeft;
            playPauseButton.Origin = Anchor.CentreLeft;
            transport.Add(playPauseButton);

            transport.Add(new SwaetIconButton(OsuIcon.Next, () => next(false), 28)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            });

            modeButton = new SwaetTextButton("顺序", cycleMode, height: 28, minWidth: 54, fontSize: 10.5f);
            modeButton.Anchor = Anchor.CentreLeft;
            modeButton.Origin = Anchor.CentreLeft;
            transport.Add(modeButton);
            nowBody.Add(transport);

            var volume = new FillFlowContainer
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Position = new Vector2(0, 68),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(5, 0),
            };

            var volumeIcon = new Container
            {
                Size = new Vector2(16, 18),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Child = new SpriteIcon
                {
                    Icon = FontAwesome.Solid.VolumeUp,
                    Size = new Vector2(12),
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Colour = SwaetTheme.TextFaint,
                },
            };
            volume.Add(volumeIcon);

            volumeSlider = new SwaetSlider
            {
                Width = 76,
                Height = 18,
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            };
            volumeSlider.ValueChanged += v =>
            {
                audio.VolumeTrack.Value = Math.Clamp(v, 0, 1);
                store.Volume = Math.Clamp(v, 0, 1);
                scheduleStoreSave();
            };
            volume.Add(volumeSlider);

            volumeText = SwaetTheme.Label("100%", 9, SwaetTheme.TextFaint);
            volumeText.Anchor = Anchor.CentreLeft;
            volumeText.Origin = Anchor.CentreLeft;
            volumeText.Width = 34;
            volume.Add(volumeText);

            nowBody.Add(volume);
            body.Add(nowCard);
        }

        // ==================== 布局 ====================

        protected override void Update()
        {
            base.Update();

            try
            {
                // ★ 2026-11-14：自动切歌不再挂在这里 —— 面板收起（Alpha=0）时
                //   Drawable.IsPresent=false，Update 根本不跑，歌播完就不会切下一首。
                //   现在由 SwaetSidebar.Update（始终存在）每帧调用 TickAutoAdvance()。

                if (DrawWidth < 40 || DrawHeight < 80)
                    return;

                if ((DrawSize - lastLayoutSize).Length > 0.5f)
                    layout();

                if (IsOpen)
                    updatePlaybackUi();
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "音乐播放器更新失败（已忽略）");
            }
        }

        /// <summary>
        /// 每帧检查当前曲目是否播完（由 SwaetSidebar 驱动，**不依赖播放器面板是否展开**）。
        /// </summary>
        public void TickAutoAdvance()
        {
            if (!IsLoaded)
                return;

            try
            {
                updateAutoAdvance();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "音乐播放器：自动切歌检查失败（已忽略）");
            }
        }

        private void layout()
        {
            if (body.DrawWidth < 40 || body.DrawHeight < 80)
                return;

            lastLayoutSize = DrawSize;

            contentHost.Y = content_y;
            contentHost.Height = Math.Max(80, body.DrawHeight - content_y - 18);
        }

        private void SelectTab(PlayerTab tab, bool instant = false)
        {
            HideDeleteConfirm();
            activeTab = tab;

            libraryView.Alpha = tab == PlayerTab.Library ? 1 : 0;
            favoritesView.Alpha = tab == PlayerTab.Favorites ? 1 : 0;
            playlistsView.Alpha = tab == PlayerTab.Playlists ? 1 : 0;
            queueView.Alpha = tab == PlayerTab.Queue ? 1 : 0;

            libraryView.X = tab == PlayerTab.Library ? 0 : 10000;
            favoritesView.X = tab == PlayerTab.Favorites ? 0 : 10000;
            playlistsView.X = tab == PlayerTab.Playlists ? 0 : 10000;
            queueView.X = tab == PlayerTab.Queue ? 0 : 10000;

            playlistDetailView.Alpha = 0;
            playlistDetailView.X = 10000;
            detailPlaylist = null;

            libraryTab.Accent = tab == PlayerTab.Library;
            favoritesTab.Accent = tab == PlayerTab.Favorites;
            playlistsTab.Accent = tab == PlayerTab.Playlists;
            queueTab.Accent = tab == PlayerTab.Queue;

            if (tab == PlayerTab.Playlists)
                RebuildPlaylists();

            if (tab == PlayerTab.Queue)
                RebuildQueue();

            if (instant)
                return;
        }

        private void ShowPlaylist(SwaetMusicPlaylist playlist)
        {
            HideDeleteConfirm();
            detailPlaylist = playlist;
            playlistsView.Alpha = 0;
            playlistsView.X = 10000;
            playlistDetailView.Alpha = 1;
            playlistDetailView.X = 0;
            detailSearch.Text = "";

            detailName.Text = Short(playlist.DisplayName, 20);
            detailCount.Text = $"{playlist.Tracks.Count} 首";

            RebuildDetail();
            SwaetLog.Log($"音乐播放器：打开歌单「{playlist.DisplayName}」（{playlist.Tracks.Count} 首）");
        }

        private void BackToPlaylists()
        {
            HideDeleteConfirm();
            detailPlaylist = null;
            playlistDetailView.Alpha = 0;
            playlistDetailView.X = 10000;
            playlistsView.Alpha = 1;
            playlistsView.X = 0;
            SelectTab(PlayerTab.Playlists);
        }

        // ==================== 曲库 ====================

        private void RefreshLibrary(bool announce = true)
        {
            try
            {
                library.Refresh(beatmaps);
                libraryLoaded = true;
                libraryRefreshedAt = Time.Current;

                if (countText != null)
                    countText.Text = $"共 {library.Count} 首";

                RebuildLibrary();
                RebuildFavorites();
                RebuildPlaylists();

                if (detailPlaylist != null)
                    RebuildDetail();

                if (announce)
                    showStatus($"已刷新：{library.Count} 首");

                SwaetLog.Log($"音乐播放器：刷新曲库 {library.Count} 首");
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "音乐播放器：刷新曲库失败");
                showStatus("刷新曲库失败");
            }
        }

        private void ScheduleLibraryRebuild()
        {
            int token = ++libraryRebuildToken;

            Scheduler.AddDelayed(() =>
            {
                if (token == libraryRebuildToken)
                    RebuildLibrary();
            }, 150);
        }

        private void RebuildQueue()
        {
            if (queueFlow == null)
                return;

            queueFlow.Clear();

            // 正常播放器：队列页顶部固定“正在播放”，下面只列“接下来”。
            if (current != null)
                queueFlow.Add(nowPlayingRow(current));

            int shown = 0;

            for (int i = 0; i < queue.Count; i++)
            {
                if (current != null && queue[i].Track.Matches(current.Track))
                    continue;

                int index = i;
                queueFlow.Add(new SwaetQueueRow(shown++, queue[i], false,
                    () => PlayAt(index),
                    () => RemoveQueueAt(index)));
            }

            if (shown == 0)
            {
                string hint = current != null
                    ? (playSource != null
                        ? mode == SwaetPlayMode.Sequential
                            ? $"「{playSourceLabel}」已播完（顺序播放会停在这里）。"
                            : $"「{playSourceLabel}」的队列播完后按「{ModeLabel(mode)}」继续。右键歌曲可加入下一首。"
                        : "接下来没有待播歌曲；当前曲目结束后按播放模式继续。右键歌曲可加入下一首。")
                    : "播放队列是空的。在歌曲上右键 → 添加到下一首 / 队列末尾。";

                queueFlow.Add(emptyRow(hint));
            }
        }

        private static Container nowPlayingRow(SwaetMusicEntry entry)
        {
            var row = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 46,
                Masking = true,
                CornerRadius = 8,
                BorderThickness = 1,
                BorderColour = new Color4(255, 145, 196, 128),
                Margin = new MarginPadding { Right = 2, Bottom = 3 },
            };

            row.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(255, 102, 170, 24),
            });

            row.Add(new SpriteIcon
            {
                Icon = OsuIcon.Play,
                Size = new Vector2(12),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                X = 11,
                Colour = SwaetTheme.PinkSoft,
            });

            var title = SwaetTheme.Label("正在播放 · " + Short(entry.Track.DisplayTitle, 24),
                11.5f, SwaetTheme.Text, FontWeight.SemiBold);
            title.Anchor = Anchor.TopLeft;
            title.Origin = Anchor.TopLeft;
            title.Position = new Vector2(32, 5);
            title.RelativeSizeAxes = Axes.X;
            title.Width = 0.78f;
            row.Add(title);

            var artist = SwaetTheme.Label(Short(entry.Track.DisplayArtist, 30), 9, SwaetTheme.TextFaint);
            artist.Anchor = Anchor.TopLeft;
            artist.Origin = Anchor.TopLeft;
            artist.Position = new Vector2(32, 24);
            artist.RelativeSizeAxes = Axes.X;
            artist.Width = 0.78f;
            row.Add(artist);

            return row;
        }

        private void RemoveQueueAt(int index)
        {
            if (index < 0 || index >= queue.Count)
                return;

            bool wasCurrent = index == queueIndex;
            queue.RemoveAt(index);

            if (queue.Count == 0)
            {
                queueIndex = -1;
                libraryLoop = playSource == null;
            }
            else if (wasCurrent)
            {
                libraryLoop = false;
                queueIndex = Math.Min(index, queue.Count - 1);
                PlayAt(queueIndex);
            }
            else
            {
                libraryLoop = false;

                if (index < queueIndex)
                    queueIndex--;
            }

            ScheduleRebuildAll();
            showStatus(queue.Count == 0
                ? "队列已空，当前曲目结束后全曲库循环"
                : wasCurrent ? "已移除当前曲目" : "已从队列移除");
        }

        private void clearQueue()
        {
            queue.Clear();
            queueIndex = -1;
            libraryLoop = true;
            playSource = null;
            playSourceLabel = "";
            RebuildQueue();
            showStatus(current == null ? "队列已清空" : "队列已清空，当前曲目结束后全曲库循环");
        }

        private void RebuildLibrary()
        {
            if (libraryFlow == null)
                return;

            libraryFlow.Clear();

            string query = librarySearch?.Text ?? string.Empty;
            var results = library.Search(query, 80);

            if (query.Length == 0 && library.Count == 0)
            {
                libraryFlow.Add(emptyRow("还没有扫描到本地谱面。点右上角刷新，或先去选歌界面导入谱面。"));
                return;
            }

            if (results.Count == 0)
            {
                libraryFlow.Add(emptyRow("没有找到匹配的歌曲。试试歌手名、谱师名或难度名。"));
                return;
            }

            foreach (var entry in results)
            {
                libraryFlow.Add(new SwaetTrackRow(
                    entry,
                    isCurrent(entry.Track),
                    () => PlayNow(entry),
                    (target, position, _) => openEntryMenu(target, position, null)));
            }

            if (query.Length == 0 && library.Count > results.Count)
                libraryFlow.Add(hintRow($"只显示前 {results.Count} 首，输入关键词继续筛选（共 {library.Count} 首）"));
        }

        private void RebuildFavorites()
        {
            if (favoritesFlow == null)
                return;

            favoritesFlow.Clear();

            var entries = store.Favorites.Select(library.Resolve)
                                 .Where(e => e != null)
                                 .Select(e => e!)
                                 .ToList();

            if (entries.Count == 0)
            {
                favoritesFlow.Add(emptyRow("还没有收藏。在歌曲上右键 → 收藏。"));
                return;
            }

            foreach (var entry in entries)
            {
                favoritesFlow.Add(new SwaetTrackRow(
                    entry,
                    isCurrent(entry.Track),
                    () => PlayNow(entry),
                    (target, position, _) => openEntryMenu(target, position, null)));
            }
        }

        private void RebuildPlaylists()
        {
            if (playlistsFlow == null)
                return;

            playlistsFlow.Clear();

            if (store.Playlists.Count == 0)
            {
                playlistsFlow.Add(emptyRow("还没有歌单。点「＋ 新建歌单」，给它起个名字，再从曲库里加歌。"));
                return;
            }

            foreach (var playlist in store.Playlists)
            {
                playlistsFlow.Add(new SwaetPlaylistCard(
                    playlist,
                    () => ShowPlaylist(playlist),
                    () => PlayPlaylist(playlist)));
            }
        }

        private void RebuildDetail()
        {
            if (detailFlow == null || detailPlaylist == null)
                return;

            detailFlow.Clear();

            var playlist = detailPlaylist;
            detailName.Text = Short(playlist.DisplayName, 20);
            detailCount.Text = $"{playlist.Tracks.Count} 首";

            string query = detailSearch?.Text ?? string.Empty;

            if (query.Length > 0)
            {
                var results = library.Search(query, 60);

                if (results.Count == 0)
                {
                    detailFlow.Add(emptyRow("没有找到匹配的歌曲。"));
                    return;
                }

                foreach (var entry in results)
                {
                    detailFlow.Add(new SwaetTrackRow(
                        entry,
                        isCurrent(entry.Track),
                        () => PlayNow(entry),
                        (target, position, _) => openEntryMenu(target, position, playlist),
                        playlist));
                }

                return;
            }

            var resolved = new List<SwaetMusicEntry>();

            foreach (var track in playlist.Tracks)
            {
                var entry = library.Resolve(track);

                if (entry == null)
                {
                    detailFlow.Add(missingRow(track));
                    continue;
                }

                resolved.Add(entry);
            }

            if (resolved.Count == 0 && playlist.Tracks.Count == 0)
            {
                detailFlow.Add(emptyRow("歌单还是空的。在上面的搜索框里搜歌，右键 → 添加到歌单。"));
                return;
            }

            foreach (var entry in resolved)
            {
                detailFlow.Add(new SwaetTrackRow(
                    entry,
                    isCurrent(entry.Track),
                    () => PlayNow(entry),
                    (target, position, _) => openEntryMenu(target, position, playlist),
                    playlist));
            }
        }

        private static Container emptyRow(string text) => labelledRow(text, 54, 11);

        private static Container hintRow(string text) => labelledRow(text, 34, 10);

        private static Container missingRow(SwaetMusicTrack track) => labelledRow($"已不在本地：{Short(track.DisplayTitle, 26)}", 46, 10.5f);

        private static Container labelledRow(string text, float height, float fontSize)
        {
            var label = SwaetTheme.Label(text, fontSize, SwaetTheme.TextFaint);
            label.Anchor = Anchor.Centre;
            label.Origin = Anchor.Centre;

            var row = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = height,
            };

            row.Add(label);
            return row;
        }

        // ==================== 收藏 / 歌单操作 ====================

        private bool isFavorite(SwaetMusicTrack track) => store.Favorites.Any(f => f.Matches(track));

        private bool isCurrent(SwaetMusicTrack track) => current != null && current.Track.Matches(track);

        private void openEntryMenu(SwaetMusicEntry entry, Vector2 screenPosition, SwaetMusicPlaylist? contextPlaylist)
        {
            var items = new List<MusicMenuItem>
            {
                new MusicMenuItem(FontAwesome.Solid.Star,
                    isFavorite(entry.Track) ? "取消收藏" : "收藏",
                    () => ToggleFavorite(entry)),
                new MusicMenuItem(OsuIcon.Next, "添加到下一首", () => QueueNext(entry)),
                new MusicMenuItem(FontAwesome.Solid.Plus, "添加到队列末尾", () => QueueAppend(entry)),
                new MusicMenuItem(FontAwesome.Solid.List, "添加到歌单",
                    () => showPlaylistPicker(entry, screenPosition, contextPlaylist)),
            };

            if (contextPlaylist != null && contextPlaylist.Tracks.Any(t => t.Matches(entry.Track)))
            {
                items.Add(new MusicMenuItem(OsuIcon.Cross, "从当前歌单移除",
                    () => RemoveTrackFromPlaylist(contextPlaylist, entry), danger: true));
            }

            musicMenu.ShowAt(screenPosition, items);
        }

        private void showPlaylistPicker(SwaetMusicEntry entry, Vector2 screenPosition, SwaetMusicPlaylist? contextPlaylist)
        {
            var items = new List<MusicMenuItem>
            {
                new MusicMenuItem(OsuIcon.LeftCircle, "返回",
                    () => openEntryMenu(entry, screenPosition, contextPlaylist)),
            };

            if (store.Playlists.Count == 0)
            {
                items.Add(new MusicMenuItem(FontAwesome.Solid.Plus, "还没有歌单，去新建",
                    () =>
                    {
                        SelectTab(PlayerTab.Playlists);
                        BeginCreatePlaylist();
                    }));
            }
            else
            {
                foreach (var playlist in store.Playlists.Take(8))
                {
                    var target = playlist;
                    items.Add(new MusicMenuItem(FontAwesome.Solid.List,
                        target.DisplayName,
                        () => AddTrackToPlaylist(target, entry)));
                }
            }

            musicMenu.ShowAt(screenPosition, items);
        }

        private void ToggleFavorite(SwaetMusicEntry entry)
        {
            if (isFavorite(entry.Track))
            {
                store.Favorites.RemoveAll(f => f.Matches(entry.Track));
                showStatus("已取消收藏");
            }
            else
            {
                store.Favorites.Add(entry.Track.Clone());
                showStatus("已加入收藏");
            }

            store.Save();
            ScheduleRebuildAll();
        }

        private void BeginCreatePlaylist()
        {
            newPlaylistButton.Alpha = 0;
            createPlaylistRow.Alpha = 1;
            createPlaylistRow.X = 0;
            playlistNameBox.Text = "";
            focus(playlistNameBox);
        }

        private void CancelCreatePlaylist()
        {
            createPlaylistRow.Alpha = 0;
            createPlaylistRow.X = 10000;
            newPlaylistButton.Alpha = 1;
            playlistNameBox.Text = "";
        }

        private void CreatePlaylistFromBox()
        {
            string name = playlistNameBox.Text?.Trim() ?? string.Empty;

            if (name.Length == 0)
                    name = "未命名歌单";

            string baseName = name;
            int suffix = 2;

            while (store.Playlists.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = $"{baseName} ({suffix++})";

            var playlist = new SwaetMusicPlaylist { Name = name };
            store.Playlists.Add(playlist);
            store.Save();

            CancelCreatePlaylist();
            RebuildPlaylists();
            ShowPlaylist(playlist);
            showStatus($"已创建歌单：{name}");
        }

        /// <summary>点垃圾桶：先弹确认，不直接删。</summary>
        private void AskDeletePlaylist(SwaetMusicPlaylist? playlist)
        {
            if (playlist == null || deleteConfirmLayer == null)
                return;

            deleteConfirmPlaylist = playlist;
            deleteConfirmText.Text = $"「{Short(playlist.DisplayName, 18)}」和里面的 {playlist.Tracks.Count} 首歌会一起删除。";
            deleteConfirmLayer.Show();
            deleteConfirmLayer.Alpha = 0;
            deleteConfirmLayer.X = 0;
            deleteConfirmLayer.FadeTo(1, 120, Easing.OutQuint);
        }

        private void HideDeleteConfirm()
        {
            if (deleteConfirmLayer == null)
                return;

            deleteConfirmPlaylist = null;
            deleteConfirmLayer.Alpha = 0;
            deleteConfirmLayer.X = 10000;
        }

        private void ConfirmDeletePlaylist()
        {
            var playlist = deleteConfirmPlaylist;
            HideDeleteConfirm();

            if (playlist != null)
                DeletePlaylist(playlist);
        }

        private void DeletePlaylist(SwaetMusicPlaylist? playlist)
        {
            if (playlist == null)
                return;

            HideDeleteConfirm();
            store.Playlists.Remove(playlist);
            store.Save();

            if (detailPlaylist == playlist)
                BackToPlaylists();

            RebuildPlaylists();
            showStatus($"已删除歌单：{playlist.DisplayName}");
        }

        private void AddTrackToPlaylist(SwaetMusicPlaylist playlist, SwaetMusicEntry entry)
        {
            if (playlist.Tracks.Any(t => t.Matches(entry.Track)))
            {
                showStatus("这首歌已经在歌单里了");
                return;
            }

            playlist.Tracks.Add(entry.Track.Clone());
            store.Save();
            ScheduleRebuildAll();
            showStatus($"已加入「{playlist.DisplayName}」");
        }

        private void RemoveTrackFromPlaylist(SwaetMusicPlaylist playlist, SwaetMusicEntry entry)
        {
            playlist.Tracks.RemoveAll(t => t.Matches(entry.Track));
            store.Save();
            ScheduleRebuildAll();
            showStatus("已从歌单移除");
        }

        private void ScheduleRebuildAll()
        {
            if (rebuildQueued)
                return;

            rebuildQueued = true;

            Scheduler.Add(() =>
            {
                rebuildQueued = false;
                RebuildLibrary();
                RebuildFavorites();
                RebuildPlaylists();
                RebuildDetail();
                RebuildQueue();
            });
        }

        // ==================== 播放 ====================

        /// <summary>
        /// 点列表里的某一首：只播这一首，不把当前列表（搜索结果 / 收藏 / 歌单）
        /// 整体塞进队列。队列保持原样；上一首若还在队列里，就当作已经播完移除，
        /// 免得以后又轮回到它。
        /// </summary>
        private void PlayNow(SwaetMusicEntry entry)
        {
            if (!canSwitchBeatmap())
                return;

            if (current != null && !current.Track.Matches(entry.Track))
            {
                int old = queue.FindIndex(e => e.Track.Matches(current.Track));

                if (old >= 0)
                    queue.RemoveAt(old);
            }

            // 点的这首本来就在队列里时，把它标成当前；否则当前曲目不属于队列。
            queueIndex = queue.FindIndex(e => e.Track.Matches(entry.Track));
            libraryLoop = queue.Count == 0;

            // 单曲点播不再沿用上一份歌单来源，避免“列表循环”把旧歌单又翻出来。
            playSource = null;
            playSourceLabel = "";

            PlayEntry(entry);
            RebuildQueue();
            ScheduleRebuildAll();

            SwaetLog.Log($"音乐播放器：直接点播「{entry.Track.DisplayArtist} - {entry.Track.DisplayTitle}」" +
                         $"（不改列表队列，现有队列 {queue.Count} 首）");
        }

        private void PlayPlaylist(SwaetMusicPlaylist? playlist, bool shuffle = false)
        {
            if (playlist == null)
                return;

            var entries = playlist.Tracks.Select(library.Resolve)
                                 .Where(e => e != null)
                                 .Select(e => e!)
                                 .ToList();

            if (entries.Count == 0)
            {
                showStatus("这个歌单里还没有可播放的歌");
                return;
            }

            PlayAll(entries, $"歌单「{playlist.DisplayName}」", shuffle);
        }

        /// <summary>
        /// 正常播放器的“播放全部”：把整份列表作为本次播放的来源，队列从第一首开始。
        /// 单曲点播不会走这里，所以不会再把搜索结果整页塞进队列。
        /// </summary>
        private void PlayAll(List<SwaetMusicEntry> entries, string label, bool shuffle = false)
        {
            if (entries.Count == 0)
                return;

            if (shuffle)
                entries = entries.OrderBy(_ => Random.Shared.Next()).ToList();

            playSource = entries.ToList();
            playSourceLabel = label;

            queue.Clear();
            queue.AddRange(entries);
            libraryLoop = false;
            queueIndex = 0;

            PlayEntry(queue[0]);
            RebuildQueue();
            showStatus($"播放{label}（{entries.Count} 首{(shuffle ? " · 随机" : "")}）");
            ScheduleRebuildAll();
        }

        private void PlayAllFavorites(bool shuffle = false)
        {
            var entries = store.Favorites.Select(library.Resolve)
                                 .Where(e => e != null)
                                 .Select(e => e!)
                                 .ToList();

            if (entries.Count == 0)
            {
                showStatus("还没有收藏的歌");
                return;
            }

            PlayAll(entries, "收藏", shuffle);
        }

        private void PlayAllLibrary(bool shuffle = false)
        {
            string query = librarySearch?.Text ?? "";
            var entries = library.Search(query, 80).ToList();

            if (entries.Count == 0)
            {
                showStatus("当前列表没有可播放的歌");
                return;
            }

            PlayAll(entries, query.Length == 0 ? "曲库" : "搜索结果", shuffle);
        }

        private void PlayEntry(SwaetMusicEntry entry)
        {
            if (!canSwitchBeatmap())
                return;

            current = entry;
            ownsPlayback = true;
            lastTrackTime = 0;
            lastAutoAdvance = Time.Current;
            int token = ++playToken;

            updateNowText();

            try
            {
                var working = beatmaps.GetWorkingBeatmap(entry.Difficulty);
                bool same = gameBeatmap.Value?.BeatmapInfo?.ID == entry.Difficulty.ID;

                if (!same)
                    gameBeatmap.Value = working;

                // 选歌界面会把当前谱面 PrepareTrackForPreview：RestartPoint = 预览时间。
                // 播放器点歌必须从头开始，所以把 RestartPoint 拉回 0，并在新音轨加载后
                // 再补几次 seek，防止 SongSelect 随后又把预览点写回去。
                var track = musicController.CurrentTrack;
                track.RestartPoint = 0;
                track.Looping = true;

                bool started = musicController.Play(restart: true, requestedByUser: true);

                if (!started)
                {
                    ownsPlayback = false;
                    showStatus("现在不能控制播放");
                }
                else
                {
                    musicController.SeekTo(0);

                    // SongSelect 可能在紧接着的一帧里把 RestartPoint 写回预览点；
                    // 等它稳定后再回到 0 一次，之后不再打断播放。
                    Scheduler.AddDelayed(() =>
                    {
                        if (token != playToken || current == null || !current.Track.Matches(entry.Track) || !ownsPlayback)
                            return;

                        try
                        {
                            musicController.CurrentTrack.RestartPoint = 0;
                            musicController.SeekTo(0);
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "音乐播放器：回到开头失败（已忽略）");
                        }
                    }, 260);

                    showStatus($"正在播放：{Short(entry.Track.DisplayTitle, 18)}");
                }

                SwaetLog.Log($"音乐播放器：从头播放「{entry.Track.DisplayArtist} - {entry.Track.DisplayTitle}」" +
                             $"（{entry.Difficulty.DifficultyName}）{(same ? "同曲重播" : "已切换全局谱面")}");
            }
            catch (Exception e)
            {
                ownsPlayback = false;
                SwaetLog.Error(e, "音乐播放器：切歌失败");
                showStatus("切歌失败（谱面可能已失效）");
            }
        }

        private bool canSwitchBeatmap()
        {
            if (SwaetPlugin.Instance.Watcher?.InGameplay == true)
            {
                showStatus("打图时不能切谱面");
                return false;
            }

            if (SwaetPlugin.Instance.InEditor)
            {
                showStatus("编辑器里不能切谱面");
                return false;
            }

            return true;
        }

        private void togglePlay()
        {
            if (current == null)
            {
                if (queue.Count > 0)
                {
                    PlayAt(0);
                    return;
                }

                if (library.Count > 0)
                {
                    playFromLibrary(forward: true);
                    return;
                }

                showStatus("先选一首歌");
                return;
            }

            if (musicController.IsPlaying)
            {
                musicController.Stop(requestedByUser: true);
                return;
            }

            // 顺序播放把列表放完后音轨停在末尾；再按播放应从当前这首重新开始，
            // 而不是从“末尾”继续（MusicController 对已结束的音轨不会自动回到 0）。
            double trackLength = musicController.CurrentTrack.Length;

            if (trackLength > 0 && musicController.CurrentTrack.CurrentTime >= trackLength - 500)
            {
                PlayEntry(current);
                return;
            }

            musicController.CurrentTrack.Looping = true;
            musicController.Play(requestedByUser: true);
        }

        private void PlayAt(int index)
        {
            if (index < 0 || index >= queue.Count)
                return;

            libraryLoop = false;
            queueIndex = index;
            PlayEntry(queue[index]);
            Scheduler.Add(RebuildQueue);
        }

        private void previous()
        {
            if (current != null && musicController.CurrentTrack.CurrentTime > 3000)
            {
                musicController.SeekTo(0);
                return;
            }

            // 歌单 / 收藏的当前曲目已经被队列消费掉时，上一首仍应回到来源列表，
            // 而不是掉头去全曲库找“上一首”。
            if (playSource is { Count: > 0 } && current != null && queueIndex < 0)
            {
                int sourceIndex = playSource.FindIndex(e => e.Track.Matches(current.Track));

                if (sourceIndex >= 0)
                {
                    int previousIndex = (sourceIndex - 1 + playSource.Count) % playSource.Count;
                    libraryLoop = false;
                    queueIndex = -1;
                    PlayEntry(playSource[previousIndex]);
                    RebuildQueue();
                    showStatus($"上一首：{Short(playSource[previousIndex].Track.DisplayTitle, 18)}");
                    return;
                }
            }

            if (queue.Count > 0)
            {
                if (queueIndex >= 0)
                {
                    int index = queueIndex > 0 ? queueIndex - 1 : queue.Count - 1;
                    PlayAt(index);
                    return;
                }

                // 当前这首是从搜索 / 收藏直接点播的，不在队列里。
                // 不要把待播队列清掉，只回到曲库里的上一首。
                if (playFromLibrary(forward: false, keepQueue: true))
                    return;
            }

            if (playFromLibrary(forward: false))
                return;

            if (queue.Count > 0)
                PlayAt(queue.Count - 1);
        }

        private void next(bool auto)
        {
            // 单曲循环只影响“播完自动下一首”；手动点下一首仍然应该切歌。
            if (mode == SwaetPlayMode.RepeatOne && auto && current != null)
            {
                musicController.SeekTo(0);
                musicController.Play(requestedByUser: true);
                return;
            }

            if (consumeCurrentAndPlayNext())
                return;

            // 歌单 / 收藏 / 搜索列表的“播放全部”有来源快照：
            // 顺序播放在来源末尾停，列表循环重播来源，随机在来源里重新洗牌。
            if (playSource is { Count: > 0 })
            {
                if (mode == SwaetPlayMode.Sequential)
                {
                    stopAtSourceEnd();
                    return;
                }

                startSourceLoop(mode == SwaetPlayMode.Shuffle);
                return;
            }

            if (playFromLibrary(forward: true))
                return;

            if (!auto)
                showStatus("没有可播放的曲目");
        }

        private void startSourceLoop(bool shuffle)
        {
            if (playSource is not { Count: > 0 })
                return;

            var entries = playSource.ToList();

            if (shuffle && entries.Count > 1)
                entries = entries.OrderBy(_ => Random.Shared.Next()).ToList();

            queue.Clear();
            queue.AddRange(entries);
            queueIndex = 0;
            libraryLoop = false;

            PlayEntry(queue[0]);
            RebuildQueue();
            showStatus($"{(shuffle ? "随机" : "列表循环")}：{playSourceLabel}（{entries.Count} 首）");
        }

        private void stopAtSourceEnd()
        {
            try
            {
                // 不让音轨自己 loop，否则“顺序播放”会变成单曲循环。
                musicController.CurrentTrack.Looping = false;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "音乐播放器：停止列表循环失败（已忽略）");
            }

            ownsPlayback = false;
            libraryLoop = false;
            RebuildQueue();
            showStatus($"「{playSourceLabel}」播放完毕");
        }

        /// <summary>
        /// 队列里的当前曲目播完 / 手动下一首：把它从队列删掉，再播队列里的下一首。
        /// 删除后队列空时返回 false，交给全曲库循环接手。
        /// </summary>
        private bool consumeCurrentAndPlayNext()
        {
            if (queue.Count == 0)
                return false;

            int index = current == null ? -1 : queue.FindIndex(e => e.Track.Matches(current.Track));

            if (index < 0)
            {
                // 当前曲目不在队列里（例如全曲库循环），直接播队列第一首。
                PlayAt(0);
                return true;
            }

            queue.RemoveAt(index);

            if (queue.Count == 0)
            {
                queueIndex = -1;
                return false;
            }

            int nextIndex;

            if (mode == SwaetPlayMode.Shuffle)
                nextIndex = Random.Shared.Next(queue.Count);
            else
                nextIndex = index < queue.Count ? index : 0;

            PlayAt(nextIndex);
            return true;
        }

        /// <summary>
        /// 按当前模式从本地全曲库接着播。keepQueue = true 时保留待播队列
        /// （用于从搜索结果直接点播后按“上一首”）。
        /// </summary>
        private bool playFromLibrary(bool forward, bool keepQueue = false)
        {
            var all = library.All;

            if (all.Count == 0)
                return false;

            int currentIndex = -1;

            if (current != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Track.Matches(current.Track))
                    {
                        currentIndex = i;
                        break;
                    }
                }
            }

            int index;

            if (mode == SwaetPlayMode.Shuffle)
            {
                if (all.Count == 1)
                {
                    index = 0;
                }
                else
                {
                    do
                    {
                        index = Random.Shared.Next(all.Count);
                    } while (index == currentIndex);
                }
            }
            else if (currentIndex >= 0)
            {
                index = (currentIndex + (forward ? 1 : -1) + all.Count) % all.Count;
            }
            else
            {
                index = forward ? 0 : all.Count - 1;
            }

            bool wasAlreadyLooping = libraryLoop;
            libraryLoop = true;
            playSource = null;
            playSourceLabel = "";

            if (!keepQueue)
            {
                queue.Clear();
            }

            queueIndex = -1;

            PlayEntry(all[index]);
            RebuildQueue();

            if (!wasAlreadyLooping)
                showStatus(keepQueue ? "已回到曲库上一首，待播队列保留" : "队列播完，继续全曲库循环");

            return true;
        }

        private void cycleMode()
        {
            mode = mode switch
            {
                SwaetPlayMode.Sequential => SwaetPlayMode.Shuffle,
                SwaetPlayMode.Shuffle => SwaetPlayMode.RepeatOne,
                SwaetPlayMode.RepeatOne => SwaetPlayMode.RepeatAll,
                _ => SwaetPlayMode.Sequential,
            };

            store.PlayMode = mode;
            store.Save();
            updateModeText();
            showStatus($"播放模式：{ModeLabel(mode)}");
        }

        private void updateModeText()
        {
            if (modeButton != null)
                modeButton.Text = ModeLabel(mode);
        }

        private static string ModeLabel(SwaetPlayMode mode) => mode switch
        {
            SwaetPlayMode.Sequential => "顺序",
            SwaetPlayMode.Shuffle => "随机",
            SwaetPlayMode.RepeatOne => "单曲",
            _ => "列表",
        };

        private void QueueNext(SwaetMusicEntry entry)
        {
            libraryLoop = false;

            if (current == null || queue.Count == 0)
            {
                queue.Insert(0, entry);
                queueIndex = -1;
                RebuildQueue();
                showStatus("已加入队列，点播放开始");
                return;
            }

            int existing = queue.FindIndex(e => e.Track.Matches(entry.Track));

            if (existing == queueIndex)
            {
                showStatus("这首歌正在播放");
                return;
            }

            if (existing >= 0)
            {
                queue.RemoveAt(existing);

                if (existing < queueIndex)
                    queueIndex--;
            }

            int insertAt = Math.Clamp(queueIndex + 1, 0, queue.Count);
            queue.Insert(insertAt, entry);
            RebuildQueue();
            showStatus($"下一首：{Short(entry.Track.DisplayTitle, 18)}");
        }

        private void QueueAppend(SwaetMusicEntry entry)
        {
            if (current != null && current.Track.Matches(entry.Track))
            {
                showStatus("这首歌正在播放");
                return;
            }

            if (queue.Any(e => e.Track.Matches(entry.Track)))
            {
                showStatus("这首歌已经在队列里了");
                return;
            }

            queue.Add(entry);
            libraryLoop = false;
            RebuildQueue();
            showStatus($"已加入队列末尾：{Short(entry.Track.DisplayTitle, 18)}");
        }

        private void seekTo(double ratio)
        {
            if (current == null)
                return;

            double length = musicController.CurrentTrack.Length;

            if (length <= 0)
                length = current.Track.Length;

            if (length <= 0)
                return;

            musicController.SeekTo(Math.Clamp(ratio, 0, 1) * length);
        }

        /// <summary>
        /// 右边选歌界面换图时，播放器跟着换成同一首，进度直接读 MusicController 的全局音轨。
        /// 自己点歌引起的 bindable 变化要忽略，否则队列会被重置成单曲。
        /// </summary>
        private void onGameBeatmapChanged(ValueChangedEvent<WorkingBeatmap> change)
        {
            var working = change.NewValue;
            var entry = library.Find(working?.BeatmapSetInfo);

            if (ownsPlayback && current != null && (entry == null || entry.Track.Matches(current.Track)))
                return;

            if (entry == null)
            {
                if (working?.BeatmapSetInfo == null)
                    return;

                current = null;
                ownsPlayback = false;
                queueIndex = -1;
                playSource = null;
                playSourceLabel = "";
                RebuildQueue();
                ScheduleRebuildAll();
                return;
            }

            if (current != null && current.Track.Matches(entry.Track))
                return;

            // 右边选歌只同步“正在播放”和进度，不往播放队列里塞东西，也不清空用户队列。
            current = entry;
            ownsPlayback = false;
            queueIndex = queue.FindIndex(e => e.Track.Matches(entry.Track));

            RebuildQueue();
            ScheduleRebuildAll();
            SwaetLog.Log($"音乐播放器：跟随选歌切到「{entry.Track.DisplayArtist} - {entry.Track.DisplayTitle}」（不改队列）");
        }

        /// <summary>打开播放器时，把游戏里当前选中的谱面同步成“正在播放”，但不打断 / 不修改已有队列。</summary>
        private void syncCurrentFromGame()
        {
            var working = gameBeatmap.Value;
            var entry = library.Find(working?.BeatmapSetInfo);

            if (entry == null)
                return;

            if (current != null && current.Track.Matches(entry.Track))
                return;

            current = entry;

            if (ownsPlayback)
                return;

            queueIndex = queue.FindIndex(e => e.Track.Matches(entry.Track));
        }

        private void updatePlaybackUi()
        {
            if (Time.Current - lastNowUpdate < 100)
                return;

            lastNowUpdate = Time.Current;

            bool playing = current != null && musicController.IsPlaying;

            if (playPauseButton != null)
            {
                string text = playing ? "暂停" : "播放";

                if (playPauseButton.Text != text)
                    playPauseButton.Text = text;
            }

            if (nowDisc != null)
                nowDisc.Active = playing;

            double length = musicController.CurrentTrack.Length;

            if (length <= 0 && current != null)
                length = current.Track.Length;

            double position = musicController.CurrentTrack.CurrentTime;

            if (length <= 0)
                position = 0;

            if (progressSlider != null && !progressSlider.Dragging)
                progressSlider.SetValue(length > 0 ? Math.Clamp(position / length, 0, 1) : 0);

            string time = $"{FormatTime(position)} / {FormatTime(length)}";

            if (time != lastTimeText)
            {
                lastTimeText = time;

                if (nowTime != null)
                    nowTime.Text = time;
            }

            if (queueText != null)
            {
                int pending = queue.Count;

                if (current != null && queue.Any(e => e.Track.Matches(current.Track)))
                    pending--;

                string q = pending > 0
                    ? $"接下来 {pending}"
                    : playSource != null
                        ? $"待播 0 · {ModeLabel(mode)}"
                        : libraryLoop ? "全曲库循环" : "队列空";

                if (queueText.Text != q)
                    queueText.Text = q;
            }
        }

        private void updateAutoAdvance()
        {
            // 即使队列空了、面板收起了、甚至布局被压扁，也要继续检测：
            // 当前曲目结束后会交给队列 / 播放来源 / 全曲库循环接手。
            if (!ownsPlayback || current == null)
                return;

            // 打图 / 编辑器里全局谱面不能切：这时候到结尾也别动队列，
            // 等回到菜单再按位置自动接下一首。否则会反复尝试切图、状态栏刷屏。
            if (SwaetPlugin.Instance.Watcher?.InGameplay == true || SwaetPlugin.Instance.InEditor)
                return;

            var track = musicController.CurrentTrack;
            double length = track.Length;

            if (length < 1000)
            {
                lastTrackTime = track.CurrentTime;
                return;
            }

            double position = track.CurrentTime;
            double elapsed = Time.Current - lastAutoAdvance;

            bool shouldAdvance = SwaetMusicAdvance.ShouldAdvance(mode, position, length, lastTrackTime, elapsed);

            // 音轨停住了、又恰好停在结尾：也是放完（有些音轨不会自己 loop）。
            // 暂停在中间不算 —— 那只是用户按了暂停。
            if (!shouldAdvance && !track.IsRunning && SwaetMusicAdvance.StoppedAtEnd(position, length))
                shouldAdvance = true;

            if (shouldAdvance)
            {
                lastAutoAdvance = Time.Current;
                lastTrackTime = 0;
                SwaetLog.Log($"音乐播放器：曲目结束（{position / 1000:F1}/{length / 1000:F1}s），"
                             + $"自动下一首（模式 {ModeLabel(mode)}）");
                next(true);
                return;
            }

            lastTrackTime = position;
        }

        private void updateNowText()
        {
            if (nowTitle == null)
                return;

            if (current == null)
            {
                nowTitle.Text = "还没有播放";
                nowArtist.Text = "从曲库或歌单里选一首";
                return;
            }

            nowTitle.Text = Short(current.Track.DisplayTitle, 26);
            string creator = string.IsNullOrWhiteSpace(current.Track.Creator) ? "" : $" · {current.Track.Creator}";
            nowArtist.Text = Short($"{current.Track.DisplayArtist}{creator}", 34);
        }

        private void onVolumeChanged(ValueChangedEvent<double> volume)
        {
            double value = Math.Clamp(volume.NewValue, 0, 1);

            volumeSlider?.SetValue(value);

            if (volumeText != null)
                volumeText.Text = $"{Math.Round(value * 100)}%";

            store.Volume = value;
        }

        private void scheduleStoreSave()
        {
            int token = ++saveToken;

            Scheduler.AddDelayed(() =>
            {
                if (token == saveToken)
                    store.Save();
            }, 500);
        }

        private void showStatus(string text)
        {
            if (statusText == null)
                return;

            int token = ++statusToken;
            statusText.Text = Short(text, 34);
            statusText.Alpha = 1;

            Scheduler.AddDelayed(() =>
            {
                if (token == statusToken)
                    statusText.FadeTo(0, 420, Easing.OutQuint);
            }, 2600);
        }

        private void focus(Drawable drawable)
        {
            try
            {
                GetContainingFocusManager()?.ChangeFocus(drawable);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "音乐播放器：聚焦输入框失败（已忽略）");
            }
        }

        private static string FormatTime(double milliseconds)
        {
            if (double.IsNaN(milliseconds) || milliseconds < 0)
                milliseconds = 0;

            var time = TimeSpan.FromMilliseconds(milliseconds);
            return time.TotalHours >= 1
                ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
                : $"{time.Minutes}:{time.Seconds:00}";
        }

        private static string Short(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
                return text ?? string.Empty;

            return text[..Math.Max(1, max - 1)] + "…";
        }

        private enum PlayerTab
        {
            Library,
            Favorites,
            Playlists,
            Queue,
        }

        // ==================== 子控件 ====================

        private partial class SwaetMusicScroll : OsuScrollContainer
        {
            public SwaetMusicScroll()
            {
                Scrollbar.Margin = new MarginPadding { Left = 1, Right = 1 };
                Scrollbar.Width = 8;
            }
        }

        private partial class SwaetMusicTextBox : OsuTextBox
        {
            public Action? OnEscape { get; set; }

            public SwaetMusicTextBox()
            {
                Masking = true;
                CornerRadius = 9;
            }

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                if (e.Key == Key.Escape)
                {
                    OnEscape?.Invoke();
                    return true;
                }

                return base.OnKeyDown(e);
            }
        }

        private sealed class MusicMenuItem
        {
            public readonly IconUsage Icon;
            public readonly string Label;
            public readonly Action Action;
            public readonly bool Danger;

            public MusicMenuItem(IconUsage icon, string label, Action action, bool danger = false)
            {
                Icon = icon;
                Label = label;
                Action = action;
                Danger = danger;
            }
        }

        /// <summary>歌曲右键菜单：收藏、下一首、加歌单都收在这里，列表本身只留一个省略号。</summary>
        private partial class SwaetMusicMenu : CompositeDrawable
        {
            private readonly Container menu;
            private readonly FillFlowContainer items;

            public SwaetMusicMenu()
            {
                RelativeSizeAxes = Axes.Both;
                Alpha = 0;

                menu = new Container
                {
                    Width = 226,
                    AutoSizeAxes = Axes.Y,
                    Masking = true,
                    CornerRadius = 8,
                    BorderThickness = 1,
                    BorderColour = SwaetTheme.BorderStrong,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Radius = 16,
                        Colour = new Color4(0, 0, 0, 170),
                        Offset = new Vector2(0, 4),
                    },
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = new Color4(20, 10, 17, 253),
                        },
                    },
                };

                items = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding(4),
                    Spacing = new Vector2(0, 2),
                };

                menu.Add(items);
                AddInternal(new SwaetMusicDismissLayer(Close, position => menu.ReceivePositionalInputAt(position)));
                AddInternal(menu);

                Hide();
            }

            public void ShowAt(Vector2 screenPosition, List<MusicMenuItem> actions)
            {
                if (actions.Count == 0)
                    return;

                items.Clear();

                foreach (var item in actions)
                {
                    var captured = item;
                    items.Add(new SwaetMusicMenuButton(captured, () =>
                    {
                        Close();
                        captured.Action();
                    }));
                }

                Show();
                Alpha = 1;

                Vector2 local = ToLocalSpace(screenPosition);
                float estimatedHeight = actions.Count * 34 + 10;
                float x = Math.Clamp(local.X + 4, 8, Math.Max(8, DrawWidth - menu.Width - 8));
                float y = Math.Clamp(local.Y + 4, 8, Math.Max(8, DrawHeight - estimatedHeight - 8));

                menu.Position = new Vector2(x, y);
            }

            public void Close()
            {
                if (!IsPresent)
                    return;

                Alpha = 0;
                Hide();
            }
        }

        private partial class SwaetMusicDismissLayer : CompositeDrawable
        {
            private readonly Action close;
            private readonly Func<Vector2, bool> isInside;

            public SwaetMusicDismissLayer(Action close, Func<Vector2, bool> isInside)
            {
                this.close = close;
                this.isInside = isInside;
                RelativeSizeAxes = Axes.Both;
            }

            public override bool HandlePositionalInput => true;

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (isInside(e.ScreenSpaceMousePosition))
                    return false;

                close();
                return true;
            }

            protected override bool OnScroll(ScrollEvent e) => true;
        }

        private partial class SwaetMusicMenuButton : ClickableContainer
        {
            private readonly Container background;
            private readonly Action action;

            public SwaetMusicMenuButton(MusicMenuItem item, Action action)
            {
                this.action = action;
                Action = () => { };
                RelativeSizeAxes = Axes.X;
                Height = 34;
                Masking = true;
                CornerRadius = 8;

                Add(background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = item.Danger ? new Color4(255, 86, 112, 20) : new Color4(255, 240, 247, 8),
                    },
                });

                Add(new SpriteIcon
                {
                    Icon = item.Icon,
                    Size = new Vector2(12),
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Position = new Vector2(10, 0),
                    Colour = item.Danger ? new Color4(255, 155, 170, 255) : SwaetTheme.PinkSoft,
                });

                var label = SwaetTheme.Label(Short(item.Label, 22), 11.5f,
                    item.Danger ? new Color4(255, 185, 195, 255) : SwaetTheme.Text,
                    FontWeight.SemiBold);
                label.Anchor = Anchor.CentreLeft;
                label.Origin = Anchor.CentreLeft;
                label.Position = new Vector2(32, 0);
                label.RelativeSizeAxes = Axes.X;
                label.Width = 0.72f;
                Add(label);
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (e.Button != MouseButton.Left)
                    return false;

                action();
                return true;
            }

            protected override bool OnHover(HoverEvent e)
            {
                background.Colour = new Color4(255, 102, 170, 38);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.Colour = Color4.White;
                base.OnHoverLost(e);
            }
        }

        private partial class SwaetSlider : CompositeDrawable
        {
            private readonly Container track;
            private readonly Box fill;
            private readonly Circle thumb;
            private double value;
            private bool dragging;

            public event Action<double>? ValueChanged;

            public bool Dragging => dragging;

            public override bool HandlePositionalInput => true;

            public SwaetSlider()
            {
                Height = 18;
                Masking = false;

                AddInternal(track = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Width = 1,
                    Height = 4,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Masking = true,
                    CornerRadius = 2,
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = new Color4(255, 240, 247, 30),
                        },
                        fill = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Width = 0,
                            Colour = SwaetTheme.Pink,
                        },
                    },
                });

                AddInternal(thumb = new Circle
                {
                    Size = new Vector2(10),
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.Centre,
                    Colour = new Color4(255, 228, 241, 255),
                });
            }

            public void SetValue(double newValue)
            {
                value = Math.Clamp(newValue, 0, 1);
                updateVisuals();
            }

            private void updateVisuals()
            {
                if (track == null)
                    return;

                fill.Width = (float)value;
                thumb.X = (float)(value * DrawWidth);
            }

            protected override void Update()
            {
                base.Update();
                updateVisuals();
            }

            private void apply(Vector2 screenPosition)
            {
                float x = ToLocalSpace(screenPosition).X;
                double next = Math.Clamp(x / Math.Max(1, DrawWidth), 0, 1);

                if (Math.Abs(next - value) < 0.0001)
                    return;

                value = next;
                updateVisuals();
                ValueChanged?.Invoke(value);
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (e.Button != MouseButton.Left)
                    return false;

                dragging = true;
                apply(e.ScreenSpaceMousePosition);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e) => true;

            protected override void OnDrag(DragEvent e)
            {
                apply(e.ScreenSpaceMousePosition);
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                dragging = false;
            }

            protected override void OnMouseUp(MouseUpEvent e)
            {
                if (e.Button != MouseButton.Left)
                    return;

                dragging = false;
            }
        }

        /// <summary>队列里的一行：序号、歌名，右侧删除。点行本身跳到这首。</summary>
        private partial class SwaetQueueRow : ClickableContainer
        {
            private readonly Container background;

            public SwaetQueueRow(int index, SwaetMusicEntry entry, bool current, Action play, Action remove)
            {
                Action = play;
                RelativeSizeAxes = Axes.X;
                Height = 44;
                Masking = true;
                CornerRadius = 6;
                BorderThickness = 0;
                Margin = new MarginPadding { Right = 2 };

                Add(background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = current ? new Color4(255, 102, 170, 24) : new Color4(255, 240, 247, 7),
                    },
                });

                var number = SwaetTheme.Label((index + 1).ToString("00"), 9, SwaetTheme.TextFaint);
                number.Anchor = Anchor.CentreLeft;
                number.Origin = Anchor.CentreLeft;
                number.X = 10;
                Add(number);

                var title = SwaetTheme.Label(Short(entry.Track.DisplayTitle, 26), 11.5f, SwaetTheme.Text, FontWeight.SemiBold);
                title.Anchor = Anchor.TopLeft;
                title.Origin = Anchor.TopLeft;
                title.Position = new Vector2(34, 5);
                title.RelativeSizeAxes = Axes.X;
                title.Width = 0.70f;
                Add(title);

                var artist = SwaetTheme.Label(Short(entry.Track.DisplayArtist, 30), 9, SwaetTheme.TextFaint);
                artist.Anchor = Anchor.TopLeft;
                artist.Origin = Anchor.TopLeft;
                artist.Position = new Vector2(34, 23);
                artist.RelativeSizeAxes = Axes.X;
                artist.Width = 0.70f;
                Add(artist);

                Add(new SwaetIconButton(OsuIcon.Cross, remove, 24)
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Position = new Vector2(-6, 0),
                });
            }

            protected override bool OnHover(HoverEvent e)
            {
                background.FadeColour(SwaetTheme.CardHover, 130, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeColour(Color4.White, 160, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }

        /// <summary>一行歌曲：整行点击播放，右边的小按钮分别收藏 / 下一首 / 添加 / 移除。</summary>
        private partial class SwaetTrackRow : ClickableContainer
        {
            private readonly Container background;
            private readonly SwaetMusicEntry entry;
            private readonly Action<SwaetMusicEntry, Vector2, SwaetMusicPlaylist?> context;
            private readonly SwaetMusicPlaylist? contextPlaylist;
            private readonly bool current;

            public SwaetTrackRow(SwaetMusicEntry entry, bool current, Action play,
                                 Action<SwaetMusicEntry, Vector2, SwaetMusicPlaylist?> context,
                                 SwaetMusicPlaylist? contextPlaylist = null)
            {
                this.entry = entry;
                this.current = current;
                this.context = context;
                this.contextPlaylist = contextPlaylist;

                Action = play;
                RelativeSizeAxes = Axes.X;
                Height = 44;
                Masking = true;
                CornerRadius = 6;
                BorderThickness = 1;
                BorderColour = current ? new Color4(255, 145, 196, 128) : new Color4(255, 176, 211, 24);
                Margin = new MarginPadding { Right = 2 };

                Add(background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = current ? new Color4(255, 102, 170, 26) : new Color4(255, 240, 247, 8),
                    },
                });

                Add(new Box
                {
                    RelativeSizeAxes = Axes.Y,
                    Width = 2,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Colour = SwaetTheme.Pink,
                    Alpha = current ? 1 : 0,
                });

                var trackTitle = SwaetTheme.Label(Short(entry.Track.DisplayTitle, 34), 12.5f, SwaetTheme.Text, FontWeight.SemiBold);
                trackTitle.Anchor = Anchor.TopLeft;
                trackTitle.Origin = Anchor.TopLeft;
                trackTitle.Position = new Vector2(11, 6);
                trackTitle.RelativeSizeAxes = Axes.X;
                trackTitle.Width = 0.78f;
                Add(trackTitle);

                string sub = $"{entry.Track.DisplayArtist} · {entry.Track.DifficultyName}";
                var trackSub = SwaetTheme.Label(Short(sub, 42), 9.5f, SwaetTheme.TextFaint);
                trackSub.Anchor = Anchor.TopLeft;
                trackSub.Origin = Anchor.TopLeft;
                trackSub.Position = new Vector2(11, 25);
                trackSub.RelativeSizeAxes = Axes.X;
                trackSub.Width = 0.78f;
                Add(trackSub);

                var lengthLabel = SwaetTheme.Label(FormatTime(entry.Track.Length), 9.5f, SwaetTheme.TextFaint);
                lengthLabel.Anchor = Anchor.CentreRight;
                lengthLabel.Origin = Anchor.CentreRight;
                lengthLabel.Position = new Vector2(-34, 0);
                Add(lengthLabel);

                Add(new SwaetIconButton(OsuIcon.EllipsisHorizontal,
                    () => this.context(entry, ToScreenSpace(new Vector2(DrawWidth - 18, DrawHeight / 2)), contextPlaylist), 24)
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Position = new Vector2(-4, 0),
                });
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (e.Button == MouseButton.Right)
                {
                    context(entry, e.ScreenSpaceMousePosition, contextPlaylist);
                    return true;
                }

                return base.OnMouseDown(e);
            }

            protected override bool OnHover(HoverEvent e)
            {
                background.FadeColour(current ? new Color4(255, 102, 170, 40) : SwaetTheme.CardHover, 130, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeColour(Color4.White, 160, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }

        private partial class SwaetPlaylistCard : ClickableContainer
        {
            private readonly Container background;

            public SwaetPlaylistCard(SwaetMusicPlaylist playlist, Action open, Action play)
            {
                Action = open;
                RelativeSizeAxes = Axes.X;
                Height = 48;
                Masking = true;
                CornerRadius = 6;
                BorderThickness = 1;
                BorderColour = new Color4(255, 176, 211, 30);
                Margin = new MarginPadding { Right = 2 };

                Add(background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = new Color4(255, 240, 247, 9),
                    },
                });

                Add(new SpriteIcon
                {
                    Icon = FontAwesome.Solid.List,
                    Size = new Vector2(13),
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Position = new Vector2(13, 0),
                    Colour = SwaetTheme.PinkSoft,
                });

                var playlistName = SwaetTheme.Label(Short(playlist.DisplayName, 24), 12.5f, SwaetTheme.Text, FontWeight.SemiBold);
                playlistName.Anchor = Anchor.TopLeft;
                playlistName.Origin = Anchor.TopLeft;
                playlistName.Position = new Vector2(34, 8);
                playlistName.RelativeSizeAxes = Axes.X;
                playlistName.Width = 0.62f;
                Add(playlistName);

                var playlistCount = SwaetTheme.Label($"{playlist.Tracks.Count} 首", 9.5f, SwaetTheme.TextFaint);
                playlistCount.Anchor = Anchor.TopLeft;
                playlistCount.Origin = Anchor.TopLeft;
                playlistCount.Position = new Vector2(34, 27);
                Add(playlistCount);

                Add(new SwaetIconButton(OsuIcon.Play, play, 26)
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Position = new Vector2(-8, 0),
                });

                Add(new SpriteText
                {
                    Text = "›",
                    Font = SwaetTheme.Ui(20, FontWeight.SemiBold),
                    Colour = SwaetTheme.PinkSoft,
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Position = new Vector2(-38, 0),
                });
            }

            protected override bool OnHover(HoverEvent e)
            {
                background.FadeColour(SwaetTheme.CardHover, 130, Easing.OutQuint);
                this.ScaleTo(1.006f, 130, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeColour(Color4.White, 160, Easing.OutQuint);
                this.ScaleTo(1f, 160, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }
    }
}


