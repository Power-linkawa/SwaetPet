using System;
using System.Linq;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 站姿（叉腰 / 得意 / 装乖）与抚摸判定区的测试。
    ///
    /// 用户 2026-12-12 第 1 条：只做站姿，可以有叉腰 / 叉腿等；表情要跟姿势走；
    /// 第 2 轮明确：姿势要用生图画协调，不适配的表情切回常态、可以不画。
    /// </summary>
    internal static class PoseTests
    {
        private static int pass;
        private static int fail;

        private static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "  [OK]  " : "  [FAIL]")} {name}{(detail.Length > 0 ? "  -> " + detail : "")}");

            if (ok)
                pass++;
            else
                fail++;
        }

        public static (int Pass, int Fail) Run()
        {
            pass = 0;
            fail = 0;

            Console.WriteLine();
            Console.WriteLine("[站姿] 叉腰 / 得意 / 装乖");

            Check("站姿：默认仍然是叉腰原图",
                  SwaetPoses.Get(null).Id == SwaetPoses.Hip
                  && SwaetPoses.Resolve(null, "stand") == "plstand"
                  && SwaetPoses.Resolve(SwaetPoses.Hip, "shy") == "plshy");

            Check("站姿：得意叉腰只画了适合它的表情",
                  SwaetPoses.Resolve(SwaetPoses.Proud, "stand") == "plproud_stand"
                  && SwaetPoses.Resolve(SwaetPoses.Proud, "talk") == "plproud_talk"
                  && SwaetPoses.Resolve(SwaetPoses.Proud, "angry") == "plproud_angry"
                  && SwaetPoses.Resolve(SwaetPoses.Proud, "laugh") == "plproud_laugh"
                  && SwaetPoses.Resolve(SwaetPoses.Proud, "shock") == "plproud_shock"
                  && !SwaetPoses.Supports(SwaetPoses.Proud, "shy")
                  && SwaetPoses.Resolve(SwaetPoses.Proud, "shy") == "plshy");

            Check("站姿：装乖背手只画了适合它的表情",
                  SwaetPoses.Resolve(SwaetPoses.Coy, "stand") == "plcoy_stand"
                  && SwaetPoses.Resolve(SwaetPoses.Coy, "talk") == "plcoy_talk"
                  && SwaetPoses.Resolve(SwaetPoses.Coy, "shy") == "plcoy_shy"
                  && SwaetPoses.Resolve(SwaetPoses.Coy, "laugh") == "plcoy_laugh"
                  && !SwaetPoses.Supports(SwaetPoses.Coy, "angry")
                  && SwaetPoses.Resolve(SwaetPoses.Coy, "angry") == "plangry");

            Check("站姿：睡觉 / 被抓 / 扒边只有默认身体",
                  SwaetPoses.Resolve(SwaetPoses.Proud, "sleep") == "plsleep"
                  && SwaetPoses.Resolve(SwaetPoses.Coy, "grabbed") == "plgrabbed"
                  && SwaetPoses.Resolve(SwaetPoses.Coy, "watching") == "plwatching");

            var embedded = typeof(SwaetTextures).Assembly.GetManifestResourceNames();
            var poseAssets = new[]
            {
                "plproud_stand", "plproud_talk", "plproud_angry", "plproud_laugh", "plproud_shock",
                "plcoy_stand", "plcoy_talk", "plcoy_shy", "plcoy_laugh",
            }.Select(n => $"SwaetPet.Assets.{n}.png").ToArray();

            Check("站姿：9 张新姿势图都嵌进了 DLL",
                  poseAssets.All(a => embedded.Contains(a)),
                  $"缺失 {poseAssets.Count(a => !embedded.Contains(a))} 张");

            Check("站姿：表情会挑姿势（害羞→装乖、生气/惊讶/大笑→得意、难过→默认）",
                  SwaetPoses.PickForEmotion("shy") == SwaetPoses.Coy
                  && SwaetPoses.PickForEmotion("angry") == SwaetPoses.Proud
                  && SwaetPoses.PickForEmotion("shock") == SwaetPoses.Proud
                  && SwaetPoses.PickForEmotion("laugh") == SwaetPoses.Proud
                  && SwaetPoses.PickForEmotion("sad") == SwaetPoses.Hip
                  && SwaetPoses.PickForEmotion("talk") == null);

            Check("站姿：心情明显时才换",
                  SwaetPoses.PickForMood(0, 0, 0, 0, 0, 0, 0) == ""
                  && SwaetPoses.PickForMood(0.6, 0, 0, 0, 0, 0, 0) == SwaetPoses.Proud
                  && SwaetPoses.PickForMood(0, 0.5, 0, 0, 0, 0, 0) == SwaetPoses.Coy
                  && SwaetPoses.PickForMood(0, 0, 0, 0, 0.5, 0, 0) == SwaetPoses.Hip);

            Check("站姿：三套按「叉腰 → 得意 → 装乖」轮换，不会卡在同一套",
                  SwaetPoses.NextInCycle(SwaetPoses.Hip) == SwaetPoses.Proud
                  && SwaetPoses.NextInCycle(SwaetPoses.Proud) == SwaetPoses.Coy
                  && SwaetPoses.NextInCycle(SwaetPoses.Coy) == SwaetPoses.Hip
                  && SwaetPoses.NextInCycle(null) == SwaetPoses.Proud);

            // 心情一直卡在「装乖」时，也必须轮到得意 / 叉腰
            var idle = new System.Collections.Generic.List<string>();
            string cur = SwaetPoses.Hip;
            string prev = SwaetPoses.Hip;

            for (int i = 0; i < 6; i++)
            {
                string next = SwaetPoses.PickForIdle(cur, prev, SwaetPoses.Coy);
                idle.Add(next);
                prev = cur;
                cur = next;
            }

            Check("站姿：心情一直装乖也会轮到得意 / 叉腰（三套都出现）",
                  idle.Distinct().Count() == 3
                  && idle.Zip(idle.Skip(1), (a, b) => a != b).All(x => x),
                  string.Join(" → ", idle));

            Check("抚摸：得意叉腰的手在腰侧、腿略分开",
                  SwaetPetting.HitTest(0.50, 0.15, SwaetPoses.Proud)?.Id == "head"
                  && SwaetPetting.HitTest(0.42, 0.45, SwaetPoses.Proud)?.Id == "hand"
                  && SwaetPetting.HitTest(0.50, 0.40, SwaetPoses.Proud)?.Id == "waist"
                  && SwaetPetting.HitTest(0.44, 0.52, SwaetPoses.Proud)?.Id == "thigh"
                  && SwaetPetting.HitTest(0.42, 0.70, SwaetPoses.Proud)?.Id == "leg"
                  && SwaetPetting.HitTest(0.41, 0.89, SwaetPoses.Proud)?.Id == "foot");

            Check("抚摸：装乖背手时手在身后，前面不判手；腿并着",
                  SwaetPetting.HitTest(0.50, 0.15, SwaetPoses.Coy)?.Id == "head"
                  && SwaetPetting.HitTest(0.40, 0.45, SwaetPoses.Coy) == null
                  && SwaetPetting.HitTest(0.50, 0.48, SwaetPoses.Coy)?.Id == "thigh"
                  && SwaetPetting.HitTest(0.46, 0.70, SwaetPoses.Coy)?.Id == "leg"
                  && SwaetPetting.HitTest(0.47, 0.89, SwaetPoses.Coy)?.Id == "foot");

            Check("抚摸：默认叉腰的旧判定区不变",
                  SwaetPetting.HitTest(0.50, 0.15)?.Id == "head"
                  && SwaetPetting.HitTest(0.50, 0.48)?.Id == "waist"
                  && SwaetPetting.HitTest(0.50, 0.70)?.Id == "leg"
                  && SwaetPetting.HitTest(0.50, 0.90)?.Id == "foot");

            return (pass, fail);
        }
    }
}
