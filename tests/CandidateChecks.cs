using System;
using System.Collections.Generic;
using System.IO;

public static class CandidateChecks
{
    private static int _passed;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
        _passed++;
    }

    public static void Run(string root)
    {
        _passed = 0;
        CheckMail(root);
        CheckSaveBarrier();
        CheckSnapshot(root);
        CheckPortraits(root);
        CheckBindingDisplayName();
        CheckMotion();
        StoryChecks.Run(root, Check);
        Console.WriteLine(_passed + " candidate assertions passed");
    }

    public static int CheckExistingPortraitPack(string root, string pack)
    {
        var mapped = PaPortraitIndex.Build(root, new[] { pack });
        if (mapped.Count == 0) throw new InvalidOperationException("未从实装头像包取得合法映射");
        foreach (string path in mapped.Values)
            if (!PaPortraitIndex.IsSafeFile(root, path)) throw new InvalidOperationException("实装头像映射目标失效");
        return mapped.Count;
    }

    private static void CheckBindingDisplayName()
    {
        Check(PaBindingDisplayName.Read("\u0001BAAAACQ=\u0002重庆铜梁龙\u0001") == "重庆铜梁龙",
            "解包原生绑定中的中文任职俱乐部名");
        Check(PaBindingDisplayName.Read("  Atlético de Madrid ") == "Atlético de Madrid",
            "保留明文俱乐部名及重音字符");
        Check(PaBindingDisplayName.Read("\u0001BAAAACQ=\u0002重庆铜梁龙") == null &&
            PaBindingDisplayName.Read("重庆\u0002铜梁龙") == null &&
            PaBindingDisplayName.Read("\u0001!\u0002重庆铜梁龙\u0001") == null &&
            PaBindingDisplayName.Read("\u0001BAAAACQ=\u0002\u0001") == null,
            "拒绝截断、空值和格式异常的任职名称");
    }

    private static void CheckMail(string root)
    {
        string mailbox = Path.Combine(root, "mail");
        Directory.CreateDirectory(mailbox);
        var baseline = new DateTime(2026, 8, 17);
        var today = new DateTime(2026, 9, 9);
        string text = "球探记下“第二点”\nquote=\"x\"\t终";
        var rows = new List<string>
        {
            @"{""date"":""2026-09-02"",""uid"":23,""name"":""确认下调"",""pa_from"":150,""pa_to"":149}",
            @"{""date"":""2026-09-06"",""uid"":""21"",""name"":""确认上调"",""pa_from"":""140"",""pa_to"":142,""text"":"""
                + PaMailArchive.EscapeJsonString(text) + @"""}",
            @"{""date"":""2026-08-17"",""uid"":25,""name"":""基准日"",""pa_from"":120,""pa_to"":122}",
            @"{""date"":""2026-09-10"",""uid"":26,""name"":""未来"",""pa_from"":120,""pa_to"":122}",
            @"{""date"":""2026-09-06"",""uid"":""invalid"",""name"":""坏 UID"",""pa_from"":120,""pa_to"":122}",
            @"{""uid"":25,""name"":""缺日期"",""pa_from"":120,""pa_to"":122}",
            @"{""date"":""2026-09-09"",""uid"":27,""uid"":28,""name"":""重复键"",""pa_from"":120,""pa_to"":121}",
            @"{""date"":""2026-09-09"",""uid"":29,""name"":""越界"",""pa_from"":200,""pa_to"":201}",
            @"{""date"":""2026-09-09"",""uid"":29,""name"":""同值"",""pa_from"":160,""pa_to"":160}",
            @"{""date"":""2026-09-09"",""uid"":29,"
        };
        foreach (string ignored in new string[75])
            rows.Add(@"{""date"":""2026-09-09"",""uid"":29,""name"":""无变动"",""pa_from"":160,""pa_to"":160}");
        string file = Path.Combine(mailbox, "2026-09.jsonl");
        File.WriteAllLines(file, rows);

        var visible = PaMailArchive.ReadRows(mailbox, 60, baseline, today);
        Check(visible.Count == 2, "筛除同值、越界、重复键、基准日前及未来记录");
        Check(visible[0][1] == "确认上调" && visible[0][6] == "140" && visible[0][7] == "142",
            "保留合法上调及数字字符串旧档");
        Check(visible[1][1] == "确认下调", "保留合法下调");
        Check(visible[0][9] == text, "中文引号、换行及制表符跨 JSON 往返");
        Check(PaMailArchive.ReadRows(mailbox, 1, baseline, today).Count == 1,
            "同值和坏记录不占分页限额");
        Check(File.ReadAllLines(file).Length == rows.Count, "只读过滤不改旧档");
    }

    private static void CheckSaveBarrier()
    {
        var gate = new PaSaveBarrier();
        Check(gate.State == PaSaveBarrier.Phase.Open, "无原生保存请求时门控开放");
        gate.Begin("C:/saves/a.fm", null, "before");
        Check(gate.State == PaSaveBarrier.Phase.Saving, "原生保存开始即冻结");
        gate.Complete(false, "c:/Saves/A.fm", "after");
        Check(gate.State == PaSaveBarrier.Phase.Open, "同路且落盘变化的保存解锁");
        gate.Begin("C:/saves/a.fm", null, "before");
        gate.Complete(true, null, "before");
        Check(gate.State == PaSaveBarrier.Phase.Open, "确认失败且文件未变时解锁");
        gate.Begin("C:/saves/a.fm", "C:/saves/b.fm", "before");
        gate.Complete(false, "C:/saves/b.fm", "after");
        Check(gate.State == PaSaveBarrier.Phase.NeedsReload, "另存为不会继续写原分支");
        gate.Reset();
        gate.Begin("C:/saves/a.fm", null, "before");
        gate.Complete(false, null, "before");
        Check(gate.State == PaSaveBarrier.Phase.NeedsReload, "保存回执与文件不一致时暂停");
        gate.Reset();
        gate.Begin("C:/saves/a.fm", null, "before");
        gate.Begin("C:/saves/a.fm", null, "before");
        gate.Complete(false, "C:/saves/a.fm", "after");
        Check(gate.State == PaSaveBarrier.Phase.NeedsReload, "并发保存未能匹配时保持暂停");
        gate.Reset();
        Check(gate.State == PaSaveBarrier.Phase.Open, "重新加载已识别存档可重置门控");
    }

    private static void CheckSnapshot(string root)
    {
        string snapshot = Path.Combine(root, "snapshot.txt");
        PaSnapshotFile.Publish(snapshot, new[] { "before" });
        PaSnapshotFile.Publish(snapshot, new[] { "after" });
        Check(File.ReadAllText(snapshot).Trim() == "after"
            && File.ReadAllText(snapshot + ".bak").Trim() == "before", "快照发布并保留上一代");
        bool rejected = false;
        using (FileStream locked = File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { PaSnapshotFile.Publish(snapshot, new[] { "bad" }); }
            catch (IOException) { rejected = true; }
        }
        Check(rejected && File.ReadAllText(snapshot).Trim() == "after",
            "快照被锁时保持上一份内容");
        Check(Directory.GetFiles(root, "*.tmp").Length == 0, "失败的临时快照已回收");
    }

    private static void CheckPortraits(string root)
    {
        string graphics = Path.Combine(root, "graphics");
        string pack = Path.Combine(graphics, "pack");
        string badPack = Path.Combine(graphics, "bad");
        Directory.CreateDirectory(pack);
        Directory.CreateDirectory(badPack);
        File.WriteAllBytes(Path.Combine(pack, "mapped.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(pack, "regen.jpg"), new byte[] { 2 });
        File.WriteAllBytes(Path.Combine(root, "outside.png"), new byte[] { 3 });
        File.WriteAllText(Path.Combine(pack, "config.xml"),
            @"<record><list><record from=""mapped"" to=""graphics/pictures/person/23/portrait""/>" +
            @"<record from=""regen.jpg"" to=""graphics/pictures/person/r-200001/portrait""/>" +
            @"<record from=""../../outside"" to=""graphics/pictures/person/99/portrait""/>" +
            @"<record from=""mapped"" to=""graphics/pictures/club/77/logo""/></list></record>");
        File.WriteAllText(Path.Combine(badPack, "config.xml"),
            @"<!DOCTYPE record [<!ENTITY test SYSTEM ""missing-file"">]><record>&test;</record>");
        var mapped = PaPortraitIndex.Build(graphics, new[] { pack, badPack });
        Check(Path.GetFileName(PaPortraitIndex.Resolve(mapped, "23")) == "mapped.png", "普通 UID 按 XML 取图");
        Check(Path.GetFileName(PaPortraitIndex.Resolve(mapped, "200001")) == "regen.jpg", "兼容 r-UID");
        Check(PaPortraitIndex.Resolve(mapped, "99") == null && PaPortraitIndex.Resolve(mapped, "77") == null,
            "忽略越界路径及非球员映射");
        mapped.Add("r-23", Path.Combine(pack, "regen.jpg"));
        Check(PaPortraitIndex.Resolve(mapped, "23") == null, "同号真实与生成映射冲突时不用索引猜测");
    }

    private static void CheckMotion()
    {
        Check(PaToastMotion.UsesMotion(true, false) && !PaToastMotion.UsesMotion(false, false)
            && PaToastMotion.UsesMotion(false, true), "手动预览可播放四种动效，并尊重正式提醒的静态开关");
        float relaxed = PaToastMotion.Breath(3f * MathF.PI / (2f * 1.85f));
        float expanded = PaToastMotion.Breath(MathF.PI / (2f * 1.85f));
        Check(PaToastMotion.HaloScale(relaxed, false) == 1f
            && PaToastMotion.HaloScale(expanded, false) == 1.10f
            && PaToastMotion.HaloOpacity(expanded, false) > PaToastMotion.HaloOpacity(relaxed, false),
            "原版外圈维持等比收缩、扩张和明暗周期");
        var delays = new HashSet<float>
        {
            PaToastMotion.RevealDelay(false, true), PaToastMotion.RevealDelay(false, false),
            PaToastMotion.RevealDelay(true, true), PaToastMotion.RevealDelay(true, false),
        };
        Check(delays.Count == 4, "四种本队提示的入场时间独立");
        Check(PaToastMotion.At(.55f, true, true).Opacity == 0f, "故事卡在揭示前隐藏");
        Check(PaToastMotion.At(.76f, false, true).BallY < -20f
            && PaToastMotion.At(1.18f, false, false).BallY > 16f,
            "普通上调明显抬升，普通下调明显下沉");
        Check(PaToastMotion.At(.89f, true, true).BallTilt > 8f
            && PaToastMotion.At(1.83f, true, true).BallTilt < -15f,
            "上调故事在球面扫描后反转抬升");
        Check(PaToastMotion.At(.83f, true, false).BallY < -9f
            && PaToastMotion.At(2.1f, true, false).BallY > 23f,
            "下调故事先提起再沿金环下沉");
        Check(PaToastMotion.At(.76f, false, true).BallScale > .40f
            && PaToastMotion.At(.65f, false, false).BallScale > .30f
            && PaToastMotion.At(1.83f, true, true).BallScale > .44f
            && PaToastMotion.At(.83f, true, false).BallScale > .44f,
            "四种动效均放大原素材，保留球面细节的观察时间");
        float upTime = PaToastMotion.Duration(false, true);
        float downTime = PaToastMotion.Duration(false, false);
        var upAtSpeed = PaToastMotion.SpinAt(.30f, false, true);
        var downAtSpeed = PaToastMotion.SpinAt(.40f, false, false);
        Check(upAtSpeed.Speed > 3600f && PaToastMotion.SpinAt(.86f, false, true).Speed > 3600f
            && MathF.Abs(PaToastMotion.SpinAt(1.49f, false, true).Speed) < 1f,
            "普通上调持续每秒十圈以上，减速后完全停转");
        Check(PaToastMotion.SpinAt(.06f, false, false).Speed > 100f && downAtSpeed.Speed < -3400f
            && PaToastMotion.SpinAt(1.10f, false, false).Speed < -3400f
            && PaToastMotion.SpinAt(1.295f, false, false).Height < .80f,
            "普通下调先轻拧，再持续逆转，并在压低球面时急刹");
        var firstFlip = PaToastMotion.SpinAt(.435f, true, true);
        var secondFlip = PaToastMotion.SpinAt(1.07f, true, true);
        Check(firstFlip.Width < .53f && firstFlip.Height == 1f && firstFlip.Speed > 3100f
            && secondFlip.Height < .71f && secondFlip.Width == 1f && secondFlip.Speed > firstFlip.Speed * 1.3f,
            "上调故事翻轴后进入更快的第二段");
        Check(PaToastMotion.SpinAt(.45f, true, false).Speed < -3850f
            && PaToastMotion.SpinAt(1.13f, true, false).Speed > 4000f
            && PaToastMotion.SpinAt(1.87f, true, false).Speed < -4400f,
            "下调故事的逆转回拨与最后的逆转均持续高速");
        var atRest = PaToastMotion.SpinAt(1.63f, false, true);
        Check(upAtSpeed.ExposureAngle(0) < -90f && downAtSpeed.ExposureAngle(0) > 90f
            && upAtSpeed.ExposureAngle(6) > upAtSpeed.ExposureAngle(0)
            && upAtSpeed.ExposureOpacity(0) > upAtSpeed.ExposureOpacity(6)
            && atRest.ExposureOpacity(0) == 0f && atRest.FaceOpacity == 1f,
            "原球拖影随转向反转并在刹停后完整消失");

        foreach (bool story in new[] { false, true })
        foreach (bool up in new[] { false, true })
        {
            float end = PaToastMotion.Duration(story, up);
            float reveal = PaToastMotion.RevealDelay(story, up);
            var before = PaToastMotion.At(reveal - .02f, story, up);
            var after = PaToastMotion.At(end, story, up);
            var startSpin = PaToastMotion.SpinAt(0f, story, up);
            var stopSpin = PaToastMotion.SpinAt(end, story, up);
            Check(before.Opacity == 0f && after.Opacity == 1f
                && after.X == 0f && after.Y == 0f && after.Scale == 1f
                && after.BallX == 0f && after.BallY == 0f && after.Ring == 0f
                && after.BallTilt == 0f && after.BallScale == 0f
                && startSpin.Speed == 0f && stopSpin.Speed == 0f && stopSpin.Angle == 0f
                && stopSpin.Width == 1f && stopSpin.Height == 1f,
                (story ? "故事" : "普通") + (up ? "上调" : "下调") + "的卡片和悬浮球均完全复位");
            Check(PaToastMotion.CardClearance(reveal, story, up) >= 47f
                && PaToastMotion.CardClearance(reveal, story, up) <= 65f
                && PaToastMotion.CardClearance(end, story, up) == 0f,
                (story ? "故事" : "普通") + (up ? "上调" : "下调") + "卡片贴近原球并留出必要的入场空间");
        }
    }
}

