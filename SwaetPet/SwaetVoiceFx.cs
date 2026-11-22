using System;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// 语音的「暖声」+「静音整理」处理。
    ///
    /// 暖声只做三件很轻的事，不改语速：
    ///   1) 180Hz 低架 +1.5dB —— 补一点胸腔，听着不那么薄；
    ///   2) 3.2kHz 峰值 -2.5dB —— 削掉「尖」的来源（齿音 / 硬反差的共振峰）；
    ///   3) 6.5kHz 高架 -1.5dB —— 压一点空气感，但不至于发闷。
    /// 滤波之后整条按真实峰值等比归一到 <see cref="targetPeak"/>，全程不削波（见 Process 里的说明）。
    ///
    /// 静音：接口每条前面会塞 0.3~0.9 秒、结尾 0.4~0.5 秒静音。单句播只是“反应慢”，
    /// 按逗号切段并行再拼起来，就变成每两句之间空将近一秒 —— 所以每段先剪掉首尾静音，
    /// 再按固定间隔拼回去（<see cref="MergeWithGap"/>）。
    ///
    /// 接口返回的是 16bit PCM wav；不是这个格式（或解析失败）就原样返回，
    /// 绝不因为“想做美化”把语音弄没。
    /// </summary>
    public static class SwaetVoiceFx
    {
        /// <summary>
        /// 暖声之后整条语音的峰值目标（约 -0.35dBFS）。
        /// 留 0.04 的余量：BASS 播放时会重采样到设备采样率，插值可能在采样点之间冲过 0dBFS，
        /// 贴着 1.0 输出就会被声卡再削一次 —— 那又回到「失真」了。
        /// </summary>
        private const double targetPeak = 0.96;

        /// <summary>
        /// 气声最多混到多响（噪声 RMS / 人声 RMS）。
        ///
        /// ★ 2026-11-22（用户：「更多一点气音」）：
        ///   实测 qwen-audio 的 instruction / [asmr] 标签**改不动音色** ——
        ///   同一句话、同一音高，只换指令，谱平坦度 0.2305 → 0.2323、5kHz 以上能量 0.149 → 0.139，
        ///   听感上只有语速/轻响的变化，没有「气」。所以气声只能在本地合成：
        ///   用一段 1.8~7kHz 的噪声，跟着人声包络走（只在出声时才有），按比例混进去。
        ///   0.10 是“明显能听出来但不盖住人声”的上限；默认 55 → 混 0.055。
        /// </summary>
        public const double MaxBreathMix = 0.10;

        /// <summary>气声滑杆（0~100）→ 噪声/人声的 RMS 比例。</summary>
        public static double BreathMix(int breath) => Math.Clamp(breath, 0, 100) / 100.0 * MaxBreathMix;

        public static byte[] Soften(byte[]? wav, int breath = 0)
        {
            if (wav == null || wav.Length < 44)
                return wav ?? Array.Empty<byte>();

            byte[] output = Process(wav, Math.Clamp(breath, 0, 100));
            return Normalize(output);
        }

        /// <summary>
        /// 剪掉开头 / 结尾的静音（各留 <paramref name="keepMs"/> 毫秒，并做 8ms 淡入淡出）。
        /// 全静音、格式不支持、解析失败都原样返回。
        /// </summary>
        public static byte[] Trim(byte[]? wav, int keepMs = 55)
        {
            if (wav == null || wav.Length < 44)
                return wav ?? Array.Empty<byte>();

            try
            {
                if (!TryRead(wav, out int channels, out int sampleRate, out int bits, out int dataOffset, out int dataLength))
                    return wav;

                if (bits != 16 || channels <= 0 || dataLength <= 0)
                    return wav;

                int frames = dataLength / (2 * channels);

                if (frames <= 0)
                    return wav;

                double peak = 0;

                for (int i = 0; i < frames; i++)
                {
                    int at = dataOffset + i * channels * 2;

                    for (int c = 0; c < channels; c++)
                    {
                        // ⚠️ 先转 int 再取绝对值：Math.Abs(short.MinValue) 会抛 OverflowException，
                        //    而 PCM 里 -32768 完全正常（实测每条语音都会踩到，剪静音直接整段失败）。
                        int raw = (short)(wav[at + c * 2] | (wav[at + c * 2 + 1] << 8));
                        double sample = Math.Abs(raw);

                        if (sample > peak)
                            peak = sample;
                    }
                }

                if (peak <= 0)
                    return wav;

                int threshold = (int)Math.Max(peak * 0.012, 16);
                int window = Math.Max(1, sampleRate / 100);   // 10ms 一帧
                int windows = frames / window;

                if (windows <= 0)
                    return wav;

                int first = -1;
                int last = -1;

                for (int w = 0; w < windows; w++)
                {
                    bool loud = false;

                    for (int i = w * window; i < (w + 1) * window && !loud; i++)
                    {
                        int at = dataOffset + i * channels * 2;

                        for (int c = 0; c < channels; c++)
                        {
                            int raw = (short)(wav[at + c * 2] | (wav[at + c * 2 + 1] << 8));
                            int sample = Math.Abs(raw);

                            if (sample >= threshold)
                            {
                                loud = true;
                                break;
                            }
                        }
                    }

                    if (loud)
                    {
                        if (first < 0)
                            first = w;

                        last = w;
                    }
                }

                if (first < 0)
                    return wav;

                int keep = Math.Max(0, keepMs) * sampleRate / 1000;
                int start = Math.Max(0, first * window - keep);
                int end = Math.Min(frames, (last + 1) * window + keep);

                if (start == 0 && end == frames)
                    return wav;

                int newFrames = end - start;
                var output = new byte[dataOffset + newFrames * channels * 2];
                Array.Copy(wav, 0, output, 0, dataOffset);

                int fade = Math.Min(newFrames / 2, Math.Max(1, sampleRate * 8 / 1000));

                for (int i = 0; i < newFrames; i++)
                {
                    double gain = 1;

                    if (i < fade)
                        gain = (double)i / fade;
                    else if (i >= newFrames - fade)
                        gain = (double)(newFrames - 1 - i) / fade;

                    for (int c = 0; c < channels; c++)
                    {
                        int src = dataOffset + (start + i) * channels * 2 + c * 2;
                        double sample = (short)(wav[src] | (wav[src + 1] << 8)) * gain;
                        int value = (int)Math.Round(Math.Clamp(sample, short.MinValue, short.MaxValue));
                        int dst = dataOffset + i * channels * 2 + c * 2;

                        output[dst] = (byte)value;
                        output[dst + 1] = (byte)(value >> 8);
                    }
                }

                WriteInt32(output, 4, output.Length - 8);
                WriteInt32(output, dataOffset - 4, newFrames * channels * 2);

                return output;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "语音剪静音失败（按原音频播放）");
                return wav;
            }
        }

        /// <summary>
        /// 把几段 wav 按固定间隔拼起来（各段应当已经 <see cref="Trim"/> 过）。
        /// 间隔用静音补，不再把每段自带的首尾静音一起叠进去。
        /// 格式不一致 / 解析失败返回 null，交给调用方回退。
        /// </summary>
        public static byte[]? MergeWithGap(System.Collections.Generic.IReadOnlyList<byte[]>? parts, int gapMs = 150)
        {
            if (parts == null || parts.Count == 0)
                return null;

            if (parts.Count == 1)
                return parts[0];

            try
            {
                if (!TryRead(parts[0], out int channels, out int sampleRate, out int bits, out int dataOffset, out _))
                    return null;

                if (bits != 16 || channels <= 0)
                    return null;

                int gapBytes = Math.Max(0, gapMs) * sampleRate / 1000 * channels * 2;
                int total = 0;
                var lengths = new int[parts.Count];
                var offsets = new int[parts.Count];

                for (int i = 0; i < parts.Count; i++)
                {
                    if (!TryRead(parts[i], out int ch, out int rate, out int b, out int offset, out int length)
                        || ch != channels || rate != sampleRate || b != bits)
                        return null;

                    offsets[i] = offset;
                    lengths[i] = length;
                    total += length;
                }

                total += gapBytes * (parts.Count - 1);

                var output = new byte[dataOffset + total];
                Array.Copy(parts[0], 0, output, 0, dataOffset);

                int pos = dataOffset;

                for (int i = 0; i < parts.Count; i++)
                {
                    if (i > 0)
                        pos += gapBytes;   // 新数组本来就是 0，直接留空

                    Array.Copy(parts[i], offsets[i], output, pos, lengths[i]);
                    pos += lengths[i];
                }

                WriteInt32(output, 4, output.Length - 8);
                WriteInt32(output, dataOffset - 4, total);

                return output;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "语音拼接失败（交给整句回退）");
                return null;
            }
        }

        /// <summary>
        /// 把 wav 头里的长度字段改对。
        /// 这个接口有时候把 data 长度写成 0x7FFFFFFF —— 播放器会一直读到文件外，
        /// 所以不管是原样播还是处理过，都要先修头。
        /// </summary>
        public static byte[] Normalize(byte[]? wav)
        {
            if (wav == null || wav.Length < 44)
                return wav ?? Array.Empty<byte>();

            try
            {
                if (!TryRead(wav, out _, out _, out _, out int dataOffset, out int dataLength))
                    return wav;

                var output = (byte[])wav.Clone();

                WriteInt32(output, 4, output.Length - 8);
                WriteInt32(output, dataOffset - 4, dataLength);

                return output;
            }
            catch
            {
                return wav;
            }
        }

        private static byte[] Process(byte[] wav, int breath)
        {
            try
            {
                if (!TryRead(wav, out int channels, out int sampleRate, out int bits, out int dataOffset, out int dataLength))
                    return wav;

                if (bits != 16 || channels <= 0 || dataLength <= 0)
                    return wav;

                int frames = dataLength / (2 * channels);

                if (frames <= 0)
                    return wav;

                double nyquist = sampleRate / 2.0;

                var low = new Biquad[channels];
                var peak = new Biquad[channels];
                var high = new Biquad[channels];

                // 24kHz 下 6.5k 还在奈奎斯特以内；低采样率的调用就跳过这一级。
                bool useHigh = nyquist > 7000;

                for (int c = 0; c < channels; c++)
                {
                    low[c] = Biquad.LowShelf(sampleRate, 180, 1.5);
                    peak[c] = Biquad.Peaking(sampleRate, 3200, -2.5, 1.0);

                    if (useHigh)
                        high[c] = Biquad.HighShelf(sampleRate, 6500, -1.5);
                }

                // ★ 2026-11-22（用户：「声音有点失真」）：
                //   老写法是一边滤波一边 Math.Clamp(sample,-1,1) 量化，然后再看峰值要不要缩。
                //   问题在于「先削再缩」：顶到 1.0 的采样点已经被压成一条平线，后面乘个系数只是把
                //   平顶整体变小，波形上的死平段还在 —— 听感就是发毛、发破。
                //   实测一条 3.2 秒的语音，暖声低架就顶上去了（EQ 后峰值 1.07），有 421 个采样点被
                //   这样削平。所以改成两趟：先滤波存浮点，量出真实峰值，整条乘同一个增益，最后才量化。
                var buffer = new double[frames * channels];
                double peakLevel = 0;

                for (int i = 0; i < frames; i++)
                {
                    int frameAt = dataOffset + i * channels * 2;

                    for (int c = 0; c < channels; c++)
                    {
                        int at = frameAt + c * 2;
                        double sample = (short)(wav[at] | (wav[at + 1] << 8)) / 32768.0;

                        sample = low[c].Process(sample);
                        sample = peak[c].Process(sample);

                        if (useHigh)
                            sample = high[c].Process(sample);

                        buffer[i * channels + c] = sample;

                        double level = Math.Abs(sample);

                        if (level > peakLevel)
                            peakLevel = level;
                    }
                }

                // ★ 2026-11-22（用户：「更多一点气音」）：
                //   接口的 instruction / [asmr] 标签实测改不动音色（见 MaxBreathMix 的注释），
                //   所以气声在这里做：一段 1.8~7kHz 的噪声，用 4ms/70ms 的包络跟随器跟着人声走，
                //   只在真的出声时混进去；响度按人声 RMS 定，滑杆 0~100 线性映射到 0~0.10。
                // ⚠️ 必须**在算增益之前**混：混完峰值会变，先算增益会让整条顶到 0dBFS 以上再削。
                if (breath > 0 && peakLevel > 0)
                    peakLevel = Math.Max(peakLevel, mixBreath(buffer, frames, channels, sampleRate, breath));

                // 低架加了 1.5dB，本来就录得响的句子会顶到 0dBFS 以上 —— 整条等比缩下来，
                // 峰值压在 targetPeak（约 -0.35dBFS），一个采样点都不削。
                // 只允许压缩到 1/4、放大到 +2dB：太安静的输入不去硬拉，免得把底噪抬起来。
                double gain = peakLevel > 0
                    ? Math.Clamp(targetPeak / peakLevel, 0.25, 1.26)
                    : 1.0;
                var output = new byte[dataOffset + dataLength];
                Array.Copy(wav, 0, output, 0, dataOffset);

                for (int i = 0; i < frames; i++)
                {
                    int frameAt = dataOffset + i * channels * 2;

                    for (int c = 0; c < channels; c++)
                    {
                        double sample = Math.Clamp(buffer[i * channels + c] * gain, -1, 1);
                        int value = (int)Math.Round(sample * 32767);
                        int at = frameAt + c * 2;

                        output[at] = (byte)value;
                        output[at + 1] = (byte)(value >> 8);
                    }
                }

                WriteInt32(output, 4, output.Length - 8);
                WriteInt32(output, dataOffset - 4, dataLength);

                return output;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "语音暖声处理失败（按原音频播放）");
                return wav;
            }
        }

        /// <summary>
        /// 往已经滤过的人声里混气声，返回混合后的峰值。
        ///
        /// 噪声先过高通 1.8k / 低通 7k（气声主要落在这段，再高就成“嘶”了），
        /// 再用 4ms 起、70ms 落的包络跟随器跟着人声走 —— 停顿处 env≈0，噪声也就没了。
        /// </summary>
        private static double mixBreath(double[] buffer, int frames, int channels, int sampleRate, int breath)
        {
            double amount = BreathMix(breath);

            double sum = 0;

            for (int i = 0; i < buffer.Length; i++)
                sum += buffer[i] * buffer[i];

            double rms = Math.Sqrt(sum / Math.Max(1, buffer.Length));

            if (rms <= 1e-7)
                return 0;

            var high = new Biquad[channels];
            var low = new Biquad[channels];

            for (int c = 0; c < channels; c++)
            {
                high[c] = Biquad.HighPass(sampleRate, 1800);
                low[c] = Biquad.LowPass(sampleRate, 7000);
            }

            double attack = Math.Exp(-1.0 / (sampleRate * 0.004));
            double release = Math.Exp(-1.0 / (sampleRate * 0.070));

            var env = new double[buffer.Length];
            var state = new double[channels];
            double maxEnv = 0;

            for (int i = 0; i < frames; i++)
            {
                for (int c = 0; c < channels; c++)
                {
                    int idx = i * channels + c;
                    double v = Math.Abs(buffer[idx]);
                    double coef = v > state[c] ? attack : release;

                    state[c] = coef * state[c] + (1 - coef) * v;
                    env[idx] = state[c];

                    if (state[c] > maxEnv)
                        maxEnv = state[c];
                }
            }

            if (maxEnv <= 0)
                return 0;

            // 固定种子：同一句 + 同一气声设置，每次生成都一样（可复现，也方便测试）。
            var rng = new Random(20261122);
            double peak = 0;

            for (int i = 0; i < frames; i++)
            {
                for (int c = 0; c < channels; c++)
                {
                    int idx = i * channels + c;
                    double white = rng.NextDouble() * 2 - 1;
                    double noise = low[c].Process(high[c].Process(white));

                    double gate = Math.Clamp(env[idx] / maxEnv * 1.8, 0, 1);
                    gate = Math.Pow(gate, 1.1);

                    buffer[idx] += noise * gate * rms * amount;

                    double level = Math.Abs(buffer[idx]);

                    if (level > peak)
                        peak = level;
                }
            }

            return peak;
        }

        private static bool TryRead(byte[] data, out int channels, out int sampleRate, out int bits,
                                    out int dataOffset, out int dataLength)
        {
            channels = 0;
            sampleRate = 0;
            bits = 0;
            dataOffset = 0;
            dataLength = 0;

            if (data.Length < 44 ||
                data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F' ||
                data[8] != 'W' || data[9] != 'A' || data[10] != 'V' || data[11] != 'E')
                return false;

            int pos = 12;

            while (pos + 8 <= data.Length)
            {
                string id = Encoding.ASCII.GetString(data, pos, 4);
                int size = ReadInt32(data, pos + 4);
                int body = pos + 8;

                if (size < 0)
                    size = 0;

                if (id == "fmt " && body + 16 <= data.Length)
                {
                    channels = ReadUInt16(data, body + 2);
                    sampleRate = ReadInt32(data, body + 4);
                    bits = ReadUInt16(data, body + 14);
                }
                else if (id == "data")
                {
                    dataOffset = body;

                    // 这个接口有时候把 data 长度写成 0x7FFFFFFF，不能信。
                    // ⚠️ 必须用 long 比：body + 0x7FFFFFFF 会 int 溢出成负数，反而“看起来没越界”。
                    dataLength = size > 0 && (long)body + size <= data.Length ? size : data.Length - body;
                    break;
                }

                int advance = size + (size & 1);

                if (advance <= 0)
                    break;

                pos = body + advance;
            }

            return channels > 0 && sampleRate > 0 && dataOffset > 0 && dataLength > 0;
        }

        private static int ReadInt32(byte[] data, int at)
            => data[at] | (data[at + 1] << 8) | (data[at + 2] << 16) | (data[at + 3] << 24);

        private static void WriteInt32(byte[] data, int at, int value)
        {
            data[at] = (byte)value;
            data[at + 1] = (byte)(value >> 8);
            data[at + 2] = (byte)(value >> 16);
            data[at + 3] = (byte)(value >> 24);
        }

        private static int ReadUInt16(byte[] data, int at)
            => data[at] | (data[at + 1] << 8);

        /// <summary>RBJ 双二阶滤波器（转置直接 II 型，单通道一份状态）。</summary>
        private struct Biquad
        {
            private double b0, b1, b2, a1, a2, z1, z2;

            public double Process(double x)
            {
                double y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                return y;
            }

            public static Biquad LowShelf(double rate, double f0, double gainDb, double slope = 1.0)
            {
                double a = Math.Pow(10, gainDb / 40.0);
                double w0 = 2 * Math.PI * f0 / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
                double beta = 2 * Math.Sqrt(a) * alpha;

                double b0 = a * ((a + 1) - (a - 1) * cos + beta);
                double b1 = 2 * a * ((a - 1) - (a + 1) * cos);
                double b2 = a * ((a + 1) - (a - 1) * cos - beta);
                double a0 = (a + 1) + (a - 1) * cos + beta;
                double a1 = -2 * ((a - 1) + (a + 1) * cos);
                double a2 = (a + 1) + (a - 1) * cos - beta;

                return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
            }

            public static Biquad HighShelf(double rate, double f0, double gainDb, double slope = 1.0)
            {
                double a = Math.Pow(10, gainDb / 40.0);
                double w0 = 2 * Math.PI * f0 / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
                double beta = 2 * Math.Sqrt(a) * alpha;

                double b0 = a * ((a + 1) + (a - 1) * cos + beta);
                double b1 = -2 * a * ((a - 1) + (a + 1) * cos);
                double b2 = a * ((a + 1) + (a - 1) * cos - beta);
                double a0 = (a + 1) - (a - 1) * cos + beta;
                double a1 = 2 * ((a - 1) - (a + 1) * cos);
                double a2 = (a + 1) - (a - 1) * cos - beta;

                return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
            }

            public static Biquad Peaking(double rate, double f0, double gainDb, double q)
            {
                double a = Math.Pow(10, gainDb / 40.0);
                double w0 = 2 * Math.PI * f0 / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2 * q);

                double b0 = 1 + alpha * a;
                double b1 = -2 * cos;
                double b2 = 1 - alpha * a;
                double a0 = 1 + alpha / a;
                double a1 = -2 * cos;
                double a2 = 1 - alpha / a;

                return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
            }

            /// <summary>二阶高通（RBJ，Q=0.707 时最平）—— 气声噪声不要低频，会闷。</summary>
            public static Biquad HighPass(double rate, double f0, double q = 0.707)
            {
                double w0 = 2 * Math.PI * f0 / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2 * q);

                double b0 = (1 + cos) / 2;
                double b1 = -(1 + cos);
                double b2 = (1 + cos) / 2;
                double a0 = 1 + alpha;
                double a1 = -2 * cos;
                double a2 = 1 - alpha;

                return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
            }

            /// <summary>二阶低通（RBJ）—— 7k 以上是齿音区，气声不进那里。</summary>
            public static Biquad LowPass(double rate, double f0, double q = 0.707)
            {
                double w0 = 2 * Math.PI * f0 / rate;
                double cos = Math.Cos(w0);
                double alpha = Math.Sin(w0) / (2 * q);

                double b0 = (1 - cos) / 2;
                double b1 = 1 - cos;
                double b2 = (1 - cos) / 2;
                double a0 = 1 + alpha;
                double a1 = -2 * cos;
                double a2 = 1 - alpha;

                return new Biquad { b0 = b0 / a0, b1 = b1 / a0, b2 = b2 / a0, a1 = a1 / a0, a2 = a2 / a0 };
            }
        }
    }
}
