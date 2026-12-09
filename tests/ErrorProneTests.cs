using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace LvdgExam
{
    // 易错题专项库、加权抽题、断点续刷与新模式 UI 的回归测试。
    internal static class ErrorProneTests
    {
        private static int _passed;

        private static void Assert(bool condition, string name)
        {
            if (!condition) throw new Exception("FAILED: " + name);
            _passed++;
            Console.WriteLine("PASS: " + name);
        }

        private static void Invoke(object target, string method, params object[] args)
        {
            MethodInfo info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (info == null) throw new Exception("找不到方法：" + method);
            info.Invoke(target, args);
        }

        private static void SetField(object target, string name, object value)
        {
            typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(target, value);
        }

        private static T GetField<T>(object target, string name)
        {
            return (T)typeof(MainForm).GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        }

        private static Control FindControl(Control root, string name)
        {
            if (root == null) return null;
            if (root.Name == name) return root;
            foreach (Control child in root.Controls)
            {
                Control found = FindControl(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static int Main()
        {
            string tempDir = Path.Combine(Path.GetTempPath(),
                "lvdg-error-prone-tests-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", tempDir);
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                Bank bank = BankLoader.Load();
                ErrorProneStore.Initialize(asm);
                ValidateData(bank);
                ValidateSampler();
                ValidateProgress();
                ValidatePracticeProgress(bank);
                ValidateUi(bank);
                Console.WriteLine("All " + _passed + " error-prone tests passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                }
                catch { /* 临时目录清理失败不影响测试结论 */ }
            }
        }

        private static void ValidateData(Bank bank)
        {
            Assert(ErrorProneStore.IsAvailable, "专项题库资源已加载");
            Assert(ErrorProneStore.Count == 500, "专项题库共 500 题");
            List<string> errors = ErrorProneStore.Validate();
            if (errors.Count > 0)
                foreach (string line in errors.Take(10)) Console.Error.WriteLine("  " + line);
            Assert(errors.Count == 0, "专项题库结构与内容校验");

            ErrorProneQuestion[] all = ErrorProneStore.Questions;
            Assert(all.Count(q => q.kind == "judge") == 290 &&
                   all.Count(q => q.kind == "single") == 210, "题型配额 290 判断 + 210 单选");
            Assert(all.Select(q => q.id).Distinct().Count() == 500, "题号唯一");
            Assert(all.Select(q => q.q).Distinct().Count() == 500, "题干无重复");
            Assert(all.All(q => q.score >= 3), "每题都达到最低易错分");
            Assert(all.All(q => !string.IsNullOrWhiteSpace(q.trap) &&
                                !q.trap.StartsWith("围绕")), "易错原因均为具体说明");
            Assert(all.All(q => q.trap.Contains("题目辨识点")),
                "易错原因附带该题自身的辨识点");
            Assert(all.Select(q => q.trap).Distinct().Count() == all.Length,
                "易错原因不再复用完全相同的模板句");
            Assert(all.Select(q => q.topic).Distinct().Count() >= 10, "知识点覆盖不少于 10 类");
            Assert(QuestionBankDeduplicator.Key(false, bank.singles[10].q) ==
                   QuestionBankDeduplicator.Key(false, bank.singles[461].q),
                "仅空白不同的题目使用同一归一化指纹");

            // 关键：题目、选项、答案、解析必须与原题和已复核解析逐字一致。
            bool identical = true;
            foreach (ErrorProneQuestion q in all)
            {
                if (q.kind == "judge")
                {
                    QJudge original = bank.judges[q.sourceIndex];
                    if (q.q != original.q || q.sourceAnswer != original.a) { identical = false; break; }
                    if (q.a != (original.a == 1 ? 0 : 1)) { identical = false; break; }
                }
                else
                {
                    QSingle original = bank.singles[q.sourceIndex];
                    if (q.q != original.q || q.a != original.a ||
                        !q.o.SequenceEqual(original.o)) { identical = false; break; }
                }
            }
            Assert(identical, "题目与答案和原题库逐字一致，判断题答案已转换为界面语义");

            foreach (string id in new[] { "J0439", "J0617", "J0670",
                                         "S0210", "S0313", "S0485", "S0495" })
                Assert(ErrorProneStore.Find(id) != null, "口径分歧题必选 " + id);

            ErrorProneQuestion sample = all.First(q => q.kind == "single");
            Item item = ErrorProneStore.ToItem(sample);
            Assert(item != null && item.Explanation != null, "ToItem 直接挂载解析");
            Assert(item.Explanation.Options.Length == item.Options.Length,
                "单选逐项解析与选项数对齐");
            Assert(!string.IsNullOrEmpty(item.Topic) && !string.IsNullOrEmpty(item.Trap),
                "题目带知识点与易错原因");
            string text = ExamLogic.BuildExplanationText(item);
            Assert(text.Contains("考点") && text.Contains("为什么容易错") &&
                   text.Contains("解析"), "错题导出文本包含考点、易错点与解析");
            Assert(ExamLogic.BuildExplanationText(new Item
            {
                IsJudge = false, Text = "x", Options = new[] { "a", "b" }, Answer = 0
            }) == "", "普通题目解析文本保持原行为");

            AnswerSheet sheet = new AnswerSheet();
            Assert(sheet.JudgeCount == 70, "答题卡默认仍是考试模式的 70 题分区");
            sheet.Dispose();

            Item[] fullPaper = ErrorProneStore.Questions.Select(ErrorProneStore.ToItem).ToArray();
            using (AnswerSheet paged = new AnswerSheet
            {
                Paper = fullPaper,
                Answers = Enumerable.Repeat(-1, fullPaper.Length).ToArray(),
                Flags = new bool[fullPaper.Length],
                JudgeCount = fullPaper.Count(question => question.IsJudge)
            })
            {
                Assert(paged.TotalCells == 500 && paged.PageCount == 5,
                    "500 题答题卡按每页 100 题分页");
                Assert(paged.PageStart == 0 && paged.PageEnd == 100,
                    "答题卡首页显示 1-100 题");
                paged.SetPage(2);
                Assert(paged.PageStart == 200 && paged.PageEnd == 300,
                    "答题卡可翻到第 201-300 题");
            }

            using (QuestionView view = new QuestionView { Size = new Size(760, 300) })
            {
                view.Item = new Item
                {
                    IsJudge = false,
                    Text = "用于验证长题目与长解析滚动范围的问题。" + new string('测', 160),
                    Options = new[] { "选项一", "选项二", "选项三" },
                    Answer = 0,
                    Explanation = new QuestionExplanation
                    {
                        Point = "滚动高度",
                        Options = new[]
                        {
                            "正确：" + new string('解', 180),
                            "错误：" + new string('析', 180),
                            "错误：" + new string('说', 180)
                        }
                    }
                };
                view.AnswerIndex = 0;
                view.ExplanationVisible = true;
                using (Bitmap bitmap = new Bitmap(view.Width, view.Height))
                    view.DrawToBitmap(bitmap, new Rectangle(0, 0, view.Width, view.Height));
                int before = (int)typeof(QuestionView)
                    .GetField("_contentHeight", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(view);
                int scroll = 0;
                for (int i = 0; i < 6; i++)
                {
                    view.ApplyWheel(-120);
                    scroll = (int)typeof(QuestionView)
                        .GetField("_scrollY", BindingFlags.Instance | BindingFlags.NonPublic)
                        .GetValue(view);
                    using (Bitmap bitmap = new Bitmap(view.Width, view.Height))
                        view.DrawToBitmap(bitmap, new Rectangle(0, 0, view.Width, view.Height));
                }
                int after = (int)typeof(QuestionView)
                    .GetField("_contentHeight", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(view);
                Console.WriteLine("  [scroll] before=" + before + " after=" + after +
                                  " scroll=" + scroll + " height=" + view.Height);
                Assert(Math.Abs(before - after) <= 2 && scroll > 300,
                    "长解析滚动不会因偏移而缩短可滚动范围");
            }
        }

        private static void ValidateSampler()
        {
            ErrorProneQuestion[] pool = ErrorProneStore.Questions;
            ErrorProneQuestion q = pool[0];
            ErrorProneStat never = null;
            ErrorProneStat wrongLots = new ErrorProneStat { Seen = 6, Wrong = 5, Correct = 1 };
            ErrorProneStat mastered = new ErrorProneStat
                { Seen = 8, Wrong = 0, Correct = 8, LastCorrect = true };
            Assert(ErrorProneSampler.Weight(q, wrongLots) >
                   ErrorProneSampler.Weight(q, never), "反复做错的题权重高于未练过的题");
            Assert(ErrorProneSampler.Weight(q, never) >
                   ErrorProneSampler.Weight(q, mastered), "未练过的题权重高于已掌握的题");

            Dictionary<string, ErrorProneStat> stats = new Dictionary<string, ErrorProneStat>();
            stats[pool[0].id] = wrongLots;
            stats[pool[1].id] = mastered;
            List<int> picked = ErrorProneSampler.Pick(pool, stats, 50, new Random(20261115));
            Assert(picked.Count == 50, "按指定题数抽题");
            Assert(picked.Distinct().Count() == 50, "同一轮不会重复抽到同一题");
            Assert(picked.All(i => i >= 0 && i < pool.Length), "抽题下标合法");
            Assert(ErrorProneSampler.Pick(pool, stats, 999, new Random(1)).Count == 499,
                "最近一次答对的题不再进入下一轮");
            Assert(ErrorProneSampler.Pick(pool,
                    new Dictionary<string, ErrorProneStat>(), 999, new Random(1)).Count == 500,
                "未作答时完整覆盖 500 道专项题");

            // 统计意义上「越错越练」确实生效：重复抽样 200 轮，
            // 高频错题的出现次数应显著高于已掌握题。
            int high = 0, low = 0;
            for (int seed = 0; seed < 200; seed++)
            {
                List<int> round = ErrorProneSampler.Pick(pool, stats, 20, new Random(seed));
                if (round.Contains(0)) high++;
                if (round.Contains(1)) low++;
            }
            Assert(high >= low * 2 && high >= 10,
                "加权抽样让常错题更频繁出现（" + high + " vs " + low + "）");
        }

        private static void ValidateProgress()
        {
            ErrorProneQuestion[] pool = ErrorProneStore.Questions;
            ErrorProneProgress progress = new ErrorProneProgress();
            Assert(!ErrorProneProgressStore.HasResumableRound(progress), "空进度无待续刷轮次");
            progress.RoundIds = new List<string> { pool[0].id, pool[1].id, pool[2].id };
            progress.RoundAnswers = new[] { -1, -1, -1 };
            progress.RoundSize = 3;
            ErrorProneProgressStore.Save(progress);
            Assert(File.Exists(ErrorProneProgressStore.FilePath), "进度文件已写入本机私有目录");

            ErrorProneProgress loaded = ErrorProneProgressStore.Load();
            Assert(loaded.RoundIds.Count == 3 && loaded.RoundSize == 3, "进度保存后可完整读回");
            Assert(ErrorProneProgressStore.HasResumableRound(loaded), "有效轮次可续刷");
            Assert(ErrorProneProgressStore.FirstUnanswered(loaded) == 0, "从第一道未答题续刷");

            ErrorProneProgressStore.RecordAnswer(loaded, pool[0].id, false);
            loaded.RoundAnswers[0] = 1;
            ErrorProneProgressStore.RecordAnswer(loaded, pool[1].id, true);
            loaded.RoundAnswers[1] = 0;
            Assert(loaded.TotalAnswered == 2 && loaded.TotalCorrect == 1, "累计答题统计");
            Assert(loaded.Stats[pool[0].id].Wrong == 1 &&
                   loaded.Stats[pool[1].id].Correct == 1, "单题对错统计");
            Assert(!loaded.Stats[pool[0].id].LastCorrect &&
                   loaded.Stats[pool[1].id].LastCorrect, "记录最近一次作答是否答对");
            Assert(loaded.AnswerLog.Count == 2, "每次作答均有逐条日志");
            Assert(ErrorProneProgressStore.FirstUnanswered(loaded) == 2, "跳到下一道未答题");
            ErrorProneProgressStore.Save(loaded);

            ErrorProneProgressStore.ClearRound(loaded);
            Assert(loaded.RoundIds.Count == 0 && loaded.RoundAnswers.Length == 0,
                "完成本轮后清除断点");
            Assert(loaded.CompletedRounds == 1 && loaded.Stats.Count == 2,
                "累计统计与轮次数保留");

            // 题库重新生成 / 文件被改坏时，不能带着错位的题号续刷。
            ErrorProneProgress broken = new ErrorProneProgress
            {
                RoundIds = new List<string> { "NOT-EXIST" },
                RoundAnswers = new[] { -1 }
            };
            Assert(!ErrorProneProgressStore.HasResumableRound(broken), "无效题号的轮次不可续刷");
            broken.RoundIds = new List<string> { pool[0].id, pool[1].id };
            Assert(!ErrorProneProgressStore.HasResumableRound(broken), "作答数组长度不符不可续刷");
            broken.RoundIds = new List<string> { pool[0].id, pool[0].id };
            broken.RoundAnswers = new[] { -1, -1 };
            Assert(!ErrorProneProgressStore.HasResumableRound(broken),
                "重复题号断点自动失效");
            broken.RoundIds = new List<string> { pool[0].id };
            broken.RoundAnswers = new[] { 99 };
            Assert(!ErrorProneProgressStore.HasResumableRound(broken),
                "越界答案断点自动失效");

            File.WriteAllText(ErrorProneProgressStore.FilePath,
                "{\"SchemaVersion\":1,\"Stats\":{},\"RoundIds\":[\"" +
                pool[0].id + "\"],\"RoundAnswers\":[-1]}");
            Assert(ErrorProneProgressStore.Load().RoundIds.Count == 0,
                "旧版非完整题数断点自动失效");
            File.WriteAllText(ErrorProneProgressStore.FilePath, "{ this is not json");
            Assert(ErrorProneProgressStore.Load().RoundIds.Count == 0, "损坏的进度文件安全回退");
        }

        private static void ValidatePracticeProgress(Bank bank)
        {
            PracticeProgress progress = new PracticeProgress();
            string correctKey = "J:普通刷题正确题";
            string wrongKey = "S:普通刷题错误题";
            PracticeProgressStore.RecordAnswer(progress, correctKey, 0, true);
            PracticeProgressStore.RecordAnswer(progress, wrongKey, 1, false);
            Assert(progress.TotalAnswered == 2 && progress.TotalCorrect == 1,
                "普通刷题累计作答统计");
            Assert(progress.AnswerLog.Count == 2, "普通刷题每次作答均有日志");
            Assert(!PracticeProgressStore.IsEligible(progress, correctKey) &&
                   PracticeProgressStore.IsEligible(progress, wrongKey),
                "普通刷题排除最近答对题并保留错题");

            PracticeProgressStore.Save(progress);
            PracticeProgress loaded = PracticeProgressStore.Load();
            Assert(loaded.Stats[correctKey].LastCorrect &&
                   !loaded.Stats[wrongKey].LastCorrect, "普通刷题掌握状态持久化");
            loaded.RoundKeys = new List<string> { wrongKey };
            loaded.RoundAnswers = new[] { -1 };
            PracticeProgressStore.Save(loaded);
            Assert(PracticeProgressStore.HasResumableRound(
                    PracticeProgressStore.Load()), "普通刷题支持断点续刷");
            PracticeProgressStore.ClearRound(loaded);
            Assert(loaded.RoundKeys.Count == 0 && loaded.Stats.Count == 2,
                "完成普通刷题后清断点并保留统计");
            PracticeProgressStore.Reset();
            Assert(PracticeProgressStore.Load().Stats.Count == 0,
                "普通刷题进度可重置");

            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                SetField(form, "SkipCameraForAutomatedTests", true);
                RadioButton practice = typeof(MainForm).GetField("rbPracticeMode",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                practice.Checked = true;
                Application.DoEvents();
                Invoke(form, "StartExam");
                Application.DoEvents();
                Item[] paper = GetField<Item[]>(form, "_paper");
                Assert(paper != null && paper.Length == 1215,
                    "普通刷题首次覆盖去重后的 1215 题");
                Assert(GetField<Timer>(form, "timerClock") == null,
                    "完整普通刷题仍不计时");
                int answer = paper[0].Answer;
                Invoke(form, "Choose", answer);
                Invoke(form, "Choose", answer);
                PracticeProgress afterAnswer = PracticeProgressStore.Load();
                Assert(afterAnswer.TotalAnswered == 1 &&
                       afterAnswer.AnswerLog.Count == 1,
                    "普通刷题作答后立即记录");
            }
        }

        private static void ValidateUi(Bank bank)
        {
            // 第一轮：切换模式 -> 抽 20 题 -> 作答 -> 落盘。
            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                SetField(form, "SkipCameraForAutomatedTests", true);
                RadioButton radio = FindControl(form, "ErrorProneMode") as RadioButton;
                ComboBox combo = FindControl(form, "RoundSize") as ComboBox;
                Assert(radio != null && radio.Enabled, "入场页存在可用的易错题精练入口");
                LinkLabel disclaimer = FindControl(form, "EntryDisclaimer") as LinkLabel;
                Assert(disclaimer != null && disclaimer.Text.Contains("免责声明"),
                    "入场页提供完整免责声明入口");
                LinkLabel noticeDisclaimer = FindControl(form, "NoticeDisclaimer") as LinkLabel;
                CheckBox agreeDisclaimer = FindControl(form, "AgreeDisclaimer") as CheckBox;
                Assert(noticeDisclaimer != null && agreeDisclaimer != null &&
                       agreeDisclaimer.Text.Contains("已阅读完整免责声明"),
                    "考生须知明确要求阅读完整免责声明");
                FlatBtn reset = FindControl(form, "ResetPractice") as FlatBtn;
                Assert(reset != null && reset.Visible, "入场页存在练习进度重置按钮");
                Assert(combo != null && combo.Items.Count == 1 &&
                       combo.Items[0].ToString().Contains("全部"),
                    "易错精练固定覆盖全部剩余题");
                Assert(!combo.Enabled, "非易错模式下每轮题数禁用");
                radio.Checked = true;
                Application.DoEvents();
                Assert(combo.Enabled && GetField<bool>(form, "_errorProneMode") &&
                       GetField<bool>(form, "_practiceMode"), "切换后进入易错精练练习态");
                Assert(GetField<Button>(form, "btnEnter").Text.Contains("易错精练"),
                    "入场按钮文案切换为易错精练");

                Invoke(form, "StartExam");
                Application.DoEvents();
                Item[] paper = GetField<Item[]>(form, "_paper");
                Assert(paper != null && paper.Length == 500, "首次易错精练完整覆盖 500 题");
                Assert(paper.All(item => item.Explanation != null), "每题都带解析");
                Assert(paper.All(item => !string.IsNullOrEmpty(item.Topic) &&
                                         !string.IsNullOrEmpty(item.Trap)),
                    "每题都带考点与易错原因");
                AnswerSheet sheet = GetField<AnswerSheet>(form, "sheet");
                Assert(sheet.JudgeCount == paper.Count(item => item.IsJudge),
                    "答题卡按本卷实际判断题数分区");
                FlatBtn sheetNext = FindControl(form, "AnswerSheetNext") as FlatBtn;
                Label sheetPage = FindControl(form, "AnswerSheetPage") as Label;
                Assert(sheetNext != null && sheetPage != null &&
                       sheet.PageCount == 5 && sheetPage.Text.Replace(" ", "") == "1/5",
                    "易错精练答题卡显示五页并初始化到第一页");
                if (sheetNext != null) sheetNext.PerformClick();
                Assert(sheet.PageIndex == 1,
                    "答题卡下一页按钮切换到第二页");
                Assert(paper.Take(sheet.JudgeCount).All(item => item.IsJudge) &&
                       paper.Skip(sheet.JudgeCount).All(item => !item.IsJudge),
                    "卷面按判断题在前、单选题在后排列");

                Invoke(form, "Choose", 0);
                Invoke(form, "Choose", 0);
                ErrorProneProgress saved = ErrorProneProgressStore.Load();
                Assert(saved.TotalAnswered == 1, "作答后累计统计已落盘");
                Assert(saved.RoundAnswers.Length == 500 && saved.RoundAnswers[0] >= 0,
                    "本轮作答已持久化");
                Assert(ErrorProneProgressStore.HasResumableRound(saved), "存在可续刷轮次");
            }

            // 第二轮：模拟关闭程序后重开，应恢复上一轮作答并跳到未答题。
            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                SetField(form, "SkipCameraForAutomatedTests", true);
                RadioButton radio = FindControl(form, "ErrorProneMode") as RadioButton;
                radio.Checked = true;
                Application.DoEvents();
                Invoke(form, "StartExam");
                Application.DoEvents();
                Item[] paper = GetField<Item[]>(form, "_paper");
                int[] answers = GetField<int[]>(form, "_answers");
                int cur = GetField<int>(form, "_cur");
                Assert(paper.Length == 500, "续刷沿用上一轮完整 500 题");
                Assert(answers[0] >= 0 && answers.Skip(1).All(value => value < 0),
                    "续刷恢复已作答记录");
                Assert(cur == 1, "续刷定位到第一道未答题");
                Button previous = GetField<Button>(form, "btnPrev");
                Assert(previous.Enabled, "续刷后可回看已答题目");
            }
        }
    }
}
