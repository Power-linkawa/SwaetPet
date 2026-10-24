using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SwaetPet
{
    /// <summary>
    /// .osu 文本解析器 —— 逐行移植 ManiaMapAnalyser by Leo_Black 的
    /// <c>js/parser/osuFileParser.js</c>（339 行）+ <c>js/parser/noteColumn.js</c>。
    ///
    /// 为什么要它：那个计数器的**整套难度链**（Sunny / Azusa / Daniel / LN 窗口）都是
    /// 从这里解析出来的 <see cref="ParsedChart"/> 上算的 —— 数值要跟卡片一模一样，
    /// 就必须用同一份输入。（<see cref="SunnyDiff"/> 当初只吃 lazer 的音符表，
    /// 是因为它只算 star/lnRatio；后面的 Azusa、LN 窗口还要 noteTypes/noteEnds/
    /// timingPoints/breaks，所以补上这一层。）
    ///
    /// ⚠️ 移植规矩同 <see cref="SunnyDiff"/>：一切按 JS 的**逐字语义**来 ——
    ///    <c>parseFloat</c>/<c>parseInt</c> 的「读前缀」行为、<c>Math.trunc</c>、
    ///    <c>Math.round</c>（**不是** C# 的银行家舍入）、
    ///    <c>Array.sort</c> 的**稳定性**、<c>&amp; 128</c> 判长条……都得对齐。
    /// </summary>
    public sealed class OsuTextParser
    {
        private readonly string osuText;

        private double od = -1;
        private int columnCount = -1;
        private readonly List<int> columns = new();
        private readonly List<double> noteStarts = new();
        private readonly List<double> noteEnds = new();
        private readonly List<int> noteTypes = new();
        private string? gameMode;
        private string status = "init";
        private double lnRatio;
        private Dictionary<int, List<double>> noteTimes = new();
        private readonly Dictionary<string, string> metaData = new();
        private List<double[]> breaks = new();
        private List<double[]> objectIntervals = new();
        private List<double[]> timingPoints = new();

        public OsuTextParser(string osuText)
        {
            this.osuText = osuText ?? "";
        }

        /// <summary>JS 的 <c>stringToInt</c>：<c>Math.trunc(Number.parseFloat(value))</c>。</summary>
        internal static double ParseFloatPrefix(string? value)
        {
            if (value == null)
                return double.NaN;

            int i = 0;
            int n = value.Length;

            while (i < n && char.IsWhiteSpace(value[i]))
                i++;

            int start = i;

            if (i < n && (value[i] == '+' || value[i] == '-'))
                i++;

            int digitsStart = i;

            while (i < n && value[i] >= '0' && value[i] <= '9')
                i++;

            if (i < n && value[i] == '.')
            {
                i++;

                while (i < n && value[i] >= '0' && value[i] <= '9')
                    i++;
            }

            if (i == digitsStart || (i == digitsStart + 1 && value[digitsStart] == '.'))
                return double.NaN;

            // 指数部分（.osu 里基本不出现，但 parseFloat 认它）
            if (i < n && (value[i] == 'e' || value[i] == 'E'))
            {
                int save = i;
                i++;

                if (i < n && (value[i] == '+' || value[i] == '-'))
                    i++;

                int expStart = i;

                while (i < n && value[i] >= '0' && value[i] <= '9')
                    i++;

                if (i == expStart)
                    i = save;
            }

            string slice = value.Substring(start, i - start);

            return double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : double.NaN;
        }

        /// <summary>JS 的 <c>Number.parseInt(v, 10)</c>：只读整数前缀，读不到就是 NaN。</summary>
        internal static double ParseIntPrefix(string? value)
        {
            if (value == null)
                return double.NaN;

            int i = 0;
            int n = value.Length;

            while (i < n && char.IsWhiteSpace(value[i]))
                i++;

            int start = i;

            if (i < n && (value[i] == '+' || value[i] == '-'))
                i++;

            int digitsStart = i;

            while (i < n && value[i] >= '0' && value[i] <= '9')
                i++;

            if (i == digitsStart)
                return double.NaN;

            string slice = value.Substring(start, i - start);

            return double.TryParse(slice, NumberStyles.Integer, CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : double.NaN;
        }

        private static int stringToInt(string value)
        {
            double v = ParseFloatPrefix(value);

            if (double.IsNaN(v))
                return int.MinValue; // JS 里是 NaN；调用点都在 try 里，NaN 会走到 status="Fail"

            return (int)Math.Truncate(v);
        }

        /// <summary>JS 的 <c>Math.round</c>：.5 一律往上（C# 的 Math.Round 是银行家舍入，不能用）。</summary>
        private static double jsRound(double x) => Math.Floor(x + 0.5);

        private static int bisectRight(List<double> arr, double target)
        {
            int lo = 0;
            int hi = arr.Count;

            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;

                if (arr[mid] <= target)
                    lo = mid + 1;
                else
                    hi = mid;
            }

            return lo;
        }

        private static int xToColumn(int x, int keys)
        {
            int col = (int)Math.Truncate(x / 512.0 * keys);

            if (col < 0)
                col = 0;

            if (col > keys - 1)
                col = keys - 1;

            return col;
        }

        private void parseEventLine(string eventLine)
        {
            if (string.IsNullOrEmpty(eventLine) || eventLine.StartsWith("//", StringComparison.Ordinal))
                return;

            var parts = eventLine.Split(',').Select(p => p.Trim()).ToArray();

            if (parts.Length < 3)
                return;

            if (parts[0] != "2" && parts[0] != "Break")
                return;

            double breakStart = ParseIntPrefix(parts[1]);
            double breakEnd = ParseIntPrefix(parts[2]);

            if (double.IsNaN(breakStart) || double.IsNaN(breakEnd))
                return;

            if (breakEnd > breakStart)
                breaks.Add(new[] { breakStart, breakEnd });
        }

        private void parseHitObject(string objectLine)
        {
            var parts = objectLine.Split(',');

            if (parts.Length < 5)
                return;

            try
            {
                int x = stringToInt(parts[0]);
                int column = 0;

                if (columnCount > 0)
                    column = xToColumn(x, columnCount);

                columns.Add(column);

                double noteStart = ParseIntPrefix(parts[2]);
                double noteType = ParseIntPrefix(parts[3]);
                noteStarts.Add(noteStart);
                noteTypes.Add((int)noteType);

                double noteEnd = noteStart;

                if ((((int)noteType) & 128) != 0 && parts.Length >= 6)
                {
                    string[] lastParamChunk = parts[5].Split(':');
                    noteEnd = ParseIntPrefix(lastParamChunk[0]);
                }

                noteEnds.Add(noteEnd);
            }
            catch
            {
                status = "Fail";
            }
        }

        private void parseTimingPointLine(string timingLine)
        {
            if (string.IsNullOrEmpty(timingLine) || timingLine.StartsWith("//", StringComparison.Ordinal))
                return;

            var parts = timingLine.Split(',').Select(p => p.Trim()).ToArray();

            if (parts.Length < 2)
                return;

            double t = Math.Truncate(ParseFloatPrefix(parts[0]));
            double beatLength = ParseFloatPrefix(parts[1]);
            double uninherited = parts.Length > 6 && !string.IsNullOrEmpty(parts[6])
                ? ParseIntPrefix(parts[6])
                : 1;

            if (!double.IsNaN(t) && !double.IsNaN(beatLength) && uninherited == 1 && beatLength > 0)
                timingPoints.Add(new[] { t, beatLength });
        }

        public void Process()
        {
            var lines = osuText.Split('\n');

            bool inMetadataSection = false;
            bool inEventsSection = false;
            bool inTimingSection = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();

                if (line.Length == 0)
                    continue;

                if (line == "[Metadata]")
                {
                    inMetadataSection = true;
                    inEventsSection = false;
                    inTimingSection = false;
                    continue;
                }

                if (line == "[Events]")
                {
                    inMetadataSection = false;
                    inEventsSection = true;
                    inTimingSection = false;
                    continue;
                }

                if (line == "[TimingPoints]")
                {
                    inMetadataSection = false;
                    inEventsSection = false;
                    inTimingSection = true;
                    continue;
                }

                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    inMetadataSection = false;
                    inEventsSection = false;
                    inTimingSection = false;
                }

                if (inMetadataSection && line.Contains(":", StringComparison.Ordinal))
                {
                    int splitIdx = line.IndexOf(':', StringComparison.Ordinal);
                    string key = line.Substring(0, splitIdx).Trim();
                    string value = line.Substring(splitIdx + 1).Trim();
                    metaData[key] = value;
                }

                if (inEventsSection)
                    parseEventLine(line);

                if (inTimingSection)
                    parseTimingPointLine(line);

                if (line.Contains("OverallDifficulty:", StringComparison.Ordinal))
                {
                    string[] split = line.Split(':');

                    if (split.Length > 1)
                    {
                        double parsed = ParseFloatPrefix(split[1].Trim());

                        if (!double.IsNaN(parsed))
                            od = parsed;
                    }
                }

                if (line.Contains("CircleSize:", StringComparison.Ordinal))
                {
                    string[] split = line.Split(':');

                    if (split.Length > 1)
                    {
                        string cs = split[1].Trim();
                        columnCount = cs == "0" ? 10 : stringToInt(cs);
                    }
                }

                if (line.Contains("Mode:", StringComparison.Ordinal))
                {
                    string[] split = line.Split(':');

                    if (split.Length > 1)
                    {
                        string mode = split[1].Trim();
                        gameMode = mode;

                        if (mode != "3")
                            status = "NotMania";
                    }
                }

                if (line == "[HitObjects]")
                {
                    for (int j = i + 1; j < lines.Length; j++)
                    {
                        string objLine = lines[j].Trim();

                        if (objLine.Length == 0)
                            continue;

                        parseHitObject(objLine);
                    }

                    break;
                }
            }

            lnRatio = GetLNRatio();
            noteTimes = GetNoteTimes();
            objectIntervals = GetObjectIntervals();

            if (timingPoints.Count == 0)
                timingPoints = new List<double[]> { new[] { 0.0, 500.0 } };

            timingPoints = timingPoints.OrderBy(tp => tp[0]).ToList();

            if (status != "Fail" && status != "NotMania")
                status = "OK";
        }

        public double GetBeatLengthAt(double timeMs)
        {
            if (timingPoints.Count == 0)
                return 500.0;

            var times = timingPoints.Select(tp => tp[0]).ToList();
            int idx = bisectRight(times, Math.Truncate(timeMs)) - 1;

            if (idx < 0)
                return timingPoints[0][1];

            return timingPoints[idx][1];
        }

        public double GetLNRatio()
        {
            int totalNotes = noteTypes.Count;

            if (totalNotes == 0)
                return 0;

            int lnCount = noteTypes.Count(t => (t & 128) != 0);
            return (double)lnCount / totalNotes;
        }

        public int GetColumnCount() => columnCount;

        public Dictionary<int, List<double>> GetNoteTimes()
        {
            var result = new Dictionary<int, List<double>>();

            for (int i = 0; i < columns.Count; i++)
            {
                int col = columns[i];
                double time = noteStarts[i];

                if (!result.TryGetValue(col, out var list))
                {
                    list = new List<double>();
                    result[col] = list;
                }

                list.Add(time);
            }

            foreach (var key in result.Keys.ToList())
                result[key].Sort();

            return result;
        }

        public List<double[]> GetObjectIntervals()
        {
            if (noteStarts.Count == 0)
                return new List<double[]>();

            var sortedStarts = noteStarts.OrderBy(s => s).ToList();
            var intervals = new List<double[]>();
            double? prevStart = null;

            foreach (double startTime in sortedStarts)
            {
                double interval = prevStart == null ? 0 : startTime - prevStart.Value;
                intervals.Add(new[] { startTime, interval });
                prevStart = startTime;
            }

            // ⚠️ JS 的 Array.sort 是稳定的：间隔一样时保持起始时间升序
            return intervals
                .OrderByDescending(pair => pair[1])
                .ThenBy(pair => pair[0])
                .ToList();
        }

        /// <summary>把每个长条换成「同一列的相邻两键之间」的长条（对应 JS 的 <c>modIN</c>）。</summary>
        public void ModIN()
        {
            var startsByCol = new Dictionary<int, List<double>>();

            for (int i = 0; i < columns.Count; i++)
            {
                int col = columns[i];
                double start = noteStarts[i];

                if (!startsByCol.TryGetValue(col, out var list))
                {
                    list = new List<double>();
                    startsByCol[col] = list;
                }

                list.Add(start);
            }

            var newObjects = new List<double[]>();

            foreach (var kv in startsByCol)
            {
                int col = kv.Key;
                var locations = kv.Value;
                locations.Sort();

                for (int i = 0; i < locations.Count - 1; i++)
                {
                    double startTime = locations[i];
                    double nextTime = locations[i + 1];
                    double duration = nextTime - startTime;
                    double beatLength = GetBeatLengthAt(nextTime);
                    duration = Math.Max(duration / 2, duration - beatLength / 4);

                    newObjects.Add(new[] { jsRound(startTime), col, jsRound(startTime + duration) });
                }
            }

            newObjects = newObjects
                .OrderBy(o => o[0])
                .ThenBy(o => o[1])
                .ToList();

            columns.Clear();
            noteStarts.Clear();
            noteTypes.Clear();
            noteEnds.Clear();

            foreach (var obj in newObjects)
            {
                columns.Add((int)obj[1]);
                noteStarts.Add(obj[0]);
                noteTypes.Add(128);
                noteEnds.Add(obj[2]);
            }

            breaks = new List<double[]>();
            lnRatio = GetLNRatio();
            noteTimes = GetNoteTimes();
            objectIntervals = GetObjectIntervals();
        }

        /// <summary>把所有长条变成普通键（对应 JS 的 <c>modHO</c>）。</summary>
        public void ModHO()
        {
            for (int i = 0; i < noteTypes.Count; i++)
            {
                if ((noteTypes[i] & 128) != 0)
                {
                    noteTypes[i] = 1;
                    noteEnds[i] = 0;
                }
            }

            lnRatio = GetLNRatio();
            noteTimes = GetNoteTimes();
            objectIntervals = GetObjectIntervals();
        }

        public ParsedChart GetParsedData() => new()
        {
            ColumnCount = columnCount,
            Columns = columns,
            NoteStarts = noteStarts,
            NoteEnds = noteEnds,
            NoteTypes = noteTypes,
            Od = od,
            GameMode = gameMode,
            Status = status,
            LnRatio = lnRatio,
            MetaData = metaData,
            Breaks = breaks,
            ObjectIntervals = objectIntervals,
            TimingPoints = timingPoints,
            NoteTimes = noteTimes,
        };
    }

    /// <summary>
    /// 解析结果（对应 JS 里 <c>parser.getParsedData()</c> 的那个对象）。
    ///
    /// ⚠️ 数组都是**引用**：JS 那边 <c>modIN/modHO</c> 会就地改这些数组，
    ///    这边保持一致（<see cref="OsuTextParser.ModIN"/> 直接改同一批 List）。
    /// </summary>
    public sealed class ParsedChart
    {
        public int ColumnCount { get; set; } = -1;
        public List<int> Columns { get; set; } = new();
        public List<double> NoteStarts { get; set; } = new();
        public List<double> NoteEnds { get; set; } = new();
        public List<int> NoteTypes { get; set; } = new();
        public double Od { get; set; } = -1;        public string? GameMode { get; set; }
        public string Status { get; set; } = "init";
        public double LnRatio { get; set; }
        public Dictionary<string, string> MetaData { get; set; } = new();
        public List<double[]> Breaks { get; set; } = new();
        public List<double[]> ObjectIntervals { get; set; } = new();
        public List<double[]> TimingPoints { get; set; } = new();
        public Dictionary<int, List<double>> NoteTimes { get; set; } = new();
    }
}
