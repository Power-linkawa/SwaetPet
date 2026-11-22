using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace SwaetPet
{
    /// <summary>
    /// 侧边栏标题栏里的迷你播放条：歌曲名、进度、上一首 / 播放暂停 / 下一首 / 模式。
    /// 展开后的曲库面板只是“选歌”，真正一直露在外面的就是这一条。
    /// </summary>
    internal partial class SwaetMusicBar : ClickableContainer
    {
        private readonly SwaetMusicPlayer player;
        private readonly OsuSpriteText title;
        private readonly OsuSpriteText artist;
        private readonly OsuSpriteText time;
        private readonly SwaetSeekBar progress;
        private readonly FillFlowContainer controls;
        private readonly SwaetIconButton playButton;
        private readonly SwaetIconButton modeButton;

        private double nextRefresh;
        private bool compact;
        private string lastTitle = string.Empty;
        private string lastArtist = string.Empty;
        private string lastTime = string.Empty;

        public bool Compact
        {
            get => compact;
            set
            {
                if (compact == value)
                    return;

                compact = value;
                artist.Alpha = compact ? 0 : 1;
                time.Alpha = compact ? 0 : 1;
                layout();
            }
        }

        /// <summary>右键标题栏播放条时，把位置交给播放器弹收藏 / 下一首 / 歌单菜单。</summary>
        public Action<Vector2>? ContextRequested { get; set; }

        public SwaetMusicBar(SwaetMusicPlayer player)
        {
            this.player = player;

            Height = 38;
            Masking = true;
            CornerRadius = 9;
            BorderThickness = 1;
            BorderColour = SwaetMusicTheme.RowBorder;

            Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = SwaetMusicTheme.Surface,
            });

            title = SwaetTheme.Label("还没有播放", 11f, SwaetMusicTheme.Text, FontWeight.SemiBold);
            title.Anchor = Anchor.TopLeft;
            title.Origin = Anchor.TopLeft;
            title.Position = new Vector2(10, 2);
            Add(title);

            artist = SwaetTheme.Label("点右侧 CD 打开曲库", 8f, SwaetMusicTheme.TextFaint);
            artist.Anchor = Anchor.TopLeft;
            artist.Origin = Anchor.TopLeft;
            artist.Position = new Vector2(10, 16);
            Add(artist);

            time = SwaetTheme.Label("0:00 / 0:00", 8f, SwaetMusicTheme.TextFaint);
            time.Anchor = Anchor.TopRight;
            time.Origin = Anchor.TopRight;
            time.Position = new Vector2(-10, 2);
            Add(time);

            progress = new SwaetSeekBar(7)
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Height = 10,
            };
            progress.ValueChanged += ratio => this.player.SeekToRatio(ratio);
            Add(progress);

            controls = new FillFlowContainer
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-4, 0),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(1, 0),
            };

            controls.Add(new SwaetIconButton(OsuIcon.Prev, this.player.PlayPrevious, 22, corner: 11)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            });

            playButton = new SwaetIconButton(FontAwesome.Solid.Play, this.player.TogglePlayback, 22, corner: 11)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                IconColour = SwaetMusicTheme.AccentLight,
            };
            controls.Add(playButton);

            controls.Add(new SwaetIconButton(OsuIcon.Next, this.player.PlayNext, 22, corner: 11)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            });

            modeButton = new SwaetIconButton(FontAwesome.Solid.Bars, this.player.CyclePlayMode, 22, corner: 11)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            };
            controls.Add(modeButton);

            Add(controls);

            layout();
        }

        private void layout()
        {
            if (DrawWidth < 20)
                return;

            float controlsWidth = Math.Max(84, controls.DrawWidth);

            title.Width = compact
                ? Math.Max(30, DrawWidth - 10 - controlsWidth - 12)
                : Math.Max(40, DrawWidth - 10 - 64);

            artist.Width = title.Width;

            progress.X = 10;
            progress.Y = compact ? 21 : 24;
            progress.Width = Math.Max(40, DrawWidth - 10 - controlsWidth - 16);
        }

        protected override void Update()
        {
            base.Update();

            if (Time.Current < nextRefresh)
                return;

            nextRefresh = Time.Current + 100;

            if (DrawWidth > 20)
                layout();

            string currentTitle = Short(player.CurrentTitle, compact ? 16 : 28);
            string currentArtist = Short(player.CurrentArtist, compact ? 20 : 34);
            string currentTime = player.TimeText;

            if (title.Text != currentTitle)
                title.Text = currentTitle;

            if (artist.Text != currentArtist)
                artist.Text = currentArtist;

            if (time.Text != currentTime)
                time.Text = currentTime;

            bool playing = player.IsPlaying;

            if ((playButton.Icon.Equals(FontAwesome.Solid.Pause)) != playing)
                playButton.Icon = playing ? FontAwesome.Solid.Pause : FontAwesome.Solid.Play;

            playButton.IconColour = playing ? SwaetMusicTheme.AccentLight : SwaetMusicTheme.TextMuted;

            IconUsage modeIcon = player.PlayMode switch
            {
                SwaetPlayMode.Shuffle => FontAwesome.Solid.Random,
                SwaetPlayMode.RepeatOne => FontAwesome.Solid.Sync,
                SwaetPlayMode.RepeatAll => FontAwesome.Solid.Redo,
                _ => FontAwesome.Solid.Bars,
            };

            if (!modeButton.Icon.Equals(modeIcon))
                modeButton.Icon = modeIcon;

            if (!progress.Dragging)
                progress.SetValue(player.ProgressRatio);
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button == MouseButton.Right)
            {
                ContextRequested?.Invoke(e.ScreenSpaceMousePosition);
                return true;
            }

            return base.OnMouseDown(e);
        }

        private static string Short(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
                return text ?? string.Empty;

            return text[..Math.Max(1, max - 1)] + "…";
        }
    }
}
