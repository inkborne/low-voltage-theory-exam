using System;
using System.Collections.Generic;
using System.IO;

namespace LvdgExam
{
    // 不依赖摄像头的协议、隐私与计时回归测试，由 tests/run-tests.ps1 与 CI 执行。
    internal static class MonitorClientTests
    {
        private static int _passed;

        private static void Assert(bool condition, string name)
        {
            if (!condition) throw new Exception("FAILED: " + name);
            _passed++;
            Console.WriteLine("PASS: " + name);
        }

        private static int Main()
        {
            const string json = "{\"event\":\"monitor\",\"face_count\":2,\"face_area\":0.031," +
                                "\"brightness\":42.5,\"similarity\":88.2,\"multi_face\":true," +
                                "\"identity_alert\":false,\"snapshot\":\"a.jpg\",\"thumb\":\"\"," +
                                "\"timestamp\":\"2026-11-13 22:00:00\"}";
            MonitorEvent message = MonitorEvent.FromJson(json);
            Assert(message.EventName == "monitor", "监控事件 JSON 解析");
            Assert(message.FaceCount == 2 && message.MultiFace, "多人事件字段解析");
            Assert(message.HasBrightness && Math.Abs(message.Brightness - 42.5) < 0.01,
                "亮度字段解析");
            Assert(message.HasSimilarity && Math.Abs(message.Similarity - 88.2) < 0.01,
                "相似度字段解析");
            Assert(message.Snapshot == "a.jpg" && message.Timestamp.Length > 0,
                "抓拍路径与时间戳解析");

            using (MonitorClient client = new MonitorClient())
            {
                Assert(!client.IsReady, "未启动时 IsReady 为 false");
                bool threw = false;
                try { client.StartMonitoring(Path.GetTempPath(), "TEST"); }
                catch (InvalidOperationException) { threw = true; }
                Assert(threw, "未启动时发送指令会明确抛错");
            }
            using (MonitorClient disposed = new MonitorClient())
            {
                disposed.Dispose();
                bool rejected = false;
                try
                {
                    disposed.StartAsync().GetAwaiter().GetResult();
                }
                catch (ObjectDisposedException)
                {
                    rejected = true;
                }
                Assert(rejected, "已释放客户端拒绝重新启动监控助手");
            }

            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
            string runtimeRoot = EmbeddedMonitorRuntime.RuntimeRootDirectory;
            Assert(!string.IsNullOrEmpty(runtimeRoot) &&
                   (string.IsNullOrEmpty(common) ||
                    !runtimeRoot.StartsWith(common, StringComparison.OrdinalIgnoreCase)),
                "监控运行时缓存不再放在可被其他用户改写的公共文档");

            Assert(!IdentityInfo.IsValidName("  "), "空姓名被拒绝");
            Assert(IdentityInfo.IsValidName("小明"), "正常姓名通过校验");
            Assert(IdentityInfo.IsValidId("11010119900101123X"), "18 位身份证校验");
            Assert(!IdentityInfo.IsValidId("1234"), "短证件号被拒绝");
            Assert(IdentityInfo.MaskId("1234") == "****", "短证件号脱敏不泄漏原文");
            string masked = IdentityInfo.MaskId("110101199001011234");
            Assert(masked == "1101**********1234" && !masked.Contains("19900101"),
                "18 位证件号脱敏");
            Assert(!IdentityInfo.MaskId("=cmd|' /C calc'!A0").Contains("calc"),
                "任意长度证件号都不会泄漏中段原文");

            DateTime anchor = DateTime.Now.AddSeconds(-30);
            int elapsed = ExamClock.ElapsedSeconds(anchor, 0);
            Assert(elapsed >= 29 && elapsed <= 32, "墙钟计时按真实时间差计算");
            Assert(ExamClock.ElapsedSeconds(DateTime.MinValue, 42) == 42,
                "暂停期间墙钟计时冻结");
            Assert(ExamClock.ElapsedSeconds(DateTime.Now.AddMinutes(-95), 0) >
                   ExamClock.DurationSeconds, "系统休眠后不会静默延长考试时间");

            ValidateCsvAndHistory();
            ValidateExplanations();
            ValidateMonotonicClock();
            ValidatePrivatePaths();
            Console.WriteLine("All " + _passed + " protocol/privacy tests passed.");
            return 0;
        }

