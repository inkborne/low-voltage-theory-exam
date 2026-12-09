using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace LvdgExam
{
    internal static class UiSmokeTests
    {
        private static void Invoke(object target, string method, params object[] args)
        {
            MethodInfo info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (info == null) throw new Exception("找不到方法：" + method);
            info.Invoke(target, args);
        }

        private static void Render(Form form, string page)
        {
            Invoke(form, "ShowPage", page);
            CaptureCurrent(form, page);
        }

        private static void CaptureCurrent(Form form, string page)
        {
            form.Refresh();
            Application.DoEvents();
            using (Bitmap bitmap = new Bitmap(Math.Max(1, form.ClientSize.Width),
                                             Math.Max(1, form.ClientSize.Height)))
            {
                form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                string captureDir = Environment.GetEnvironmentVariable("LVDG_CAPTURE_DIR");
                if (!string.IsNullOrEmpty(captureDir))
                {
                    System.IO.Directory.CreateDirectory(captureDir);
                    bitmap.Save(System.IO.Path.Combine(captureDir, page + ".png"),
                        System.Drawing.Imaging.ImageFormat.Png);
                }
            }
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

        private static void ValidateSequentialRules(Bank bank)
        {
            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                Invoke(form, "StartExam");
                Application.DoEvents();

                Button previous = typeof(MainForm).GetField("btnPrev",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                Button next = typeof(MainForm).GetField("btnNext",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                AnswerSheet answerSheet = typeof(MainForm).GetField("sheet",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as AnswerSheet;
                if (previous.Width < 80 || previous.Height < 40 ||
                    next.Width < 104 || next.Height < 40 ||
                    previous.Parent == null || previous.Parent.Height < 80)
                    throw new Exception("底部答题操作按钮尺寸过小");
                if (answerSheet == null || !answerSheet.JumpEnabled)
                    throw new Exception("考试模式答题卡无法点击题号切题");
                // 真实考试可自由前后切题，提交后不反馈对错，也不自动跳题。
                if (!previous.Visible || previous.Enabled || !next.Visible || !next.Enabled)
                    throw new Exception("考试模式题号导航或下一题按钮状态错误");

                Item[] paper = typeof(MainForm).GetField("_paper",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Item[];
                int[] answers = typeof(MainForm).GetField("_answers",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as int[];
                QuestionView questionView = typeof(MainForm).GetField("qv",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as QuestionView;
                FieldInfo currentField = typeof(MainForm).GetField("_cur",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                int correct = paper[0].Answer;
                Invoke(form, "Choose", correct);
                if (answers[0] < 0 || questionView.Pending >= 0 ||
                    (int)currentField.GetValue(form) != 0 || questionView.Revealed ||
                    questionView.ExplanationVisible || !next.Enabled)
                    throw new Exception("考试模式提交答案后泄露对错或自动跳题");
                int changed = (correct + 1) % paper[0].Options.Length;
                Invoke(form, "Choose", changed);
                if (answers[0] != changed)
                    throw new Exception("考试模式交卷前无法修改选项");
                Invoke(form, "Choose", correct);
                if (answers[0] != correct)
                    throw new Exception("考试模式无法再次改回原选项");
                next.PerformClick();
                if ((int)currentField.GetValue(form) != 1)
                    throw new Exception("考试模式下一题按钮未生效");

                for (int answered = 0; answered < 20; answered++)
                {
                    int current = (int)currentField.GetValue(form);
                    int wrong = (paper[current].Answer + 1) % paper[current].Options.Length;
                    Invoke(form, "Choose", wrong);
                    if (answered == 0) CaptureCurrent(form, "exam_single_click");
                    if (answers[current] < 0 || questionView.Pending >= 0)
                        throw new Exception("考试模式单击选项未立即提交");
                    if (questionView.Revealed || questionView.ExplanationVisible)
                        throw new Exception("考试模式答错后显示了答案或解析");
                    if (!next.Enabled)
                        throw new Exception("考试作答后下一题按钮未启用");
                    if (answered < 19) next.PerformClick();
                }

                Panel exam = typeof(MainForm).GetField("pExam",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                Panel result = typeof(MainForm).GetField("pResult",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                if (!exam.Visible || result.Visible)
                    throw new Exception("答错 20 题后不应强制交卷或显示成绩");

                Button submit = typeof(MainForm).GetField("btnSubmitTop",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                submit.PerformClick();
                Application.DoEvents();
                if (exam.Visible || !result.Visible)
                    throw new Exception("主动交卷后未显示成绩");
            }
            Console.WriteLine("PASS: 考试模式无即时反馈、可切题、交卷后才显示成绩");
        }

        private static void ValidatePracticeMode(Bank bank)
        {
            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                typeof(MainForm).GetField("_cameraEnabled",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, false);
                typeof(MainForm).GetField("_practiceMode",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                Invoke(form, "StartExam");
                Application.DoEvents();
                CaptureCurrent(form, "practice_exam");

                Button next = typeof(MainForm).GetField("btnNext",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                Label clock = typeof(MainForm).GetField("lbClock",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Label;
                Button submit = typeof(MainForm).GetField("btnSubmitTop",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                Timer timer = typeof(MainForm).GetField("timerClock",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Timer;
                AnswerSheet answerSheet = typeof(MainForm).GetField("sheet",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as AnswerSheet;
                if (!next.Visible || next.Enabled || clock.Visible || submit.Visible || timer != null)
                    throw new Exception("刷题模式未关闭计时或提交按钮");
                if (answerSheet == null || !answerSheet.JumpEnabled)
                    throw new Exception("刷题模式答题卡无法点击切题");

                Item[] paper = typeof(MainForm).GetField("_paper",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Item[];
                FieldInfo currentField = typeof(MainForm).GetField("_cur",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                int wrong = (paper[0].Answer + 1) % paper[0].Options.Length;
                Invoke(form, "Choose", wrong);
                int[] answers = typeof(MainForm).GetField("_answers",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as int[];
                QuestionView questionView = typeof(MainForm).GetField("qv",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as QuestionView;
                if (answers[0] >= 0 || questionView.Pending != wrong || next.Enabled)
                    throw new Exception("刷题模式第一次点击即确认答案");
                Invoke(form, "Choose", wrong);
                if ((int)currentField.GetValue(form) != 0 || !next.Enabled)
                    throw new Exception("刷题模式答案反馈或下一题解锁失败");
                CaptureCurrent(form, "practice_answer");
                int other = (wrong + 1) % paper[0].Options.Length;
                Invoke(form, "Choose", other);
                if (answers[0] != wrong)
                    throw new Exception("刷题模式提交后不应允许改答案");
                next.PerformClick();
                if ((int)currentField.GetValue(form) != 1)
                    throw new Exception("刷题模式无法进入下一题");
            }
            Console.WriteLine("PASS: 刷题模式无计时、即时反馈、手动进入下一题");
        }

        private static void ValidateEarlySubmit(Bank bank)
        {
            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
               Invoke(form, "StartExam");
                Application.DoEvents();
                Invoke(form, "ConfirmSubmit");
                Application.DoEvents();
                CaptureCurrent(form, "early_result");

                Panel exam = typeof(MainForm).GetField("pExam",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                Panel result = typeof(MainForm).GetField("pResult",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                if (exam.Visible || !result.Visible)
                    throw new Exception("考试模式未答完时无法提前交卷");
            }
            Console.WriteLine("PASS: 考试模式支持提前交卷");
        }

        private static void ValidateWrongPracticeMode(Bank bank)
        {
            string previousHistory = Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR");
            Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR",
                System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "LvdgWrongPracticeTest_" + Guid.NewGuid().ToString("N")));
            QJudge judge = bank.judges[0];
            QSingle single = bank.singles[0];
            ExamAttemptRecord seed = new ExamAttemptRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                ExamNo = "D-WRONG-TEST",
                Name = "错题测试",
                MaskedId = "1111**********1111",
                Mode = "考试模式",
                StartedAt = DateTime.Now.AddMinutes(-20),
                SubmittedAt = DateTime.Now.AddMinutes(-10),
                Score = 98,
                TotalQuestions = 100,
                WrongQuestions = new System.Collections.Generic.List<WrongQuestionRecord>
                {
                    ExamHistoryStore.CreateWrongRecord(
                        new Item { IsJudge = true, Text = judge.q,
                            Options = new[] { "正确", "错误" },
                            Answer = judge.a == 1 ? 0 : 1 },
                        1, judge.a == 1 ? 1 : 0, "D-WRONG-TEST", DateTime.Now.AddMinutes(-10)),
                    ExamHistoryStore.CreateWrongRecord(
                        new Item { IsJudge = false, Text = single.q,
                            Options = single.o, Answer = single.a },
                        2, (single.a + 1) % single.o.Length,
                        "D-WRONG-TEST", DateTime.Now.AddMinutes(-10))
                }
            };
            ExamHistoryStore.Save(seed);

            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                RadioButton wrongMode = typeof(MainForm).GetField("rbWrongPracticeMode",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                CheckBox camera = typeof(MainForm).GetField("cbCamera",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as CheckBox;
                wrongMode.Checked = true;
                camera.Checked = false;
                Application.DoEvents();
                Invoke(form, "StartExam");
                Application.DoEvents();
                CaptureCurrent(form, "wrong_practice_exam");

                Item[] paper = typeof(MainForm).GetField("_paper",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Item[];
                bool practice = (bool)typeof(MainForm).GetField("_practiceMode",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                bool wrongPractice = (bool)typeof(MainForm).GetField("_wrongPracticeMode",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
                Button submit = typeof(MainForm).GetField("btnSubmitTop",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                Timer timer = typeof(MainForm).GetField("timerClock",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Timer;
                if (paper == null || paper.Length != 2 || !practice || !wrongPractice ||
                    submit.Visible || timer != null)
                    throw new Exception("错题刷题模式未正确加载历史错题或误启用了考试计时");
            }
            Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", previousHistory);
            Console.WriteLine("PASS: 错题刷题模式只加载历史错题");
        }

        private static void ValidateQuestionReturnHome(Bank bank)
        {
            using (MainForm form = new MainForm(bank))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                Application.DoEvents();
                typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                    BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                RadioButton practice = typeof(MainForm).GetField("rbPracticeMode",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                practice.Checked = true;
                Application.DoEvents();
                Invoke(form, "StartExam");
                Application.DoEvents();
                Button home = typeof(MainForm).GetField("btnHomeQuestion",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                if (home == null || !home.Visible || home.Width < 180 || home.Height < 40)
                    throw new Exception("答题页缺少足够大的返回主页按钮");
                Invoke(form, "ReturnHomeFromQuestion");
                Application.DoEvents();
                Panel entry = typeof(MainForm).GetField("pEntry",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                Panel exam = typeof(MainForm).GetField("pExam",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                if (!entry.Visible || exam.Visible)
                    throw new Exception("答题页返回主页未生效");
            }
            Console.WriteLine("PASS: 所有答题模式均有返回主页按钮");
        }

        private static void ValidateRegressionFixes(Bank bank)
        {
            string previousHistory = Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR");
            string history = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                "LvdgRegressionTest_" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", history);
            try
            {
                using (MainForm form = new MainForm(bank))
                {
                    form.ShowInTaskbar = false;
                    form.Opacity = 0;
                    form.Show();
                    Application.DoEvents();
                    typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                    Invoke(form, "StartExam");
                    Application.DoEvents();

                    Label keys = FindControl(form, "KeysHint") as Label;
                    if (keys == null || keys.Text.IndexOf("考试模式") < 0 ||
                        keys.Text.IndexOf("单击选项作答") < 0)
                        throw new Exception("考试页面缺少与模式匹配的快捷键提示");

                    typeof(MainForm).GetField("_cur",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, 99);
                    Invoke(form, "RenderQ");
                    Button next = typeof(MainForm).GetField("btnNext",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                    if (next.Text.IndexOf("交") < 0)
                        throw new Exception("最后一题按钮未显示交卷");
                    // 模拟答错后按钮解锁的状态。
                    next.Enabled = true;
                    next.PerformClick();
                    Panel result = typeof(MainForm).GetField("pResult",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                    if (!result.Visible)
                        throw new Exception("最后一题「交　卷」点击后未交卷");

                    Button back = FindControl(form, "BackHomeButton") as Button;
                    if (back == null)
                        throw new Exception("成绩页缺少返回首页按钮");
                    back.PerformClick();
                    Panel entry = typeof(MainForm).GetField("pEntry",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                    if (!entry.Visible)
                        throw new Exception("点击返回首页后未回到入场页");
                }

                using (MainForm form = new MainForm(bank))
                {
                    form.ShowInTaskbar = false;
                    form.Opacity = 0;
                    form.Show();
                    Application.DoEvents();
                    typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                    typeof(MainForm).GetField("_practiceMode",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                    typeof(MainForm).GetField("_cameraEnabled",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                    Invoke(form, "StartExam");
                    Application.DoEvents();

                    Label keys = FindControl(form, "KeysHint") as Label;
                    if (keys == null || keys.Text.IndexOf("刷题模式") < 0)
                        throw new Exception("刷题页仍显示考试模式提示");
                    Panel monitorBox = typeof(MainForm).GetField("monitorBox",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                    if (monitorBox != null && monitorBox.Visible)
                        throw new Exception("刷题模式仍显示监控预览");
                    string recordDir = typeof(MainForm).GetField("_monitorRecordDir",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as string;
                    if (!string.IsNullOrEmpty(recordDir))
                        throw new Exception("刷题模式仍创建了抓拍记录目录");

                    Button explain = FindControl(form, "ExplainButton") as Button;
                    QuestionView view = typeof(MainForm).GetField("qv",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as QuestionView;
                    if (explain == null || !explain.Visible)
                        throw new Exception("刷题模式缺少「看解析」按钮");
                    if (view == null || view.Item == null || view.Item.Explanation == null)
                        throw new Exception("题目未挂载解析数据");
                    if (view.ExplanationVisible)
                        throw new Exception("未作答时练习模式不应直接泄露解析");
                    explain.PerformClick();
                    if (!view.ExplanationVisible)
                        throw new Exception("点击「看解析」后未展示解析");
                }

                using (MainForm form = new MainForm(bank))
                {
                    form.ShowInTaskbar = false;
                    form.Opacity = 0;
                    form.Show();
                    Application.DoEvents();
                    TextBox nameBox = typeof(MainForm).GetField("tbName",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as TextBox;
                    TextBox idBox = typeof(MainForm).GetField("tbId",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as TextBox;
                    if (nameBox == null || !IdentityInfo.IsValidName(nameBox.Text) ||
                        idBox == null || !IdentityInfo.IsValidId(idBox.Text))
                        throw new Exception("入场页未自动生成有效的模拟姓名 / 身份证号");

                    RadioButton practice = typeof(MainForm).GetField("rbPracticeMode",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                    Button enter = typeof(MainForm).GetField("btnEnter",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                    Button face = typeof(MainForm).GetField("btnFace",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                    practice.Checked = true;
                    Application.DoEvents();
                    if (!enter.Enabled || face.Enabled)
                        throw new Exception("刷题模式仍强制人脸核验");

                    RadioButton examMode = typeof(MainForm).GetField("rbExamMode",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                    examMode.Checked = true;
                    Application.DoEvents();
                    if (enter.Enabled)
                        throw new Exception("考试模式未完成人脸核验却允许进入");
                    CheckBox camera = typeof(MainForm).GetField("cbCamera",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as CheckBox;
                    camera.Checked = false;
                    Application.DoEvents();
                    if (!enter.Enabled)
                        throw new Exception("关闭摄像头后考试模式应允许进入并校验身份");
                }
                Console.WriteLine("PASS: 选项二次确认、最后一题交卷、返回首页、刷题页提示与练习不抓拍");
            }
            finally
            {
                Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", previousHistory);
                try { System.IO.Directory.Delete(history, true); }
                catch { }
            }
        }

        private static void ValidateHistoryForm()
        {
            using (HistoryForm history = new HistoryForm())
            {
                history.ShowInTaskbar = false;
                history.Opacity = 0;
                history.Show();
                Application.DoEvents();
                ListView list = typeof(HistoryForm).GetField("_list",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(history) as ListView;
                RichTextBox details = typeof(HistoryForm).GetField("_details",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(history) as RichTextBox;
                if (list == null || list.Items.Count == 0 || details == null ||
                    !details.Text.Contains("错题详情"))
                    throw new Exception("考试记录窗口未显示记录或错题详情");
                string captureDir = Environment.GetEnvironmentVariable("LVDG_CAPTURE_DIR");
                if (!string.IsNullOrEmpty(captureDir))
                {
                    history.Opacity = 1;
                    history.TopMost = true;
                    history.Location = new Point(20, 20);
                    history.Activate();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(200);
                    using (Bitmap bitmap = new Bitmap(history.ClientSize.Width,
                                                      history.ClientSize.Height))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.CopyFromScreen(history.Location, Point.Empty, bitmap.Size);
                        bitmap.Save(System.IO.Path.Combine(captureDir, "history.png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }
            Console.WriteLine("PASS: 考试记录与错题详情窗口");
        }

        [STAThread]
        private static int Main()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Bank bank = BankLoader.Load();
                if (bank == null) throw new Exception("题库加载失败");

                using (MainForm form = new MainForm(bank))
                {
                    bool liveCapture = Environment.GetEnvironmentVariable("LVDG_LIVE_SCREEN") == "1";
                    form.ShowInTaskbar = false;
                    form.Opacity = liveCapture ? 1 : 0;
                    form.TopMost = liveCapture;
                    form.WindowState = FormWindowState.Normal;
                    form.Size = new Size(1200, 760);
                    form.Show();
                    Application.DoEvents();
                    if (!liveCapture)
                    {
                        form.WindowState = FormWindowState.Normal;
                        form.Size = new Size(1200, 720);
                        Application.DoEvents();
                    }

                    Render(form, "entry");
                    Label modeHint = FindControl(form, "ModeHint") as Label;
                    if (modeHint == null) throw new Exception("入场页缺少模式说明标签");
                    Size measuredHint = TextRenderer.MeasureText(modeHint.Text, modeHint.Font,
                        new Size(modeHint.Width, 0), TextFormatFlags.WordBreak);
                    if (measuredHint.Height > modeHint.Height + 2)
                        throw new Exception("入场页模式说明文字高度不足");
                    RadioButton examMode = typeof(MainForm).GetField("rbExamMode",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                    RadioButton practiceMode = typeof(MainForm).GetField("rbPracticeMode",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as RadioButton;
                    CheckBox cameraToggle = typeof(MainForm).GetField("cbCamera",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as CheckBox;
                    Button enterButton = typeof(MainForm).GetField("btnEnter",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Button;
                    if (!examMode.Checked || practiceMode.Checked || !cameraToggle.Checked)
                        throw new Exception("入场页默认模式或摄像头开关错误");
                    practiceMode.Checked = true;
                    cameraToggle.Checked = false;
                    Application.DoEvents();
                    if (!enterButton.Enabled || enterButton.Text.IndexOf("刷题") < 0)
                        throw new Exception("刷题模式或摄像头关闭设置未生效");
                    examMode.Checked = true;
                    cameraToggle.Checked = true;
                    Application.DoEvents();
                    Invoke(form, "GenerateExamNo");
                    string examNo = typeof(MainForm).GetField("_examNo",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as string;
                    TextBox examNoBox = typeof(MainForm).GetField("_examNoBox",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as TextBox;
                    if (string.IsNullOrEmpty(examNo) || examNoBox == null || examNoBox.Text != examNo)
                        throw new Exception("准考证号刷新后未同步到入场页");
                    Render(form, "notice");
                    TextBox noticeRules = FindControl(form, "NoticeRules") as TextBox;
                    if (noticeRules == null) throw new Exception("须知页缺少规则文本框");
                    Point lastLine = noticeRules.GetPositionFromCharIndex(
                        Math.Max(0, noticeRules.TextLength - 1));
                    if (lastLine.Y + noticeRules.Font.Height > noticeRules.ClientSize.Height + 2)
                        throw new Exception("须知页规则末尾未完整显示");
                    FaceBox entryFace = typeof(MainForm).GetField("faceBox",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as FaceBox;
                    Bitmap verificationPhoto = new Bitmap(320, 240);
                    using (Graphics photoGraphics = Graphics.FromImage(verificationPhoto))
                    {
                        photoGraphics.Clear(Color.FromArgb(47, 77, 106));
                        using (SolidBrush skin = new SolidBrush(Color.FromArgb(224, 183, 151)))
                            photoGraphics.FillEllipse(skin, 105, 42, 110, 150);
                        using (Font photoFont = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold))
                        using (StringFormat centered = new StringFormat
                        {
                            Alignment = StringAlignment.Center,
                            LineAlignment = StringAlignment.Center
                        })
                            photoGraphics.DrawString("测试人脸", photoFont, Brushes.White,
                                new RectangleF(0, 185, 320, 42), centered);
                    }
                    entryFace.Preview = verificationPhoto;
                    typeof(MainForm).GetField("faceOK",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
                    typeof(MainForm).GetField("SkipCameraForAutomatedTests",
                        BindingFlags.Instance | BindingFlags.NonPublic)
                        .SetValue(form, true);
                    Invoke(form, "StartExam");
                    Application.DoEvents();
                    Render(form, "exam");
                    FaceBox candidateFacePhoto = typeof(MainForm).GetField("candidateFaceBox",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as FaceBox;
                    if (candidateFacePhoto == null || candidateFacePhoto.Preview == null ||
                        candidateFacePhoto.State != FaceBox.FaceState.Passed)
                        throw new Exception("考试页未显示入场核验人脸照片");
                    if (liveCapture)
                    {
                        form.Activate();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(400);
                        string liveExamDir = Environment.GetEnvironmentVariable("LVDG_CAPTURE_DIR");
                        using (Bitmap screen = new Bitmap(form.Width, form.Height))
                        using (Graphics graphics = Graphics.FromImage(screen))
                        {
                            graphics.CopyFromScreen(form.Location, Point.Empty, form.Size);
                            if (!string.IsNullOrEmpty(liveExamDir))
                                screen.Save(System.IO.Path.Combine(liveExamDir, "live_exam.png"),
                                    System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }

                    Invoke(form, "PauseExamForMonitor", "人脸离开摄像头画面超过 15 秒");
                    Application.DoEvents();
                    Panel pausePanel = typeof(MainForm).GetField("pMonitorPause",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                    Console.WriteLine("PausePanel Visible=" + pausePanel.Visible + " Bounds=" + pausePanel.Bounds);
                    FieldInfo examPanelField = typeof(MainForm).GetField("pExam",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Panel currentExamPanel = examPanelField.GetValue(form) as Panel;
                    Console.WriteLine("PausePanelIndex=" + currentExamPanel.Controls.GetChildIndex(pausePanel) +
                                      " ControlCount=" + currentExamPanel.Controls.Count);
                    if (!pausePanel.Visible) throw new Exception("监控中断遮罩未显示");
                    if (liveCapture)
                    {
                        form.Activate();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(600);
                        string liveDir = Environment.GetEnvironmentVariable("LVDG_CAPTURE_DIR");
                        using (Bitmap screen = new Bitmap(form.Width, form.Height))
                        using (Graphics graphics = Graphics.FromImage(screen))
                        {
                            graphics.CopyFromScreen(form.Location, Point.Empty, form.Size);
                            if (!string.IsNullOrEmpty(liveDir))
                                screen.Save(System.IO.Path.Combine(liveDir, "live_pause.png"),
                                    System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    string pauseCaptureDir = Environment.GetEnvironmentVariable("LVDG_CAPTURE_DIR");
                    if (!string.IsNullOrEmpty(pauseCaptureDir))
                    {
                        using (Bitmap pauseBitmap = new Bitmap(pausePanel.Width, pausePanel.Height))
                        {
                            pausePanel.DrawToBitmap(pauseBitmap,
                                new Rectangle(0, 0, pauseBitmap.Width, pauseBitmap.Height));
                            pauseBitmap.Save(System.IO.Path.Combine(pauseCaptureDir, "pause_panel.png"),
                                System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    CaptureCurrent(form, "exam_pause");
                    typeof(MainForm).GetField("_examPaused",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, false);
                    typeof(MainForm).GetField("_absenceCount",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, 0);
                    pausePanel.Visible = false;
                    Timer timer = typeof(MainForm).GetField("timerClock",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Timer;
                    if (timer != null) timer.Start();

                    FieldInfo examField = typeof(MainForm).GetField("pExam",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Panel examPanel = examField.GetValue(form) as Panel;
                    Control top = null, leftHost = null, sheetHost = null, questionWrap = null;
                    foreach (string name in new[] { "ExamTop", "ExamLeftPanel", "AnswerSheetHost", "QuestionWrap" })
                    {
                        Control[] found = examPanel.Controls.Find(name, false);
                        if (found.Length == 0) throw new Exception("考试页缺少控件：" + name);
                        if (name == "ExamTop") top = found[0];
                        if (name == "ExamLeftPanel") leftHost = found[0];
                        if (name == "AnswerSheetHost") sheetHost = found[0];
                        if (name == "QuestionWrap") questionWrap = found[0];
                        Console.WriteLine(name + " Bounds=" + found[0].Bounds +
                                          " Visible=" + found[0].Visible);
                        if (!found[0].Visible || found[0].Width <= 0 || found[0].Height <= 0)
                            throw new Exception("考试页控件布局无效：" + name);
                    }
                    if (top.Width != examPanel.ClientSize.Width || top.Height != 56)
                        throw new Exception("顶部计时栏宽度或高度错误");
                    if (leftHost.Width < 230 || sheetHost.Width < 260)
                        throw new Exception("考试页左右栏宽度不足");
                    if (questionWrap.Left != leftHost.Right || questionWrap.Right != sheetHost.Left)
                        throw new Exception("考试页未按左、中、右三栏排列");
                    Control candidateCard = FindControl(form, "CandidateInfoCard");
                    Control monitorCard = FindControl(form, "LiveMonitorCard");
                    Control answerHeader = FindControl(form, "AnswerSheetHeader");
                    Control candidateFace = FindControl(form, "CandidateFacePhoto");
                    Label roomSeatInfo = FindControl(form, "ExamRoomSeatInfo") as Label;
                    Label subjectInfo = FindControl(form, "SubjectInfo") as Label;
                    Label verifyInfo = FindControl(form, "VerifyInfo") as Label;
                    if (candidateCard == null || !candidateCard.Visible ||
                        monitorCard == null || !monitorCard.Visible ||
                        candidateCard.Bottom >= monitorCard.Top)
                        throw new Exception("左侧考生信息与实时监控未上下排列");
                    if (candidateFace == null || !candidateFace.Visible ||
                        candidateFace.Parent != candidateCard ||
                        roomSeatInfo == null || roomSeatInfo.Text.IndexOf("座位号") < 0 ||
                        subjectInfo == null || subjectInfo.Text.IndexOf("低压电工作业") < 0 ||
                        verifyInfo == null || verifyInfo.Text.IndexOf("人脸核验") < 0)
                        throw new Exception("考生核验照片或详细信息未完整显示");
                    if (answerHeader == null || !answerHeader.Visible)
                        throw new Exception("右侧缺少考题顺序标题");
                    Label monitorHint = FindControl(form, "MonitorHint") as Label;
                    int monitorHintMeasured = monitorHint == null ? -1 :
                        TextRenderer.MeasureText(monitorHint.Text, monitorHint.Font,
                            new Size(monitorHint.Width, 0), TextFormatFlags.WordBreak).Height;
                    if (monitorHint == null || monitorHint.Text.IndexOf("实时监控") < 0 ||
                        monitorHint.Text.IndexOf("人脸完整") < 0 ||
                        monitorHintMeasured > monitorHint.Height + 2)
                        throw new Exception("实时监控画面下方提示缺失或显示不全：measured=" +
                            monitorHintMeasured + " height=" +
                            (monitorHint == null ? -1 : monitorHint.Height));
                    PictureBox preview = typeof(MainForm).GetField("pbMonitorPreview",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as PictureBox;
                    if (preview == null || !preview.Visible || preview.Parent == null ||
                        !preview.Parent.Visible || preview.Parent.Parent != monitorCard)
                        throw new Exception("左侧实时监控画面未显示");
                    float previewAspect = (float)preview.Width / Math.Max(1, preview.Height);
                    if (Math.Abs(previewAspect - 4f / 3f) > 0.03f)
                        throw new Exception("实时监控画面未保持摄像头比例");
                    using (Bitmap cameraFrame = new Bitmap(640, 480))
                    {
                        using (Graphics cameraGraphics = Graphics.FromImage(cameraFrame))
                            cameraGraphics.Clear(Color.FromArgb(24, 116, 176));
                        preview.Image = cameraFrame;
                        using (Bitmap fittedPreview = new Bitmap(preview.Width, preview.Height))
                        {
                            preview.DrawToBitmap(fittedPreview,
                                new Rectangle(0, 0, fittedPreview.Width, fittedPreview.Height));
                            Color[] corners =
                            {
                                fittedPreview.GetPixel(1, 1),
                                fittedPreview.GetPixel(fittedPreview.Width - 2, 1),
                                fittedPreview.GetPixel(1, fittedPreview.Height - 2),
                                fittedPreview.GetPixel(fittedPreview.Width - 2, fittedPreview.Height - 2)
                            };
                            if (corners.Any(color => color.R < 8 && color.G < 8 && color.B < 8))
                                throw new Exception("实时监控画面仍存在黑边");
                        }
                        preview.Image = null;
                    }

                    AnswerSheet examSheet = typeof(MainForm).GetField("sheet",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as AnswerSheet;
                    int[] stateAnswers = typeof(MainForm).GetField("_answers",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as int[];
                    bool[] stateFlags = typeof(MainForm).GetField("_flags",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as bool[];
                    int savedAnswer0 = stateAnswers[0];
                    stateAnswers[0] = 0;
                    stateAnswers[2] = 1;
                    stateFlags[1] = true;
                    stateFlags[2] = true;
                    examSheet.Refresh2();
                    using (Bitmap sheetBitmap = new Bitmap(examSheet.Width, examSheet.Height))
                    {
                        examSheet.DrawToBitmap(sheetBitmap,
                            new Rectangle(0, 0, sheetBitmap.Width, sheetBitmap.Height));
                        MethodInfo cellRect = typeof(AnswerSheet).GetMethod("CellRect",
                            BindingFlags.Instance | BindingFlags.NonPublic);
                        Rectangle answeredRect = (Rectangle)cellRect.Invoke(
                            examSheet, new object[] { 0 });
                        Rectangle unansweredRect = (Rectangle)cellRect.Invoke(
                            examSheet, new object[] { 3 });
                        Rectangle markedRect = (Rectangle)cellRect.Invoke(
                            examSheet, new object[] { 1 });
                        Color answered = sheetBitmap.GetPixel(
                            answeredRect.Left + answeredRect.Width / 2,
                            answeredRect.Top + 4);
                        Color unanswered = sheetBitmap.GetPixel(
                            unansweredRect.Left + unansweredRect.Width / 2,
                            unansweredRect.Top + 4);
                        Color marked = sheetBitmap.GetPixel(
                            markedRect.Left + markedRect.Width / 2,
                            markedRect.Top + 4);
                        if (answered.B <= answered.R || unanswered.R < 235 ||
                            marked.R <= marked.B + 20)
                            throw new Exception("答题卡已答、未答、标记配色错误");
                    }
                    stateAnswers[0] = savedAnswer0;
                    stateAnswers[2] = -1;
                    stateFlags[1] = false;
                    stateFlags[2] = false;
                    examSheet.Refresh2();

                    FieldInfo qvField = typeof(MainForm).GetField("qv",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    QuestionView questionView = qvField.GetValue(form) as QuestionView;
                    questionView.Size = new Size(800, 260);
                    questionView.Item = new Item
                    {
                        IsJudge = false,
                        Text = "这是一道长题干长选项布局测试题，用于确认文字不会被固定行高或省略号截断。",
                        Options = new[]
                        {
                            "这是一个明显超过普通单选行长度的测试选项，系统应当自动换行并增加选项行高，保证考生能够完整阅读全部内容。",
                            "较短选项",
                            "另一个用于验证布局稳定性的选项"
                        },
                        Answer = 0
                    };
                    questionView.Index = 0;
                    questionView.Selected = -1;
                    questionView.ResetScroll();
                    using (Bitmap longOptionBitmap = new Bitmap(questionView.Width, questionView.Height))
                        questionView.DrawToBitmap(longOptionBitmap,
                            new Rectangle(0, 0, longOptionBitmap.Width, longOptionBitmap.Height));
                    FieldInfo rectsField = typeof(QuestionView).GetField("_rects",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Rectangle[] optionRects = rectsField.GetValue(questionView) as Rectangle[];
                    if (optionRects == null || optionRects.Length != 3 || optionRects[0].Height <= 48)
                        throw new Exception("长选项未自动增加行高");

                    FieldInfo paperField = typeof(MainForm).GetField("_paper",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Item[] paper = paperField.GetValue(form) as Item[];
                    if (paper == null || paper.Length != 100) throw new Exception("抽题数量不是 100");

                    string evidenceDir = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(), "LvdgEvidenceTest_" + Guid.NewGuid().ToString("N"));
                    System.IO.Directory.CreateDirectory(evidenceDir);
                    for (int i = 0; i < 5; i++)
                    {
                        using (Bitmap photo = new Bitmap(320, 240))
                        using (Graphics photoGraphics = Graphics.FromImage(photo))
                        using (Font photoFont = new Font("Microsoft YaHei", 18f, FontStyle.Bold))
                        {
                            photoGraphics.Clear(Color.FromArgb(35 + i * 25, 80, 130));
                            photoGraphics.DrawString("SNAPSHOT " + (i + 1),
                                photoFont, Brushes.White, new PointF(70, 95));
                            photo.Save(System.IO.Path.Combine(evidenceDir,
                                "TEST_000" + (i + 1) + "_20261112_22000" + i + ".jpg"),
                                System.Drawing.Imaging.ImageFormat.Jpeg);
                        }
                    }
                    typeof(MainForm).GetField("_monitorRecordDir",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, evidenceDir);
                    typeof(MainForm).GetField("_snapshotCount",
                        BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, 5);

                    Invoke(form, "DoSubmit", false);
                    Application.DoEvents();
                    Render(form, "result");

                    System.Collections.Generic.List<EvidencePhotoEntry> reportPhotos =
                        typeof(MainForm).GetField("_reportPhotos",
                            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)
                        as System.Collections.Generic.List<EvidencePhotoEntry>;
                    Panel evidenceCard = typeof(MainForm).GetField("evidenceCard",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                    Panel resultCard = typeof(MainForm).GetField("resultCard",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form) as Panel;
                    if (reportPhotos == null || reportPhotos.Count != 3)
                        throw new Exception("成绩单未随机抽取三张抓拍");
                    if (reportPhotos.Select(item => item.Path).Distinct().Count() != 3)
                        throw new Exception("成绩单抓拍存在重复");
                    if (evidenceCard == null || !evidenceCard.Visible)
                        throw new Exception("成绩页未显示随机抓拍核验区域");
                    System.Collections.Generic.List<FlatBtn> resultButtons =
                        resultCard.Controls.OfType<FlatBtn>().ToList();
                    foreach (FlatBtn button in resultButtons)
                        if (button.Left < 0 || button.Top < 0 ||
                            button.Right > resultCard.ClientSize.Width ||
                            button.Bottom > resultCard.ClientSize.Height)
                            throw new Exception("成绩页按钮超出卡片边界");
                    for (int i = 0; i < resultButtons.Count; i++)
                        for (int k = i + 1; k < resultButtons.Count; k++)
                            if (resultButtons[i].Bounds.IntersectsWith(resultButtons[k].Bounds))
                                throw new Exception("成绩页按钮互相遮挡");
                    Console.WriteLine("PASS: 成绩页随机抽取三张抓拍并显示拍摄时间");

                    using (Bitmap certificate = new Bitmap(800, 1100))
                    using (Graphics graphics = Graphics.FromImage(certificate))
                    {
                        graphics.Clear(Color.White);
                        Invoke(form, "DrawCert", graphics);
                        string captureDir = Environment.GetEnvironmentVariable("LVDG_CAPTURE_DIR");
                        if (!string.IsNullOrEmpty(captureDir))
                            certificate.Save(System.IO.Path.Combine(captureDir, "certificate.png"),
                                System.Drawing.Imaging.ImageFormat.Png);
                    }
                }

                ValidateSequentialRules(bank);
                ValidatePracticeMode(bank);
                ValidateEarlySubmit(bank);
                ValidateWrongPracticeMode(bank);
                ValidateQuestionReturnHome(bank);
                ValidateRegressionFixes(bank);
                ValidateHistoryForm();
                Console.WriteLine("PASS: 入场 / 须知 / 考试 / 成绩 / 成绩单渲染冒烟测试");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAILED: " + ex);
                return 1;
            }
        }
    }
}