        private static void ValidateExplanations()
        {
            Bank bank = BankLoader.Load();
            Assert(bank != null && bank.singles.Length == 512 && bank.judges.Length == 706,
                "解析库加载后题库仍完整");
            Assert(ExplanationStore.Count == 1218, "全部 1218 题均有解析");

            QSingle firstSingle = bank.singles[0];
            QuestionExplanation single = ExplanationStore.For(firstSingle.q);
            Assert(single != null && single.Options != null &&
                   single.Options.Length == firstSingle.o.Length,
                "单选题解析逐项对齐选项数");
            Assert(single.Options[firstSingle.a].StartsWith("正确"),
                "正确选项解析标出「正确」");
            for (int i = 0; i < single.Options.Length; i++)
                if (i != firstSingle.a)
                    Assert(single.Options[i].StartsWith("错误"),
                        "第 " + i + " 个干扰项解析标出「错误」");

            int falseIndex = -1;
            for (int i = 0; i < bank.judges.Length; i++)
                if (bank.judges[i].a == 0) { falseIndex = i; break; }
            QuestionExplanation judge = ExplanationStore.For(bank.judges[falseIndex].q);
            Assert(judge != null && judge.Why.StartsWith("错误") &&
                   !string.IsNullOrEmpty(judge.Fix),
                "错误陈述的判断题含依据与正确说法");

            Item item = new Item
            {
                IsJudge = false, Text = firstSingle.q,
                Options = firstSingle.o, Answer = firstSingle.a
            };
            ExplanationStore.Attach(item);
            string text = ExamLogic.BuildExplanationText(item);
            Assert(text.Contains("解析") && text.Contains("正确") && text.Contains("错误"),
                "解析文本可用于成绩页与错题导出");
            Assert(ExamHistoryStore.MaxWrongBookItems == 500, "错题本载入有上限");
        }

        private static void ValidateMonotonicClock()
        {
            MonotonicClock clock = new MonotonicClock();
            clock.Start();
            System.Threading.Thread.Sleep(1100);
            clock.Pause();
            int paused = clock.ElapsedSeconds;
            System.Threading.Thread.Sleep(1100);
            Assert(clock.ElapsedSeconds == paused, "单调时钟暂停期间不累计时间");
            clock.Resume();
            System.Threading.Thread.Sleep(1150);
            int afterResume = clock.ElapsedSeconds;
            Console.WriteLine("  [clock] paused=" + paused + " afterResume=" + afterResume);
            Assert(afterResume > paused, "单调时钟恢复后继续累计");
            clock.Stop();
        }

        private static void ValidatePrivatePaths()
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            bool overridden = !string.IsNullOrEmpty(
                Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR"));
            Assert(overridden || (documents.Length > 0 &&
                   !ExamHistoryStore.RootDirectory.StartsWith(documents,
                       StringComparison.OrdinalIgnoreCase)),
                "成绩记录不再写入可能被云同步的「文档」目录");
            Assert(documents.Length == 0 ||
                   !AppPaths.MonitorRecordDirectory.StartsWith(documents,
                       StringComparison.OrdinalIgnoreCase),
                "人脸抓拍不再写入「文档」目录");
        }

        private static void ValidateCsvAndHistory()
        {
            string directory = Path.Combine(Path.GetTempPath(),
                "LvdgPrivacyTest_" + Guid.NewGuid().ToString("N"));
            string previous = Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR");
            Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", directory);
            try
            {
                Directory.CreateDirectory(directory);
                string csvPath = Path.Combine(directory, "wrong.csv");
                WrongQuestionRecord wrong = new WrongQuestionRecord
                {
                    Text = "=1+1",
                    YourAnswerText = "+SUM(A1)",
                    CorrectAnswerText = "@IMPORT(1)",
                    SourceExamNo = "D-TEST",
                    SourceTime = DateTime.Now,
                    QuestionKey = "S:=1+1"
                };
                ExamHistoryStore.ExportWrongQuestions(
                    new List<WrongQuestionRecord> { wrong }, csvPath, "注入测试");
                string csv = File.ReadAllText(csvPath);
                Assert(csv.Contains("\"'=1+1\"") && csv.Contains("\"'+SUM(A1)\"") &&
                       csv.Contains("\"'@IMPORT(1)\""), "CSV 公式注入防护");

                ExamAttemptRecord record = new ExamAttemptRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ExamNo = "D-TEST",
                    Name = "测试",
                    MaskedId = IdentityInfo.MaskId("110101199001011234"),
                    SubmittedAt = DateTime.Now,
                    Score = 90
                };
                ExamHistoryStore.Save(record);
                ExamHistoryStore.Save(record);
                Assert(Directory.GetFiles(directory, "*.tmp").Length == 0,
                    "考试记录原子写入不残留临时文件");
                Assert(ExamHistoryStore.LoadAll().Count == 1,
                    "同一记录重复保存不会生成两份文件");
                Assert(!File.ReadAllText(Directory.GetFiles(directory, "attempt-*.json")[0])
                        .Contains("19900101"), "考试记录 JSON 不含证件号原文");
            }
            finally
            {
                Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", previous);
                try { Directory.Delete(directory, true); }
                catch { }
            }
        }
    }
}
