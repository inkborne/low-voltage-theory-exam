using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LvdgExam
{
    class MainForm : Form
    {
        private readonly Bank _bank;
        private readonly Random _rnd = new Random();

        // 页面
        private Panel pEntry, pNotice, pExam, pResult;

        // 入场
        private TextBox tbName, tbId;
        private Label lbFaceState, lbFaceHint;
        private ProcessBar faceBar;
        private FlatBtn btnFace, btnEnter;
        private FaceBox faceBox;
        private bool faceOK = false;
        private int _verifyGeneration;
        private string _examNo;
        private TextBox _examNoBox;
        private RadioButton rbExamMode, rbPracticeMode, rbWrongPracticeMode, rbErrorProneMode;
        private ComboBox cbRoundSize;
        private CheckBox cbCamera;
        private bool _cameraEnabled = true;
        private bool _practiceMode;
        private bool _wrongPracticeMode;
        private bool _errorProneMode;
        private ErrorProneProgress _errorProneProgress;
        private PracticeProgress _practiceProgress;
        private bool _practiceAnswered;
        private int _pendingOption = -1;
        private MonitorClient _monitorClient;
        private PictureBox pbMonitorPreview;
        private Panel monitorBox;
        private Panel monitorCard;
        private Label lbMonitorHint;
        private float _monitorAspect = 4f / 3f;
        private Label lbMonitorState, lbMonitorCount;
        private Panel pMonitorPause;
        private Label lbMonitorPauseReason, lbMonitorPauseDetail;
        private FlatBtn btnMonitorResume;
        private FlatBtn btnMonitorAbort;
        private bool _examPaused;
        private bool _resumingMonitor;
        private bool _awaitingFirstMonitorFrame;
        private bool _facePresent;
        private bool _identityAlertActive;
        private DateTime _faceMissingSince = DateTime.MinValue;
        private DateTime _lastMonitorEvent = DateTime.MinValue;
        private int _snapshotCount;
        private int _absenceCount;
        private int _identityWarningCount;
        private string _monitorRecordDir;
        private readonly List<EvidencePhotoEntry> _reportPhotos = new List<EvidencePhotoEntry>();
        private ExamAttemptRecord _currentAttempt;
        private DateTime _startedAt;
        // 单调时钟：改系统时间 / NTP 校时 / 休眠都不会改变已用时间。
        private readonly MonotonicClock _clock = new MonotonicClock();
        private FlatBtn btnExplain;
        private FlatBtn btnHomeQuestion;
        private bool _showExplanation;
        private string _lastLogLine;
        private DateTime _lastLogAt = DateTime.MinValue;
        private int _logSuppressedCount;
        private Label lbKeysHint;
        private EvidencePhotoStrip evidenceStrip;
        private Panel evidenceCard;
        private Label evidenceTitle;
        private Timer monitorWatchdog;
        private Label lbMonitorStat;
        private FlatBtn btnMonitorRecords;
        internal bool SkipCameraForAutomatedTests = false;

        // 须知
        private CheckBox cbAgree;
        private FlatBtn btnStart;

        // 考试
        private Item[] _paper;
        private int[] _answers;
        private bool[] _flags;
        private int _cur;
        private int _remain;
        private Timer timerClock;
        private Label lbClock, lbQType, lbQIdx, lbDone, lbNameTop, lbIdTop;
        private Label lbExamNoSide, lbExamModeSide, lbCandidateStatusSide;
        private Label lbExamRoomSeatSide, lbSubjectSide, lbVerifySide;
        private FaceBox candidateFaceBox;
        private Label lbExamModeTitle;
        
        private QuestionView qv;
        private FlatBtn btnPrev, btnNext, btnFlag, btnSubmitTop;
        private FlatBtn btnSheetPrev, btnSheetNext;
        private Label lbSheetPage;
        private AnswerSheet sheet;

        // 成绩
        private int _score, _jScore, _sScore;
        private List<int> _wrongIdx = new List<int>();
        private DateTime _submitTime;
        private int _usedSec;

        public MainForm(Bank bank)
        {
            _bank = bank;
            // 专项题库独立内嵌；无论从程序入口还是测试直接构造窗体都能加载。
            ErrorProneStore.Initialize(Assembly.GetExecutingAssembly());
            Text = "低压电工作业理论模拟考试系统（非官方练习版）";
            StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(1024, 680);
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            BackColor = C.Bg;
            Font = new Font("Microsoft YaHei UI", 10f);
            DoubleBuffered = true;
            _monitorClient = CreateMonitorClient();

            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                foreach (string n in asm.GetManifestResourceNames())
                    if (n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase))
                    {
                        using (Stream s = asm.GetManifestResourceStream(n)) Icon = new Icon(s);
                        break;
                    }
            }
            catch { }

            BuildEntry();
            BuildNotice();
            BuildExam();
            BuildResult();
            ShowPage("entry");
            StartPosition = FormStartPosition.Manual;
            Shown += (s, e) =>
            {
                // 用窗口实际所在显示器的工作区，避免多显示器 DPI/分辨率不同时错位。
                Screen screen = Screen.FromHandle(Handle);
                Bounds = screen.WorkingArea;
                WindowState = FormWindowState.Maximized;
            };
        }

        private MonitorClient CreateMonitorClient()
        {
            MonitorClient client = new MonitorClient();
            client.MessageReceived += OnMonitorMessage;
            client.ErrorLogged += OnMonitorErrorLogged;
            client.StatusChanged += OnMonitorStatusChanged;
            return client;
        }

        private void OnMonitorStatusChanged(string text)
        {
            if (string.IsNullOrEmpty(text) || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action<string>(delegate(string value)
                {
                    if (lbFaceState != null)
                        lbFaceState.Text = "人脸识别身份核验　" + value;
                    if (faceBar != null && faceBar.Value < 35) faceBar.Value = 15;
                }), text);
            }
            catch
            {
                // 窗口关闭过程中可能无法再投递消息。
            }
        }

        private void OnMonitorErrorLogged(string line)
        {
            if (string.IsNullOrEmpty(line) || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action<string>(delegate(string text)
                {
                    AppendMonitorLog("HELPER_STDERR\t" + text);
                }), line);
            }
            catch
            {
                // 窗口关闭过程中可能无法再投递消息。
            }
        }

        private void ShowPage(string which)
        {
            pEntry.Visible = which == "entry";
            pNotice.Visible = which == "notice";
            pExam.Visible = which == "exam";
            pResult.Visible = which == "result";
            if (which == "entry") pEntry.BringToFront();
            if (which == "notice") pNotice.BringToFront();
            if (which == "exam") pExam.BringToFront();
            if (which == "result") pResult.BringToFront();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _verifyGeneration++;
            if (pExam != null && pExam.Visible && e.CloseReason == CloseReason.UserClosing)
            {
                bool resumablePractice = _practiceMode && !_wrongPracticeMode;
                string exitMessage = _errorProneMode
                    ? "本轮易错精练尚未完成。已作答的题目与统计已保存到本机，\n" +
                      "下次打开程序可选择接着上轮继续做。\n\n确定退出吗？"
                    : (resumablePractice
                        ? "本轮普通刷题尚未完成。每道题的作答与进度已保存，\n" +
                          "下次打开程序可选择接着上轮继续做。\n\n确定退出吗？"
                        : "本场模拟考试尚未交卷，关闭后本次作答将丢失。\n\n确定退出吗？");
                DialogResult result = MessageBox.Show(
                    exitMessage,
                    _errorProneMode ? "退出易错精练"
                        : (resumablePractice ? "退出普通刷题" : "退出模拟考试"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (result != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                // 中途退出不产生考试记录，本场抓拍不应继续留在本机。
                AbandonExamOnExit();
            }

            if (!e.Cancel && timerClock != null)
            {
                timerClock.Stop();
                timerClock.Dispose();
                timerClock = null;
            }
            if (!e.Cancel && monitorWatchdog != null)
            {
                monitorWatchdog.Stop();
                monitorWatchdog.Dispose();
                monitorWatchdog = null;
            }
            if (!e.Cancel && pbMonitorPreview != null && pbMonitorPreview.Image != null)
            {
                Image image = pbMonitorPreview.Image;
                pbMonitorPreview.Image = null;
                image.Dispose();
            }
            if (!e.Cancel && _monitorClient != null)
            {
                _monitorClient.Dispose();
                _monitorClient = null;
            }
            base.OnFormClosing(e);
        }

        // 考生确认中途退出：释放摄像头、写入审计日志，并删除没有对应成绩记录的抓拍。
        private void AbandonExamOnExit()
        {
            if (_monitorClient != null && _monitorClient.IsReady)
            {
                try { _monitorClient.StopMonitoring(); }
                catch { }
            }
            AppendMonitorLog("ABORT\t考生中途退出，本场未交卷，抓拍已清理");
            if (SkipCameraForAutomatedTests || string.IsNullOrEmpty(_monitorRecordDir)) return;
            try
            {
                if (!Directory.Exists(_monitorRecordDir)) return;
                foreach (string photo in Directory.GetFiles(
                    _monitorRecordDir, "*.jpg", SearchOption.TopDirectoryOnly))
                    File.Delete(photo);
            }
            catch
            {
                // 清理失败不应阻断退出。
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            // WinForms 只把滚轮消息投递给焦点控件；题目视图不可获焦点时，
            // 由窗体统一转发，保证「鼠标滚轮看长题目」真的可用。
            if (pExam != null && pExam.Visible && !_examPaused && qv != null)
            {
                qv.ApplyWheel(e.Delta);
                return;
            }
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (pExam == null || !pExam.Visible || _examPaused || qv == null || qv.Item == null) return;
            if (e.Control || e.Alt) return;

            bool handled = true;
            if (e.KeyCode == Keys.M)
            {
                _flags[_cur] = !_flags[_cur];
                RenderQ();
            }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter)
            {
                // 「下一题」/「交　卷」按钮的键盘等价操作，包含最后一题的交卷。
                if (btnNext != null && btnNext.Visible && btnNext.Enabled)
                    btnNext.PerformClick();
                else
                    handled = false;
            }
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up)
            {
                // 与右侧题号导航一致，任何模式都可返回上一题。
                if (_cur > 0) Go(_cur - 1);
                else handled = false;
            }
            else
            {
                int option = -1;
                switch (e.KeyCode)
                {
                    case Keys.A: case Keys.D1: case Keys.NumPad1: option = 0; break;
                    case Keys.B: case Keys.D2: case Keys.NumPad2: option = 1; break;
                    case Keys.C: case Keys.D3: case Keys.NumPad3: option = 2; break;
                    case Keys.D: case Keys.D4: case Keys.NumPad4: option = 3; break;
                }

                if (option >= 0 && qv.Item.Options != null && option < qv.Item.Options.Length)
                    Choose(option);
                else
                    handled = false;
            }

            if (handled)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        /* ================= 1. 入场 ================= */
        private void BuildEntry()
        {
            pEntry = new Panel { Dock = DockStyle.Fill, BackColor = C.Navy };
            Controls.Add(pEntry);
            pEntry.Paint += (s, e) =>
            {
                using (LinearGradientBrush b = new LinearGradientBrush(pEntry.ClientRectangle,
                    Color.FromArgb(26, 78, 134), Color.FromArgb(8, 29, 51), 90f))
                    e.Graphics.FillRectangle(b, pEntry.ClientRectangle);
            };

            Panel card = new Panel { Width = 700, Height = 588, BackColor = Color.White };
            card.Location = new Point((Screen.PrimaryScreen.WorkingArea.Width - 700) / 2, 120);
            card.Anchor = AnchorStyles.None;
            pEntry.Controls.Add(card);
            pEntry.Resize += (s, e) =>
            {
                card.Left = (pEntry.Width - card.Width) / 2;
                card.Top = Math.Max(60, (pEntry.Height - card.Height) / 2 - 20);
            };

            // 标题条
            Panel hd = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = C.Navy };
            card.Controls.Add(hd);
            Label t1 = new Label
            {
                Text = "低压电工作业 · 理论模拟考试",
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(24, 14)
            };
            Label t2 = new Label
            {
                Text = "模拟练习版　|　非官方机考流程演示　|　成绩仅供自测",
                ForeColor = Color.FromArgb(185, 208, 232),
                Font = new Font("Microsoft YaHei UI", 9f),
                AutoSize = true,
                Location = new Point(26, 44)
            };
            hd.Controls.Add(t1); hd.Controls.Add(t2);
            LinkLabel entryDisclaimer = new LinkLabel
            {
                Name = "EntryDisclaimer",
                Text = "查看完整免责声明",
                AutoSize = true,
                Location = new Point(540, 44),
                LinkColor = Color.FromArgb(185, 208, 232),
                ActiveLinkColor = Color.White,
                VisitedLinkColor = Color.FromArgb(185, 208, 232),
                LinkBehavior = LinkBehavior.HoverUnderline,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            entryDisclaimer.LinkClicked += (s, e) => ShowDisclaimer();
            hd.Controls.Add(entryDisclaimer);

            int y = 96;
            // 入场页直接生成一套模拟身份，避免每次都手动输入。
            AddField(card, "姓名", 24, y, 300, out tbName,
                IdentityInfo.GenerateMockName(_rnd), "随机生成的模拟姓名");
            AddField(card, "身份证号", 356, y, 320, out tbId,
                IdentityInfo.GenerateMockId(_rnd), "随机生成的模拟身份证号");
            y += 68;
            _examNoBox = AddFieldRO(card, "模拟准考证号（系统自动生成）", 24, y, 300, _examNo);
            GenerateExamNo();
            AddFieldRO(card, "模拟考点", 356, y, 320, "模拟练习环境 · 第 03 模拟考场");

            // 人脸核验区
            Panel faceWrap = new Panel { Location = new Point(24, 236), Size = new Size(652, 130), BackColor = Color.FromArgb(247, 250, 253) };
            faceWrap.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Color.FromArgb(201, 214, 229)) { DashStyle = DashStyle.Dash })
                    e.Graphics.DrawRectangle(p, 0, 0, faceWrap.Width - 1, faceWrap.Height - 1);
            };
            card.Controls.Add(faceWrap);

            faceBox = new FaceBox { Location = new Point(16, 14), Size = new Size(102, 102) };
            faceWrap.Controls.Add(faceBox);

            lbFaceState = new Label
            {
                Text = "人脸识别身份核验　请正对摄像头并确保光线充足",
                Location = new Point(132, 16),
                Size = new Size(390, 22),
                Font = new Font("Microsoft YaHei UI", 10f),
                ForeColor = Color.FromArgb(52, 69, 87)
            };
            faceWrap.Controls.Add(lbFaceState);

            faceBar = new ProcessBar { Location = new Point(132, 46), Size = new Size(380, 8) };
            faceWrap.Controls.Add(faceBar);

            lbFaceHint = new Label
            {
                Text = "本地采集人脸，考试中随机抓拍并比对",
                Location = new Point(132, 62),
                Size = new Size(380, 40),
                Font = new Font("Microsoft YaHei UI", 9f),
                ForeColor = C.Muted
            };
            faceWrap.Controls.Add(lbFaceHint);

            btnFace = new FlatBtn
            {
                Text = "开始核验",
                Location = new Point(528, 44),
                Size = new Size(108, 38),
                Outline = true,
                Radius = 6
            };
            btnFace.Click += (s, e) => RunVerify();
            faceWrap.Controls.Add(btnFace);

            Panel settingsPanel = new Panel
            {
                Location = new Point(24, 378),
                Size = new Size(652, 130),
                BackColor = Color.FromArgb(247, 250, 253)
            };
            settingsPanel.Paint += (s, e) =>
            {
                using (Pen border = new Pen(Color.FromArgb(214, 225, 237)))
                    e.Graphics.DrawRectangle(border, 0, 0, settingsPanel.Width - 1, settingsPanel.Height - 1);
            };
            settingsPanel.Controls.Add(new Label
            {
                Text = "练习设置",
                Location = new Point(14, 10),
                AutoSize = true,
                ForeColor = C.Navy,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold)
            });
            rbExamMode = new RadioButton
            {
                Text = "考试模式",
                Location = new Point(14, 32),
                Size = new Size(100, 24),
                AutoSize = false,
                Checked = true,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            rbPracticeMode = new RadioButton
            {
                Text = "刷题模式",
                Location = new Point(118, 32),
                Size = new Size(100, 24),
                AutoSize = false,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            rbWrongPracticeMode = new RadioButton
            {
                Text = "我的错题",
                Location = new Point(222, 32),
                Size = new Size(104, 24),
                AutoSize = false,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            rbErrorProneMode = new RadioButton
            {
                Name = "ErrorProneMode",
                Text = "易错题精练",
                Location = new Point(330, 32),
                Size = new Size(116, 24),
                AutoSize = false,
                Enabled = ErrorProneStore.IsAvailable,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            cbCamera = new CheckBox
            {
                Text = "启用摄像头监控",
                Location = new Point(452, 32),
                Size = new Size(190, 24),
                AutoSize = false,
                Checked = true,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            Label modeHint = new Label
            {
                Name = "ModeHint",
                Text = "考试：90 分钟 · 无即时判题 · 可点题号切题 · 交卷后出成绩　刷题：即时反馈 · 不计时\r\n" +
                       "我的错题：只练历史答错题　易错精练：500 题专项库 · 越错越练 · 可断点续刷",
                Location = new Point(14, 56),
                Size = new Size(630, 42),
                ForeColor = C.Muted,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            Label roundLabel = new Label
            {
                Text = "本轮题数",
                Location = new Point(14, 100),
                Size = new Size(72, 22),
                ForeColor = C.Muted,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            cbRoundSize = new ComboBox
            {
                Name = "RoundSize",
                Location = new Point(88, 97),
                Size = new Size(106, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                Enabled = false,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            cbRoundSize.Items.Add("剩余全部题（最多 500）");
            cbRoundSize.SelectedIndex = 0;
            Label roundHint = new Label
            {
                Text = "普通刷题按归一化题干去重后覆盖 1215 题；易错精练覆盖 500 题；答对后不再抽到",
                Location = new Point(206, 100),
                Size = new Size(430, 22),
                ForeColor = C.Muted,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            settingsPanel.Controls.Add(rbExamMode);
            settingsPanel.Controls.Add(rbPracticeMode);
            settingsPanel.Controls.Add(rbWrongPracticeMode);
            settingsPanel.Controls.Add(rbErrorProneMode);
            settingsPanel.Controls.Add(cbCamera);
            settingsPanel.Controls.Add(modeHint);
            settingsPanel.Controls.Add(roundLabel);
            settingsPanel.Controls.Add(cbRoundSize);
            settingsPanel.Controls.Add(roundHint);
            card.Controls.Add(settingsPanel);
            rbExamMode.CheckedChanged += (s, e) => UpdateEntryModeUi();
            rbPracticeMode.CheckedChanged += (s, e) => UpdateEntryModeUi();
            rbWrongPracticeMode.CheckedChanged += (s, e) => UpdateEntryModeUi();
            rbErrorProneMode.CheckedChanged += (s, e) => UpdateEntryModeUi();
            cbCamera.CheckedChanged += (s, e) => SetCameraMonitoringEnabled(cbCamera.Checked);

            FlatBtn btnHistory = new FlatBtn
            {
                Text = "考试记录 / 错题本",
                Location = new Point(24, 522),
                Size = new Size(210, 44),
                Outline = true
            };
            btnHistory.Click += (s, e) =>
            {
                using (HistoryForm history = new HistoryForm())
                    history.ShowDialog(this);
            };
            card.Controls.Add(btnHistory);

            FlatBtn btnResetPractice = new FlatBtn
            {
                Name = "ResetPractice",
                Text = "重置练习进度",
                Location = new Point(250, 522),
                Size = new Size(150, 44),
                Outline = true
            };
            btnResetPractice.Click += (s, e) =>
            {
                DialogResult confirm = MessageBox.Show(
                    "将清除普通刷题和易错精练的已作答/断点进度，让全部题目重新进入练习范围。\n\n" +
                    "考试记录和错题本不会被删除。确定重置吗？",
                    "重置练习进度",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes) return;
                try
                {
                    PracticeProgressStore.Reset();
                    ErrorProneProgressStore.Reset();
                    _practiceProgress = null;
                    _errorProneProgress = null;
                    MessageBox.Show("练习进度已重置。", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("重置失败：\n" + ex.Message, Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            card.Controls.Add(btnResetPractice);

            btnEnter = new FlatBtn
            {
                Text = "核验通过，进入考场",
                Location = new Point(424, 522),
                Size = new Size(252, 44),
                Enabled = false
            };
            btnEnter.Click += (s, e) =>
            {
                _wrongPracticeMode = rbWrongPracticeMode.Checked;
                _errorProneMode = rbErrorProneMode != null && rbErrorProneMode.Checked;
                _practiceMode = rbPracticeMode.Checked || _wrongPracticeMode || _errorProneMode;
                // 刷题 / 错题练习 / 易错精练不需要人脸核验，也不强制填写姓名与证件号；
                // 考试模式无论摄像头开关都要校验姓名与证件号。
                if (!ValidateIdentityInput(!_practiceMode)) return;
                if (_cameraEnabled && !_practiceMode && !faceOK) return;
                if (_practiceMode) StartExam();
                else ShowPage("notice");
            };
            card.Controls.Add(btnEnter);
            UpdateEntryModeUi();
        }

        private void UpdateEntryModeUi()
        {
            if (btnEnter == null || rbPracticeMode == null || rbWrongPracticeMode == null) return;
            _wrongPracticeMode = rbWrongPracticeMode.Checked;
            _errorProneMode = rbErrorProneMode != null && rbErrorProneMode.Checked;
            _practiceMode = rbPracticeMode.Checked || _wrongPracticeMode || _errorProneMode;
            if (cbRoundSize != null) cbRoundSize.Enabled = _errorProneMode;
            if (rbErrorProneMode != null) rbErrorProneMode.Enabled = ErrorProneStore.IsAvailable;
            if (_practiceMode)
                btnEnter.Text = _errorProneMode ? "开始易错精练（无需核验）"
                    : (_wrongPracticeMode ? "开始我的错题" : "开始刷题（无需核验）");
            else
                btnEnter.Text = _cameraEnabled ? "核验通过，进入考场" : "不启用摄像头，进入考场";
            btnEnter.Enabled = _practiceMode || !_cameraEnabled || faceOK;
            if (btnFace != null)
            {
                btnFace.Enabled = _cameraEnabled && !_practiceMode;
                btnFace.Text = _practiceMode ? "刷题无需核验"
                    : (!_cameraEnabled ? "摄像头已关闭" : (faceOK ? "重新核验" : "开始核验"));
            }
            if (_practiceMode && lbFaceHint != null)
                lbFaceHint.Text = "刷题 / 错题 / 易错精练均不启用人脸核验，也不抓拍人脸；可直接开始。";
        }

        private void SetCameraMonitoringEnabled(bool enabled)
        {
            _verifyGeneration++;
            _cameraEnabled = enabled;
            faceOK = false;
            btnFace.Enabled = enabled;
            btnEnter.Enabled = !enabled;
            faceBar.Value = 0;
            if (enabled)
            {
                faceBox.State = FaceBox.FaceState.Idle;
                faceBox.Preview = null;
                lbFaceState.Text = "人脸识别身份核验　请正对摄像头并确保光线充足";
                lbFaceState.ForeColor = Color.FromArgb(52, 69, 87);
                lbFaceHint.Text = "本地采集入场人脸，考试中将随机抓拍并进行一致性比对";
                btnFace.Text = "开始核验";
            }
            else
            {
                faceBox.State = FaceBox.FaceState.Idle;
                faceBox.Preview = null;
                lbFaceState.Text = "摄像头监控已关闭";
                lbFaceState.ForeColor = C.Muted;
                lbFaceHint.Text = "不启用摄像头核验；仍需填写姓名与有效身份证号，成绩单会记录未启用监控。";
                btnFace.Text = "摄像头已关闭";
                if (_monitorClient != null)
                {
                    _monitorClient.Dispose();
                    _monitorClient = CreateMonitorClient();
                }
            }
            UpdateEntryModeUi();
        }

        private string GenNo()
        {
            // 秒级时间戳 + 6 位随机数，避免旧版「日期 + 4 位随机数」一天内碰撞。
            return "D" + DateTime.Now.ToString("yyyyMMddHHmmss") + "-" +
                   _rnd.Next(100000, 999999);
        }

        // 重新生成准考证号，并同步刷新入场页上显示的值，保证多次练习互不相同。
        private void GenerateExamNo()
        {
            _examNo = GenNo();
            if (_examNoBox != null) _examNoBox.Text = _examNo;
        }

        // 入场身份信息校验：考试模式必填；刷题 / 错题练习完全不强制，
        // 这样没有摄像头或只想随手刷两题的用户不会被挡在入场页。
        private bool ValidateIdentityInput(bool requireFullIdentity = true)
        {
            if (!requireFullIdentity) return true;
            string name = tbName.Text.Trim(), id = tbId.Text.Trim();
            if (!IdentityInfo.IsValidName(name))
            {
                MessageBox.Show("请先填写姓名。", Text);
                return false;
            }
            if (!IdentityInfo.IsValidId(id))
            {
                MessageBox.Show("身份证号格式有误，应为 18 位（末位可为 X）。", Text);
                return false;
            }
            return true;
        }

        private string DisplayCandidateName()
        {
            string name = tbName == null ? "" : tbName.Text.Trim();
            return name.Length == 0 ? "练习者" : name;
        }

        // 任意长度的输入都不得把证件号原文写入成绩记录或成绩单。
        private string MaskId(string id)
        {
            return IdentityInfo.MaskId(id);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr handle, int message,
            IntPtr wParam, string lParam);

        private static void SetCueBanner(TextBox box, string text)
        {
            try { SendMessage(box.Handle, 0x1501, (IntPtr)1, text); }
            catch { }
        }

        private void AddField(Control parent, string label, int x, int y, int w,
            out TextBox box, string val, string cue = null)
        {
            Label lb = new Label { Text = label, Location = new Point(x, y), AutoSize = true, ForeColor = C.Muted, Font = new Font("Microsoft YaHei UI", 9f) };
            parent.Controls.Add(lb);
            box = new TextBox
            {
                Location = new Point(x, y + 22),
                Width = w,
                Height = 30,
                Text = val,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 10.5f)
            };
            parent.Controls.Add(box);
            if (!string.IsNullOrEmpty(cue)) SetCueBanner(box, cue);
        }

        private TextBox AddFieldRO(Control parent, string label, int x, int y, int w, string val)
        {
            Label lb = new Label { Text = label, Location = new Point(x, y), AutoSize = true, ForeColor = C.Muted, Font = new Font("Microsoft YaHei UI", 8.5f) };
            parent.Controls.Add(lb);
            TextBox box = new TextBox
            {
                Location = new Point(x, y + 22),
                Width = w,
                Text = val,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.FromArgb(250, 252, 254),
                Font = new Font("Microsoft YaHei UI", 10.5f)
            };
            parent.Controls.Add(box);
            return box;
        }

        private async void RunVerify()
        {
            if (_practiceMode) return;
            if (!ValidateIdentityInput(true)) return;
            int generation = ++_verifyGeneration;
            MonitorClient client = _monitorClient;
            if (client == null) client = _monitorClient = CreateMonitorClient();
            faceOK = false;
            btnEnter.Enabled = false;
            btnFace.Enabled = false;
            faceBox.State = FaceBox.FaceState.Scanning;
            faceBar.Value = 10;
            lbFaceState.ForeColor = Color.FromArgb(52, 69, 87);
            lbFaceState.Text = "人脸识别身份核验　正在准备本地监控组件…";
            lbFaceHint.Text = "首次运行需解压内置组件，可能要等待数十秒；画面仅在本机处理。";
            try
            {
                await client.StartAsync();
                if (!IsCurrentVerification(generation, client)) return;
                faceBar.Value = 35;
                lbFaceState.Text = "人脸识别身份核验　正在采集入场人脸…";

                MonitorEvent entry = await client.CaptureEntryAsync();
                if (!IsCurrentVerification(generation, client)) return;
                Bitmap preview = DecodeMonitorThumb(entry.Thumb);
                if (preview != null) faceBox.Preview = preview;
                if (entry.FaceCount <= 0)
                {
                    if (entry.HasBrightness && entry.Brightness < 32)
                        throw new InvalidOperationException(
                            "摄像头已启用，但当前画面过暗。请打开环境灯后正对摄像头重新核验。");
                    throw new InvalidOperationException("未检测到人脸。请正对摄像头，并确保光线充足。");
                }
                if (entry.FaceCount > 1)
                    throw new InvalidOperationException("画面中检测到多张人脸，请确保画面内只有考生本人。");
                if (entry.FaceArea < 0.025)
                    throw new InvalidOperationException("人脸距离摄像头过远，请靠近一些后重新核验。");

                faceBox.State = FaceBox.FaceState.Passed;
                faceBar.Value = 100;
                lbFaceState.Text = "核验通过　已建立本场考试的人脸比对基准";
                lbFaceState.ForeColor = C.Ok;
                lbFaceHint.Text = "核验时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                                  "　考试中将不定时抓拍并与本次人脸比对";
                faceOK = true;
                btnEnter.Enabled = true;
                btnFace.Text = "重新核验";
                // Keep the reference feature in the helper, but release the
                // physical camera while the candidate reads the notice page.
                client.SuspendCamera();
            }
            catch (Exception ex)
            {
                if (!IsCurrentVerification(generation, client)) return;
                faceBox.State = FaceBox.FaceState.Idle;
                faceBar.Value = 0;
                lbFaceState.Text = "人脸识别身份核验　未通过";
                lbFaceState.ForeColor = C.Bad;
                lbFaceHint.Text = ex.Message;
                MessageBox.Show(ex.Message, "身份核验失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                // A failed verification may leave the driver with a black or
                // frozen capture handle. Recreate the helper for every retry.
                if (object.ReferenceEquals(_monitorClient, client))
                {
                    _monitorClient.Dispose();
                    _monitorClient = CreateMonitorClient();
                }
            }
            finally
            {
                if (generation == _verifyGeneration && btnFace != null)
                    btnFace.Enabled = _cameraEnabled && !_practiceMode;
            }
        }

        private bool IsCurrentVerification(int generation, MonitorClient client)
        {
            return generation == _verifyGeneration &&
                   !IsDisposed && !Disposing &&
                   object.ReferenceEquals(_monitorClient, client);
        }

        private Bitmap DecodeMonitorThumb(string base64)
        {
            if (string.IsNullOrEmpty(base64)) return null;
            try
            {
                using (MemoryStream stream = new MemoryStream(Convert.FromBase64String(base64)))
                using (Image source = Image.FromStream(stream))
                    return new Bitmap(source);
            }
            catch
            {
                return null;
            }
        }

        /* ================= 2. 须知 ================= */
        private void ShowDisclaimer()
        {
            string fallback =
                "本项目是非官方本地模拟练习工具，不构成真实考试、认证、监考、\n" +
                "防作弊、身份核验或专业意见。题库、解析和软件均可能存在错误。\n" +
                "人脸与抓拍数据保存在本机，请取得被拍摄者同意并自行设置保存期限。\n" +
                "完整免责声明请查看项目根目录的 DISCLAIMER.md。";
            using (Form dialog = new Form
            {
                Text = "完整免责声明、使用条款与风险提示",
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(900, 700),
                MinimumSize = new Size(720, 520),
                AutoScaleMode = AutoScaleMode.None,
                BackColor = C.Bg,
                Font = new Font("Microsoft YaHei UI", 9f)
            })
            using (Panel footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 62,
                BackColor = Color.White
            })
            using (RichTextBox text = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                WordWrap = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                ForeColor = C.Text,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = false,
                Text = EmbeddedDocumentStore.Load("DISCLAIMER.md", fallback)
            })
            using (FlatBtn close = new FlatBtn
            {
                Text = "我已阅读",
                Size = new Size(130, 40),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(dialog.ClientSize.Width - 150, 11)
            })
            {
                close.Click += (s, e) => dialog.Close();
                footer.Controls.Add(close);
                dialog.Controls.Add(text);
                dialog.Controls.Add(footer);
                dialog.AcceptButton = close;
                dialog.CancelButton = close;
                text.SelectionStart = 0;
                text.ScrollToCaret();
                dialog.ShowDialog(this);
            }
        }

        private void BuildNotice()
        {
            pNotice = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = C.Navy,
                Visible = false,
                // 卡片是固定像素布局，工作区高度不足时允许滚动到底部按钮，
                // 避免低分辨率 / 大任务栏把「开始答题」按钮截掉。
                AutoScroll = true
            };
            Controls.Add(pNotice);
            pNotice.Paint += (s, e) =>
            {
                using (LinearGradientBrush b = new LinearGradientBrush(pNotice.ClientRectangle,
                    Color.FromArgb(26, 78, 134), Color.FromArgb(8, 29, 51), 90f))
                    e.Graphics.FillRectangle(b, pNotice.ClientRectangle);
            };

            Panel card = new Panel { Width = 720, Height = 610, BackColor = Color.White };
            pNotice.Controls.Add(card);
            pNotice.Resize += (s, e) =>
            {
                card.Left = Math.Max(8, (pNotice.ClientSize.Width - card.Width) / 2);
                card.Top = Math.Max(8, (pNotice.ClientSize.Height - card.Height) / 2 - 20);
                pNotice.AutoScrollMinSize = new Size(
                    card.Width + 24, card.Top + card.Height + 24);
            };

            Panel hd = new Panel { Dock = DockStyle.Top, Height = 70, BackColor = C.Navy };
            card.Controls.Add(hd);
            hd.Controls.Add(new Label
            {
                Text = "模拟考场规则与考生须知",
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(24, 12)
            });
            hd.Controls.Add(new Label
            {
                Text = "非官方模拟练习版　本页仅用于演示考试流程",
                ForeColor = Color.FromArgb(185, 208, 232),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                AutoSize = true,
                Location = new Point(26, 42)
            });

            string[] rules =
            {
                "本系统为非官方理论模拟练习，题型为判断题 70 题、单项选择题 30 题，每题 1 分，满分 100 分；80 分及以上显示为模拟合格。",
                "模拟考试时间 90 分钟，系统自动计时；时间结束将自动交卷，请合理安排答题时间。",
                "考试模式用摄像头采集入场人脸并随机抓拍；刷题、错题练习、易错题精练都不抓拍。图像仅存本机私有目录，不上传云端。",
                "人脸离开画面约 15 秒或摄像头连接中断约 7 秒，考试会暂停计时；完成复检后方可继续。",
                "本模拟器没有官方认证和真实监考权限，请勿用于替考、伪造证明或其他违规用途。",
                "考试模式点击选项一次即记录，不显示对错和解析，交卷前可反复改选；刷题等练习模式仍需第二次点击同一项确认。",
                "考试过程中不显示分数，只有主动交卷或考试时间结束时才显示成绩与错题解析。",
                "键盘：A–D / 1–4 作答，M 标记，←/→ 切换题目；刷题模式可点「看解析」。滚轮可看长题。",
                "交卷前请确认所有题目均已作答，交卷后本场考试结束，不得再次进入答题。",
                "成绩仅供练习自测；「返回首页」可重选模式，考试模式点「再练一套」需重新确认身份与人脸核验。"
            };

            TextBox rt = new TextBox
            {
                Name = "NoticeRules",
                Location = new Point(26, 88),
                Size = new Size(668, 380),
                BorderStyle = BorderStyle.None,
                ReadOnly = true,
                Multiline = true,
                WordWrap = true,
                BackColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Color.FromArgb(44, 60, 78),
                ScrollBars = ScrollBars.Vertical
            };
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < rules.Length; i++) sb.AppendLine((i + 1) + ". " + rules[i]);
            rt.Text = sb.ToString();
            rt.Select(0, 0);
            card.Controls.Add(rt);

            Panel agree = new Panel { Location = new Point(26, 480), Size = new Size(668, 46), BackColor = Color.FromArgb(244, 248, 253) };
            card.Controls.Add(agree);
            cbAgree = new CheckBox
            {
                Name = "AgreeDisclaimer",
                Text = "  本人已阅读完整免责声明和上述规则，承诺合法、独立完成练习。",
                Location = new Point(8, 12),
                Size = new Size(480, 24),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = Color.FromArgb(44, 60, 78)
            };
            cbAgree.CheckedChanged += (s, e) => btnStart.Enabled = cbAgree.Checked;
            agree.Controls.Add(cbAgree);
            LinkLabel noticeDisclaimer = new LinkLabel
            {
                Name = "NoticeDisclaimer",
                Text = "查看完整免责声明",
                AutoSize = true,
                Location = new Point(500, 14),
                LinkColor = C.Blue,
                ActiveLinkColor = C.Navy,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            noticeDisclaimer.LinkClicked += (s, e) => ShowDisclaimer();
            agree.Controls.Add(noticeDisclaimer);

            btnStart = new FlatBtn
            {
                Text = "开始答题",
                Location = new Point(484, 550),
                Size = new Size(210, 44),
                Enabled = false
            };
            btnStart.Click += (s, e) => StartExam();
            card.Controls.Add(btnStart);

            FlatBtn back = new FlatBtn
            {
                Text = "返回",
                Location = new Point(392, 550),
                Size = new Size(80, 44),
                Outline = true
            };
            back.Click += (s, e) => ShowPage("entry");
            card.Controls.Add(back);
        }

        /* ================= 3. 考试 ================= */
        private void BuildExam()
        {
            pExam = new Panel { Dock = DockStyle.Fill, BackColor = C.Bg, Visible = false };
            Controls.Add(pExam);

            // ---- 顶栏（纯色，避免布局漂移）----
            Panel top = new Panel { Name = "ExamTop", Dock = DockStyle.None, Height = 56, BackColor = C.Navy };
            pExam.Controls.Add(top);

            Panel topRight = new Panel
            {
                Name = "ExamTopRight",
                Size = new Size(246, 56),
                BackColor = C.Navy,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            top.Controls.Add(topRight);
            topRight.Controls.Add(new Label
            {
                Text = "剩余时间",
                Location = new Point(5, 19),
                Size = new Size(62, 22),
                ForeColor = Color.FromArgb(174, 201, 227),
                BackColor = C.Navy,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            });
            btnSubmitTop = new FlatBtn
            {
                Text = "交　卷",
                Size = new Size(82, 34),
                Location = new Point(158, 11),
                Fill = Color.FromArgb(58, 117, 177),
                Radius = 5
            };
            btnSubmitTop.Click += (s, e) => ConfirmSubmit();
            topRight.Controls.Add(btnSubmitTop);
            lbClock = new Label
            {
                Text = "90:00",
                Location = new Point(64, 10),
                Size = new Size(88, 36),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.White,
                BackColor = C.Navy,
                Font = new Font("Consolas", 15f, FontStyle.Bold)
            };
            topRight.Controls.Add(lbClock);

            lbExamModeTitle = new Label
            {
                Text = "低压电工作业 · 理论模拟考试（非官方）",
                ForeColor = Color.White,
                BackColor = C.Navy,
                Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(18, 15),
                Size = new Size(650, 28)
            };
            top.Controls.Add(lbExamModeTitle);

            // ---- 左栏：考生信息 + 实时监控 ----
            Panel leftHost = new Panel
            {
                Name = "ExamLeftPanel",
                BackColor = C.Bg,
                Dock = DockStyle.None
            };
            pExam.Controls.Add(leftHost);

            Panel candidateCard = new Panel
            {
                Name = "CandidateInfoCard",
                BackColor = Color.White
            };
            candidateCard.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C.Line))
                    e.Graphics.DrawRectangle(pen, 0, 0,
                        candidateCard.Width - 1, candidateCard.Height - 1);
            };
            leftHost.Controls.Add(candidateCard);

            Panel candidateHeader = new Panel
            {
                BackColor = C.Navy,
                Location = new Point(1, 1),
                Size = new Size(278, 42),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            candidateCard.Controls.Add(candidateHeader);
            candidateHeader.Controls.Add(new Label
            {
                Text = "考生信息",
                Location = new Point(14, 10),
                Size = new Size(100, 24),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold)
            });
            lbCandidateStatusSide = new Label
            {
                Text = "准备中",
                Location = new Point(184, 12),
                Size = new Size(82, 22),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(165, 226, 188),
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold)
            };
            candidateHeader.Controls.Add(lbCandidateStatusSide);

            candidateFaceBox = new FaceBox
            {
                Name = "CandidateFacePhoto",
                Location = new Point(16, 54),
                Size = new Size(84, 106),
                State = FaceBox.FaceState.Idle
            };
            candidateCard.Controls.Add(candidateFaceBox);

            lbNameTop = new Label
            {
                Text = "姓名：—",
                Location = new Point(112, 55),
                Size = new Size(180, 24),
                ForeColor = C.Text,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                AutoEllipsis = true
            };
            lbIdTop = new Label
            {
                Text = "证件号：—",
                Location = new Point(112, 83),
                Size = new Size(180, 24),
                ForeColor = C.Text,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                AutoEllipsis = true
            };
            lbExamNoSide = new Label
            {
                Text = "准考证号：—",
                Location = new Point(112, 111),
                Size = new Size(180, 24),
                ForeColor = C.Text,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                AutoEllipsis = true
            };
            lbExamModeSide = new Label
            {
                Text = "考试模式：理论模拟考试",
                Location = new Point(112, 139),
                Size = new Size(180, 24),
                ForeColor = C.Muted,
                Font = new Font("Microsoft YaHei UI", 8.2f),
                AutoEllipsis = true
            };
            lbExamRoomSeatSide = new Label
            {
                Name = "ExamRoomSeatInfo",
                Text = "考场：03 模拟考场　座位号：01",
                Location = new Point(16, 169),
                Size = new Size(276, 22),
                ForeColor = C.Text,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                AutoEllipsis = true
            };
            lbSubjectSide = new Label
            {
                Name = "SubjectInfo",
                Text = "考试科目：低压电工作业",
                Location = new Point(16, 194),
                Size = new Size(276, 22),
                ForeColor = C.Text,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                AutoEllipsis = true
            };
            lbVerifySide = new Label
            {
                Name = "VerifyInfo",
                Text = "人脸核验：未核验",
                Location = new Point(16, 219),
                Size = new Size(276, 22),
                ForeColor = C.Muted,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                AutoEllipsis = true
            };
            candidateCard.Controls.Add(lbNameTop);
            candidateCard.Controls.Add(lbIdTop);
            candidateCard.Controls.Add(lbExamNoSide);
            candidateCard.Controls.Add(lbExamModeSide);
            candidateCard.Controls.Add(lbExamRoomSeatSide);
            candidateCard.Controls.Add(lbSubjectSide);
            candidateCard.Controls.Add(lbVerifySide);

            btnHomeQuestion = new FlatBtn
            {
                Name = "HomeFromQuestion",
                Text = "返回主界面",
                Size = new Size(248, 42),
                Outline = true
            };
            btnHomeQuestion.Click += (s, e) => ReturnHomeFromQuestion();
            candidateCard.Controls.Add(btnHomeQuestion);
            candidateCard.Resize += (s, e) =>
            {
                candidateHeader.Width = Math.Max(1, candidateCard.Width - 2);
                lbCandidateStatusSide.Left = Math.Max(104, candidateHeader.Width - 96);
                lbNameTop.Width = Math.Max(80, candidateCard.Width - 128);
                lbIdTop.Width = Math.Max(80, candidateCard.Width - 128);
                lbExamNoSide.Width = Math.Max(80, candidateCard.Width - 128);
                lbExamModeSide.Width = Math.Max(80, candidateCard.Width - 128);
                lbExamRoomSeatSide.Width = Math.Max(80, candidateCard.Width - 32);
                lbSubjectSide.Width = Math.Max(80, candidateCard.Width - 32);
                lbVerifySide.Width = Math.Max(80, candidateCard.Width - 32);
                btnHomeQuestion.Bounds = new Rectangle(16, candidateCard.Height - 52,
                    Math.Max(80, candidateCard.Width - 32), 42);
            };

            monitorCard = new Panel
            {
                Name = "LiveMonitorCard",
                BackColor = Color.White
            };
            monitorCard.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C.Line))
                    e.Graphics.DrawRectangle(pen, 0, 0,
                        monitorCard.Width - 1, monitorCard.Height - 1);
            };
            leftHost.Controls.Add(monitorCard);

            Panel monitorHeader = new Panel
            {
                BackColor = C.Navy,
                Location = new Point(1, 1),
                Size = new Size(278, 46),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            monitorCard.Controls.Add(monitorHeader);
            monitorHeader.Controls.Add(new Label
            {
                Text = "实时监控",
                Location = new Point(14, 11),
                Size = new Size(94, 24),
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold)
            });
            lbMonitorState = new Label
            {
                Text = "监测准备中",
                Location = new Point(108, 12),
                Size = new Size(150, 22),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(185, 208, 232),
                Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold)
            };
            monitorHeader.Controls.Add(lbMonitorState);
            lbMonitorCount = new Label
            {
                Text = "抓拍 0",
                Location = new Point(202, 31),
                Size = new Size(56, 16),
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = Color.FromArgb(150, 181, 211),
                Font = new Font("Microsoft YaHei UI", 7.2f)
            };
            monitorHeader.Controls.Add(lbMonitorCount);

            monitorBox = new Panel
            {
                BackColor = Color.FromArgb(20, 48, 74)
            };
            monitorBox.Paint += (s, e) =>
            {
                using (Pen border = new Pen(Color.FromArgb(58, 91, 124)))
                    e.Graphics.DrawRectangle(border, 0, 0,
                        monitorBox.Width - 1, monitorBox.Height - 1);
            };
            pbMonitorPreview = new CoverPictureBox
            {
                Location = new Point(4, 4),
                BackColor = Color.Black
            };
            monitorBox.Controls.Add(pbMonitorPreview);
            monitorCard.Controls.Add(monitorBox);
            monitorBox.Resize += (s, e) =>
                pbMonitorPreview.Bounds = new Rectangle(4, 4,
                    Math.Max(1, monitorBox.Width - 8),
                    Math.Max(1, monitorBox.Height - 8));
            lbMonitorHint = new Label
            {
                Name = "MonitorHint",
                Text = "实时监控并随机抓拍。\r\n请保持人脸完整，勿遮挡或离座。",
                Location = new Point(14, 280),
                Size = new Size(248, 44),
                ForeColor = Color.FromArgb(78, 96, 116),
                Font = new Font("Microsoft YaHei UI", 7.8f),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = false
            };
            monitorCard.Controls.Add(lbMonitorHint);
            monitorCard.Resize += (s, e) =>
            {
                monitorHeader.Width = Math.Max(1, monitorCard.Width - 2);
                LayoutMonitorPreview();
            };

            // ---- 右侧答题卡 ----
            Panel sheetHost = new Panel { Name = "AnswerSheetHost", Dock = DockStyle.None, BackColor = Color.White };
            pExam.Controls.Add(sheetHost);
            sheetHost.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(C.Line)) e.Graphics.DrawLine(pen, 0, 0, 0, sheetHost.Height);
            };

            Panel answerHeader = new Panel
            {
                Name = "AnswerSheetHeader",
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = Color.White
            };
            answerHeader.Controls.Add(new Label
            {
                Text = "考题顺序",
                Location = new Point(14, 11),
                Size = new Size(120, 26),
                ForeColor = C.Navy,
                Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold)
            });
            btnSheetPrev = new FlatBtn
            {
                Name = "AnswerSheetPrev",
                Text = "‹",
                Size = new Size(30, 28),
                Radius = 5,
                Outline = true,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold)
            };
            btnSheetNext = new FlatBtn
            {
                Name = "AnswerSheetNext",
                Text = "›",
                Size = new Size(30, 28),
                Radius = 5,
                Outline = true,
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold)
            };
            lbSheetPage = new Label
            {
                Name = "AnswerSheetPage",
                Text = "1 / 1",
                Size = new Size(46, 24),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = C.Muted,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            btnSheetPrev.Click += (s, e) => SetAnswerSheetPage(sheet.PageIndex - 1);
            btnSheetNext.Click += (s, e) => SetAnswerSheetPage(sheet.PageIndex + 1);
            answerHeader.Controls.Add(btnSheetPrev);
            answerHeader.Controls.Add(btnSheetNext);
            answerHeader.Controls.Add(lbSheetPage);
            answerHeader.Resize += (s, e) =>
            {
                btnSheetNext.Location = new Point(Math.Max(10, answerHeader.Width - 38), 10);
                lbSheetPage.Location = new Point(Math.Max(10, btnSheetNext.Left - 50), 12);
                btnSheetPrev.Location = new Point(Math.Max(10, lbSheetPage.Left - 34), 10);
            };
            sheetHost.Controls.Add(answerHeader);

            Panel legend = new Panel
            {
                Name = "AnswerSheetLegend",
                Dock = DockStyle.Bottom,
                Height = 36,
                BackColor = Color.White
            };
            legend.Paint += (s, e) => DrawLegend(e.Graphics);
            sheetHost.Controls.Add(legend);

            sheet = new AnswerSheet { Dock = DockStyle.Fill };
            sheet.Jump += (s, idx) => Go(idx);
            sheet.PageChanged += (s, e) => UpdateAnswerSheetPager();
            sheetHost.Controls.Add(sheet);
            sheet.BringToFront();

            // ---- 题目区 ----
            Panel qWrap = new Panel
            {
                Name = "QuestionWrap",
                Dock = DockStyle.None,
                Padding = new Padding(14, 12, 14, 12)
            };
            pExam.Controls.Add(qWrap);

            Panel qcard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            qcard.Paint += (s, e) => { using (Pen p = new Pen(C.Line)) e.Graphics.DrawRectangle(p, 0, 0, qcard.Width - 1, qcard.Height - 1); };
            qWrap.Controls.Add(qcard);

            Panel qfoot = new Panel { Dock = DockStyle.Bottom, Height = 84, BackColor = Color.FromArgb(250, 252, 255) };
            qcard.Controls.Add(qfoot);
            btnPrev = new FlatBtn { Text = "上一题", Size = new Size(128, 46), Outline = true };
            btnPrev.Click += (s, e) => Go(_cur - 1);
            btnFlag = new FlatBtn { Text = "标记", Size = new Size(112, 44), Outline = true };
            btnFlag.Click += (s, e) => { _flags[_cur] = !_flags[_cur]; RenderQ(); };
            btnExplain = new FlatBtn
            {
                Name = "ExplainButton",
                Text = "看解析",
                Size = new Size(128, 46),
                Outline = true,
                Visible = false
            };
            btnExplain.Click += (s, e) =>
            {
                _showExplanation = !_showExplanation;
                btnExplain.Text = _showExplanation ? "收起解析" : "看解析";
                LayoutQuestionFooter();
                if (qv != null)
                {
                    qv.ExplanationVisible = _showExplanation || _answers[_cur] >= 0;
                    qv.ResetScroll();
                    qv.Refresh2();
                }
            };
            lbDone = new Label { Text = "已答 0 / 100", ForeColor = C.Muted, BackColor = Color.FromArgb(250, 252, 255), Font = new Font("Microsoft YaHei UI", 9.5f), AutoSize = true, Location = new Point(126, 26) };
            btnNext = new FlatBtn { Text = "下一题", Size = new Size(120, 46), Location = new Point(320, 13), Visible = false };
            btnNext.Click += (s, e) =>
            {
                if (_practiceMode)
                {
                    // 回看已答题目时 _practiceAnswered 会被清零，但该题已有答案，
                    // 仍应允许继续前进，否则「下一题」点了没有反应。
                    if (!_practiceAnswered && _answers[_cur] < 0) return;
                    if (_cur < _paper.Length - 1) Go(_cur + 1);
                    else CompletePractice();
                }
                else
                {
                    // 最后一题的按钮文字是「交　卷」，不能再调用 Go(_cur + 1) 越界返回。
                    if (_cur >= _paper.Length - 1) ConfirmSubmit();
                    else Go(_cur + 1);
                }
            };
            qfoot.Controls.Add(btnPrev); qfoot.Controls.Add(btnFlag);
            qfoot.Controls.Add(btnExplain); qfoot.Controls.Add(lbDone); qfoot.Controls.Add(btnNext);
            qfoot.Resize += (s, e) => LayoutQuestionFooter();

            Panel qhd = new Panel
            {
                Dock = DockStyle.Top,
                Height = 94,
                BackColor = Color.FromArgb(250, 252, 255)
            };
            qcard.Controls.Add(qhd);
            lbQType = new Label { Text = "判断题", ForeColor = C.Navy, BackColor = Color.FromArgb(250, 252, 255), Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold), AutoSize = true, Location = new Point(16, 13) };
            lbQIdx = new Label { Text = "第 1 题 / 共 100 题", ForeColor = C.Muted, BackColor = Color.FromArgb(250, 252, 255), Font = new Font("Microsoft YaHei UI", 9.2f), AutoSize = true, Location = new Point(92, 14) };
            lbKeysHint = new Label
            {
                Name = "KeysHint",
                Text = "选项点击两次确认：第一次绿色，第二次同一项提交　A–D / 1–4 作答　M 标记",
                ForeColor = C.Muted,
                BackColor = Color.FromArgb(250, 252, 255),
                Font = new Font("Microsoft YaHei UI", 8f),
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(16, 45),
                Size = new Size(620, 24)
            };
            qhd.Controls.Add(lbQType); qhd.Controls.Add(lbQIdx); qhd.Controls.Add(lbKeysHint);
            qhd.Resize += (s, e) =>
                lbKeysHint.Width = Math.Max(160, qhd.ClientSize.Width - 32);

            qv = new QuestionView();
            qv.Pick += (s, idx) => Choose(idx);
            qcard.Controls.Add(qv);

            qcard.Resize += (s, e) =>
            {
                qv.Bounds = new Rectangle(1, 95,
                    Math.Max(100, qcard.ClientSize.Width - 2),
                    Math.Max(80, qcard.ClientSize.Height - 95 - 84 - 1));
            };

            pMonitorPause = new Panel
            {
                Name = "MonitorPause",
                BackColor = Color.FromArgb(242, 245, 249),
                Visible = false
            };
            Panel pauseCard = new Panel
            {
                Size = new Size(720, 310),
                BackColor = Color.White
            };
            pMonitorPause.Controls.Add(pauseCard);
            pMonitorPause.Resize += (s, e) =>
            {
                pauseCard.Left = Math.Max(20, (pMonitorPause.ClientSize.Width - pauseCard.Width) / 2);
                pauseCard.Top = Math.Max(40, (pMonitorPause.ClientSize.Height - pauseCard.Height) / 2 - 20);
            };
            pauseCard.Controls.Add(new Panel
            {
                Dock = DockStyle.Top,
                Height = 10,
                BackColor = C.Bad
            });
            Label pauseTitle = new Label
            {
                Text = "考试已自动中断",
                Location = new Point(34, 42),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 22f, FontStyle.Bold),
                ForeColor = C.Bad
            };
            lbMonitorPauseReason = new Label
            {
                Text = "人脸离开摄像头画面超过 15 秒",
                Location = new Point(38, 106),
                Size = new Size(640, 36),
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                ForeColor = Color.FromArgb(38, 52, 68)
            };
            lbMonitorPauseDetail = new Label
            {
                Text = "答题计时已暂停。请在摄像头前坐好，然后由模拟监考员完成人脸复检并恢复考试。",
                Location = new Point(40, 154),
                Size = new Size(640, 58),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ForeColor = C.Muted
            };
            btnMonitorResume = new FlatBtn
            {
                Text = "模拟监考核验并恢复",
                Location = new Point(424, 232),
                Size = new Size(250, 46)
            };
            btnMonitorResume.Click += async (s, e) => await ResumeAfterMonitorCheckAsync();
            btnMonitorAbort = new FlatBtn
            {
                Text = "放弃本场并返回首页",
                Location = new Point(44, 232),
                Size = new Size(250, 46),
                Outline = true
            };
            btnMonitorAbort.Click += (s, e) => AbandonPausedExam();
            pauseCard.Controls.Add(pauseTitle);
            pauseCard.Controls.Add(lbMonitorPauseReason);
            pauseCard.Controls.Add(lbMonitorPauseDetail);
            pauseCard.Controls.Add(btnMonitorResume);
            pauseCard.Controls.Add(btnMonitorAbort);
            pExam.Controls.Add(pMonitorPause);

            pExam.Resize += (s, e) =>
            {
                int pageWidth = pExam.ClientSize.Width;
                int pageHeight = pExam.ClientSize.Height;
                int contentHeight = Math.Max(1, pageHeight - 56);
                int baseLeftWidth = Math.Min(300, Math.Max(268, pageWidth / 4));
                int baseRightWidth = Math.Min(330, Math.Max(280, pageWidth / 4));
                int targetLeftWidth = baseLeftWidth + baseLeftWidth / 3;
                int targetRightWidth = baseRightWidth + baseRightWidth / 3;
                int centerFloor = pageWidth >= 1500 ? 860 : 520;
                int baseTotal = baseLeftWidth + baseRightWidth;
                int availableForSides = Math.Max(baseTotal, pageWidth - centerFloor);
                int targetExtra = (targetLeftWidth - baseLeftWidth) +
                                  (targetRightWidth - baseRightWidth);
                double widenRatio = targetExtra <= 0 ? 0 :
                    Math.Min(1d, (double)(availableForSides - baseTotal) / targetExtra);
                int leftWidth = baseLeftWidth +
                    (int)Math.Floor((targetLeftWidth - baseLeftWidth) * widenRatio);
                int rightWidth = baseRightWidth +
                    (int)Math.Floor((targetRightWidth - baseRightWidth) * widenRatio);
                if (leftWidth + rightWidth > pageWidth - 420)
                {
                    int available = Math.Max(500, pageWidth - 420);
                    leftWidth = Math.Max(236, available * 46 / 100);
                    rightWidth = Math.Max(264, available - leftWidth);
                }

                top.Bounds = new Rectangle(0, 0, pageWidth, 56);
                topRight.Left = Math.Max(10, top.ClientSize.Width - topRight.Width - 10);
                lbExamModeTitle.Width = Math.Max(200, topRight.Left - lbExamModeTitle.Left - 18);

                leftHost.Bounds = new Rectangle(0, 56, leftWidth, contentHeight);
                candidateCard.Bounds = new Rectangle(12, 12,
                    Math.Max(80, leftWidth - 24), 300);
                monitorCard.Bounds = new Rectangle(12, 324,
                    Math.Max(80, leftWidth - 24),
                    Math.Max(120, contentHeight - 336));

                qWrap.Bounds = new Rectangle(
                    leftWidth, 56,
                    Math.Max(300, pageWidth - leftWidth - rightWidth),
                    contentHeight);
                sheetHost.Bounds = new Rectangle(
                    pageWidth - rightWidth, 56, rightWidth, contentHeight);
                sheetHost.Visible = true;
                pMonitorPause.Bounds = new Rectangle(0, 0, pageWidth, pageHeight);
                top.BringToFront();
                leftHost.BringToFront();
                qWrap.BringToFront();
                sheetHost.BringToFront();
                if (pMonitorPause.Visible) pMonitorPause.BringToFront();
            };
        }

        private void LayoutMonitorPreview()
        {
            if (monitorCard == null || monitorBox == null || lbMonitorHint == null) return;
            int areaTop = 58;
            int areaWidth = Math.Max(40, monitorCard.Width - 24);
            const int hintHeight = 44;
            int areaHeight = Math.Max(60, monitorCard.Height - areaTop - hintHeight - 22);
            float aspect = Math.Max(0.55f, Math.Min(2.2f, _monitorAspect));
            int previewWidth = areaWidth;
            int previewHeight = (int)Math.Round(previewWidth / aspect);
            if (previewHeight > areaHeight)
            {
                previewHeight = areaHeight;
                previewWidth = (int)Math.Round(previewHeight * aspect);
            }
            monitorBox.Bounds = new Rectangle(
                (monitorCard.Width - previewWidth) / 2,
                areaTop,
                Math.Max(1, previewWidth),
                Math.Max(1, previewHeight));
            int hintTop = Math.Min(monitorCard.Height - hintHeight - 12,
                monitorBox.Bottom + 6);
            lbMonitorHint.Bounds = new Rectangle(14, Math.Max(areaTop, hintTop),
                Math.Max(80, monitorCard.Width - 28), hintHeight);
        }

        private void DrawLegend(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int x = 10;
            LegendItem(g, ref x, Color.FromArgb(203, 226, 247), Color.FromArgb(151, 190, 227), "已答");
            LegendItem(g, ref x, Color.White, Color.FromArgb(196, 207, 220), "未答");
            LegendItem(g, ref x, C.Mark, Color.FromArgb(174, 133, 72), "标记");
        }

        private void LegendItem(Graphics g, ref int x, Color fill, Color border, string text)
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillRectangle(b, x, 11, 13, 13);
            using (Pen p = new Pen(border)) g.DrawRectangle(p, x, 11, 13, 13);
            using (SolidBrush textBrush = new SolidBrush(C.Text))
            using (Font f = new Font("Microsoft YaHei UI", 8f))
                g.DrawString(text, f, textBrush, x + 18, 9);
            x += 18 + text.Length * 14 + 8;
        }

        private void StartExam()
        {
            if (_errorProneMode)
            {
                if (!PrepareErrorProneRound()) return;
            }
            else if (_wrongPracticeMode)
            {
                List<WrongQuestionRecord> wrongBook = ExamHistoryStore.LoadWrongBook();
                if (wrongBook.Count == 0)
                {
                    MessageBox.Show(
                        "暂时没有历史错题。请先完成一次考试或刷题后再使用“我的错题”。",
                        "我的错题",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    _wrongPracticeMode = false;
                    UpdateEntryModeUi();
                    ShowPage("entry");
                    return;
                }
                _paper = BuildWrongPracticePaper(wrongBook);
            }
            else if (_practiceMode)
            {
                if (!PreparePracticeRound()) return;
            }
            else
            {
                _paper = BuildPaper();
            }
            if (_paper == null || _paper.Length == 0)
            {
                MessageBox.Show("没有可练习的题目。", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ShowPage("entry");
                return;
            }

            // 人脸核验与考中抓拍只属于「考试模式」。刷题 / 错题练习既不需要
            // 入场核验，也不产生没有对应成绩记录的监控目录。
            bool monitorActive = _cameraEnabled && !_practiceMode && !SkipCameraForAutomatedTests;
            if (monitorActive &&
                (!faceOK || _monitorClient == null || !_monitorClient.IsReady))
            {
                MessageBox.Show(
                    "摄像头人脸监测尚未就绪，请返回入场页重新完成核验。",
                    "无法开始考试",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                ShowPage("entry");
                return;
            }

            _snapshotCount = 0;
            _absenceCount = 0;
            _identityWarningCount = 0;
            _practiceAnswered = false;
            _pendingOption = -1;
            _identityAlertActive = false;
            _facePresent = true;
            _faceMissingSince = DateTime.MinValue;
            _lastMonitorEvent = DateTime.Now;
            _examPaused = false;
            _resumingMonitor = false;
            _awaitingFirstMonitorFrame = monitorActive;
            pMonitorPause.Visible = false;
            _monitorRecordDir = monitorActive ? BuildMonitorRecordDirectory() : "";
            if (monitorActive)
            {
                try
                {
                    Directory.CreateDirectory(_monitorRecordDir);
                    _monitorClient.StartMonitoring(_monitorRecordDir, _examNo);
                    AppendMonitorLog("START\t人脸监测开始");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "无法启动考试中的人脸监测：\n" + ex.Message,
                        "监测启动失败",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }
            }

            _answers = new int[_paper.Length];
            _flags = new bool[_paper.Length];
            for (int i = 0; i < _answers.Length; i++) _answers[i] = -1;
            _cur = 0;
            // 易错精练断点续刷：恢复上一轮作答，并直接跳到第一道未作答的题。
            if (_errorProneMode && _errorProneProgress != null &&
                _errorProneProgress.RoundAnswers != null &&
                _errorProneProgress.RoundAnswers.Length == _paper.Length)
            {
                Array.Copy(_errorProneProgress.RoundAnswers, _answers, _paper.Length);
                _cur = Math.Max(0, Math.Min(_paper.Length - 1,
                    ErrorProneProgressStore.FirstUnanswered(_errorProneProgress)));
            }
            else if (_practiceMode && !_wrongPracticeMode && !_errorProneMode &&
                     _practiceProgress != null && _practiceProgress.RoundAnswers != null &&
                     _practiceProgress.RoundAnswers.Length == _paper.Length)
            {
                Array.Copy(_practiceProgress.RoundAnswers, _answers, _paper.Length);
                _cur = Math.Max(0, Math.Min(_paper.Length - 1,
                    PracticeProgressStore.FirstUnanswered(_practiceProgress)));
            }
            _startedAt = DateTime.Now;
            _clock.Start();
            _remain = _practiceMode ? 0 : ExamClock.DurationSeconds;

            lbNameTop.Text = "姓名：" + DisplayCandidateName();
            string id = tbId.Text.Trim().ToUpper();
            lbIdTop.Text = string.IsNullOrEmpty(id) ? "证件号：—" : "证件号：" + MaskId(id);
            lbExamNoSide.Text = "准考证号：" +
                (string.IsNullOrEmpty(_examNo) ? "—" : _examNo);
            lbExamRoomSeatSide.Text = "考场：03 模拟考场　座位号：" +
                _rnd.Next(1, 61).ToString("00");
            lbSubjectSide.Text = "考试科目：低压电工作业";

            bool verifiedFace = !_practiceMode && faceOK;
            if (candidateFaceBox != null)
            {
                Bitmap verificationPhoto = verifiedFace && faceBox != null &&
                    faceBox.Preview != null ? new Bitmap(faceBox.Preview) : null;
                candidateFaceBox.Preview = verificationPhoto;
                candidateFaceBox.State = verifiedFace
                    ? FaceBox.FaceState.Passed
                    : FaceBox.FaceState.Idle;
            }
            lbVerifySide.Text = "人脸核验：" +
                (verifiedFace ? "已通过" : (_practiceMode ? "练习模式" : "未启用"));
            lbVerifySide.ForeColor = verifiedFace ? C.Ok : C.Muted;

            // 答题卡按本卷实际题型分区，考试模式仍是 70 判断 + 30 单选，
            // 易错精练 / 错题刷题则按各自的判断题数量绘制。
            sheet.JudgeCount = _paper.Count(item => item.IsJudge);
            sheet.Paper = _paper; sheet.Answers = _answers; sheet.Flags = _flags; sheet.Current = _cur;
            sheet.JumpEnabled = true;
            sheet.Cursor = Cursors.Hand;
            sheet.PageIndex = 0;
            UpdateAnswerSheetPager();

            if (timerClock != null)
            {
                timerClock.Stop();
                timerClock.Dispose();
                timerClock = null;
            }
            if (!_practiceMode)
            {
                timerClock = new Timer { Interval = 1000 };
                timerClock.Tick += (s, e) =>
                {
                    _remain = _clock.RemainingSeconds(ExamClock.DurationSeconds);
                    UpdateClock();
                    if (_remain <= 0) { timerClock.Stop(); DoSubmit(true); }
                };
                timerClock.Start();
                UpdateClock();
            }

            if (monitorActive && monitorWatchdog == null)
            {
                monitorWatchdog = new Timer { Interval = 1000 };
                monitorWatchdog.Tick += MonitorWatchdog_Tick;
            }
            if (monitorActive) monitorWatchdog.Start();
            else if (monitorWatchdog != null) monitorWatchdog.Stop();
            lbMonitorState.Text = monitorActive
                ? "监测中"
                : (_practiceMode ? "练习模式不抓拍" : "摄像头已关闭");
            lbMonitorState.ForeColor = monitorActive ? Color.FromArgb(130, 230, 173) : Color.FromArgb(170, 185, 200);
            lbMonitorCount.Text = "抓拍 0";
            if (lbKeysHint != null)
                lbKeysHint.Text = _errorProneMode
                    ? "易错精练：A–D / 1–4 作答　M 标记　←/→ 切题　答完看考点、易错点与逐项解析"
                    : (_practiceMode
                        ? "刷题模式：A–D / 1–4 作答　M 标记　←/→ 切题　滚轮看长题　可点「看解析」"
                        : "考试模式：单击选项作答，交卷前可改选　M 标记　←/→ 或右侧题号切题");
            lbExamModeTitle.Text = _errorProneMode
                ? "低压电工作业 · 易错题精练（500 题专项库）"
                : (_wrongPracticeMode
                    ? "低压电工作业 · 我的错题"
                    : (_practiceMode
                        ? "低压电工作业 · 刷题模式"
                        : "低压电工作业 · 理论模拟考试（非官方）"));
            lbExamModeSide.Text = "考试模式：" +
                (_errorProneMode ? "易错题精练"
                    : (_wrongPracticeMode ? "我的错题"
                        : (_practiceMode ? "普通刷题" : "理论模拟考试")));
            lbCandidateStatusSide.Text = _practiceMode ? "练习中" : "考试中";
            lbCandidateStatusSide.ForeColor = Color.FromArgb(165, 226, 188);
            lbClock.Visible = !_practiceMode;
            btnSubmitTop.Visible = !_practiceMode;
            monitorBox.Visible = _cameraEnabled && !_practiceMode;
            btnNext.Visible = true;
            btnNext.Enabled = !_practiceMode;
            btnNext.Text = "下一题";
            btnPrev.Visible = true;
            if (btnExplain != null)
            {
                btnExplain.Visible = _practiceMode &&
                    (ExplanationStore.IsAvailable || _errorProneMode);
                btnExplain.Text = "看解析";
            }
            _showExplanation = false;
            LayoutQuestionFooter();

            ShowPage("exam");
            RenderQ();
        }

        private string BuildMonitorRecordDirectory()
        {
            // 与成绩记录一样放在当前用户私有目录，避免「文档」被云同步后
            // 把人脸照片自动上传。
            string root = AppPaths.MonitorRecordDirectory;
            string examNo = string.IsNullOrEmpty(_examNo) ? "exam" : _examNo;
            foreach (char invalid in Path.GetInvalidFileNameChars())
                examNo = examNo.Replace(invalid, '_');
            return Path.Combine(root, examNo + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        }

        private void AppendMonitorLog(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            DateTime now = DateTime.Now;
            // 高频重复的助手 stderr / 摄像头错误做短时间窗合并，避免逐条
            // 投递 UI 线程并反复写盘；合并条数不会丢失。
            if (string.Equals(message, _lastLogLine, StringComparison.Ordinal) &&
                (now - _lastLogAt).TotalSeconds < 3)
            {
                _logSuppressedCount++;
                return;
            }
            string output = message;
            if (_logSuppressedCount > 0)
            {
                output = message + "（前一条重复 " + _logSuppressedCount + " 次）";
                _logSuppressedCount = 0;
            }
            _lastLogLine = message;
            _lastLogAt = now;
            string line = now.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + output + "\r\n";
            // 全局日志保证入场核验阶段（尚无本场目录）以及返回首页后的错误也有落点。
            WriteMonitorLogFile(Path.Combine(AppPaths.LogDirectory, "monitor.log"), line);
            if (!string.IsNullOrEmpty(_monitorRecordDir))
                WriteMonitorLogFile(Path.Combine(_monitorRecordDir, "monitor.log"), line);
        }

        private static void WriteMonitorLogFile(string path, string line)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllText(path, line, new UTF8Encoding(false));
            }
            catch
            {
                // 抓拍日志写入失败不应阻断考试本身。
            }
        }

        private void OnMonitorMessage(MonitorEvent message)
        {
            if (IsDisposed || Disposing) return;
            try
            {
                if (IsHandleCreated)
                    BeginInvoke(new Action<MonitorEvent>(HandleMonitorMessage), message);
            }
            catch
            {
                // 窗口关闭过程中可能无法再投递消息。
            }
        }

        private void HandleMonitorMessage(MonitorEvent message)
        {
            if (message == null || IsDisposed) return;
            if (message.EventName == "camera_reopened" ||
                message.EventName == "camera_opening" ||
                message.EventName == "camera_released" ||
                message.EventName == "camera_suspended" ||
                message.EventName == "pong")
            {
                if (message.EventName == "camera_opening")
                {
                    lbMonitorState.Text = "摄像头正在恢复";
                    lbMonitorState.ForeColor = Color.FromArgb(255, 201, 118);
                }
                if (message.EventName == "camera_reopened")
                {
                    // 只恢复心跳。人脸是否回来要等下一帧 monitor 事件确认；
                    // 更不能清空 _faceMissingSince，否则摄像头反复断连时
                    // 「人脸离开 15 秒」永远不会被判定，监控等于形同虚设。
                    _lastMonitorEvent = DateTime.Now;
                    lbMonitorState.Text = "摄像头已恢复，等待画面";
                    lbMonitorState.ForeColor = Color.FromArgb(255, 201, 118);
                }
                AppendMonitorLog("CAMERA\t" + message.EventName);
                return;
            }
            if (message.EventName == "unsupported_command")
            {
                AppendMonitorLog("PROTOCOL\t监控助手未识别指令：" + message.Message);
                return;
            }
            if (message.EventName == "ready" || message.EventName == "entry_preview")
            {
                Bitmap preview = DecodeMonitorThumb(message.Thumb);
                if (preview != null && faceBox != null) faceBox.Preview = preview;
                if (message.FaceCount <= 0)
                {
                    lbFaceState.Text = "摄像头已启用　请正对镜头，让面部完整进入画面";
                    lbFaceState.ForeColor = Color.FromArgb(52, 69, 87);
                    lbFaceHint.Text = message.HasBrightness && message.Brightness < 32
                        ? "画面光线较暗，请打开环境灯。"
                        : "摄像头画面已显示，正在等待可用人脸…";
                }
                else if (message.FaceCount > 1)
                {
                    lbFaceState.Text = "摄像头已启用　画面中有多张人脸";
                    lbFaceState.ForeColor = C.Bad;
                    lbFaceHint.Text = "请确保画面内只有考生本人。";
                }
                else
                {
                    lbFaceState.Text = "摄像头已启用　已检测到人脸，正在建立基准";
                    lbFaceState.ForeColor = C.Ok;
                    lbFaceHint.Text = "请保持正对摄像头，不要低头或侧转。";
                }
                return;
            }
            if (message.EventName == "monitor")
            {
                _awaitingFirstMonitorFrame = false;
                _lastMonitorEvent = DateTime.Now;
                SetMonitorPreview(message.Thumb);
                if (message.FaceCount > 0)
                {
                    _facePresent = true;
                    _faceMissingSince = DateTime.MinValue;
                    if (message.IdentityAlert)
                    {
                        lbMonitorState.Text = "身份相似度偏低";
                        lbMonitorState.ForeColor = Color.FromArgb(255, 140, 130);
                        if (!_identityAlertActive)
                        {
                            _identityWarningCount++;
                            AppendMonitorLog("IDENTITY_WARNING\t连续低相似度 " +
                                             message.Similarity.ToString("F1") + "%");
                        }
                        _identityAlertActive = true;
                    }
                    else if (message.MultiFace)
                    {
                        _identityAlertActive = false;
                        lbMonitorState.Text = "检测到多人";
                        lbMonitorState.ForeColor = Color.FromArgb(255, 201, 118);
                    }
                    else
                    {
                        _identityAlertActive = false;
                        lbMonitorState.Text = "人脸正常";
                        lbMonitorState.ForeColor = Color.FromArgb(130, 230, 173);
                    }
                }
                else
                {
                    _facePresent = false;
                    _identityAlertActive = false;
                    if (_faceMissingSince == DateTime.MinValue) _faceMissingSince = DateTime.Now;
                    lbMonitorState.Text = "未检测到人脸";
                    lbMonitorState.ForeColor = Color.FromArgb(255, 140, 130);
                }

                if (!string.IsNullOrEmpty(message.Snapshot))
                {
                    _snapshotCount++;
                    AppendMonitorLog("SNAPSHOT\t" + Path.GetFileName(message.Snapshot));
                }
                lbMonitorCount.Text = "抓拍 " + _snapshotCount;
            }
            else if (message.EventName == "entry" || message.EventName == "check")
            {
                SetMonitorPreview(message.Thumb);
            }
            else if (message.EventName == "camera_error" || message.EventName == "error" || message.EventName == "fatal")
            {
                // 关键：绝不刷新 _lastMonitorEvent。旧实现每次报错都把心跳时间
                // 改成当前时刻，导致「连接中断 7 秒」判定永不触发，摄像头坏了
                // 界面只显示「监测异常」，考试却照常继续。
                lbMonitorState.Text = "监测异常";
                lbMonitorState.ForeColor = Color.FromArgb(255, 140, 130);
                AppendMonitorLog("ERROR\t" + message.Message);
            }
        }

        private void SetMonitorPreview(string base64)
        {
            Bitmap image = DecodeMonitorThumb(base64);
            if (image == null || pbMonitorPreview == null) return;
            if (image.Width > 0 && image.Height > 0)
            {
                _monitorAspect = (float)image.Width / image.Height;
                LayoutMonitorPreview();
            }
            Image old = pbMonitorPreview.Image;
            pbMonitorPreview.Image = image;
            if (old != null && old != image) old.Dispose();
        }

        private void MonitorWatchdog_Tick(object sender, EventArgs e)
        {
            if (!pExam.Visible || _examPaused) return;
            DateTime now = DateTime.Now;
            int heartbeatTimeout = _awaitingFirstMonitorFrame ? 30 : 7;
            if (_lastMonitorEvent != DateTime.MinValue &&
                (now - _lastMonitorEvent).TotalSeconds >= heartbeatTimeout)
            {
                PauseExamForMonitor("摄像头监测连接中断");
                return;
            }
            if (!_facePresent && _faceMissingSince != DateTime.MinValue &&
                (now - _faceMissingSince).TotalSeconds >= 15)
            {
                PauseExamForMonitor("人脸离开摄像头画面超过 15 秒");
            }
        }

        private void PauseExamForMonitor(string reason)
        {
            if (_examPaused || !pExam.Visible) return;
            _examPaused = true;
            _absenceCount++;
            // 用单调时钟冻结计时，恢复时继续累计；改系统时间不会影响。
            _clock.Pause();
            if (timerClock != null) timerClock.Stop();
            lbMonitorPauseReason.Text = reason;
            lbMonitorPauseDetail.Text = reason.Contains("连接中断")
                ? "摄像头画面中断，答题计时已暂停。请检查摄像头连接或驱动，恢复后由模拟监考员复检继续。\n" +
                  "本功能用于练习流程，不具备真实监考权限。"
                : "答题计时已暂停。请坐回摄像头前，由模拟监考员完成人脸复检并恢复考试。\n" +
                  "本功能用于练习流程，不具备真实监考权限。";
            lbCandidateStatusSide.Text = "已暂停";
            lbCandidateStatusSide.ForeColor = Color.FromArgb(255, 201, 118);
            pMonitorPause.Bounds = new Rectangle(0, 0, pExam.ClientSize.Width, pExam.ClientSize.Height);
            pMonitorPause.Visible = true;
            pMonitorPause.BringToFront();   // 置顶，确保恢复界面盖在考试内容之上
            pExam.Refresh();
            pMonitorPause.Refresh();
            AppendMonitorLog("PAUSE\t" + reason);
        }

        private async Task ResumeAfterMonitorCheckAsync()
        {
            if (!_examPaused || _resumingMonitor) return;
            _resumingMonitor = true;
            btnMonitorResume.Enabled = false;
            btnMonitorResume.Text = "正在复检…";
            try
            {
                MonitorEvent check = await _monitorClient.CheckFaceAsync();
                if (check.FaceCount <= 0)
                    throw new InvalidOperationException("仍未检测到人脸，请正对摄像头后重试。");
                if (check.FaceCount > 1)
                    throw new InvalidOperationException("画面中检测到多人，请确保画面内只有考生本人。");
                if (check.HasSimilarity && check.Similarity < 25)
                {
                    DialogResult confirm = MessageBox.Show(
                        "当前画面与入场人脸的相似度为 " + check.Similarity.ToString("F1") +
                        "%。\n\n请模拟监考员确认确实为同一考生。是否恢复考试？",
                        "疑似身份不一致",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2);
                    if (confirm != DialogResult.Yes) return;
                    _identityWarningCount++;
                    AppendMonitorLog("IDENTITY_CONFIRM\t监考确认恢复，相似度 " +
                                     check.Similarity.ToString("F1") + "%");
                }

                _examPaused = false;
                _facePresent = true;
                _faceMissingSince = DateTime.MinValue;
                _lastMonitorEvent = DateTime.Now;
                _clock.Resume();
                pMonitorPause.Visible = false;
                if (timerClock != null) timerClock.Start();
                lbMonitorState.Text = "监测中";
                lbMonitorState.ForeColor = Color.FromArgb(130, 230, 173);
                lbCandidateStatusSide.Text = "考试中";
                lbCandidateStatusSide.ForeColor = Color.FromArgb(165, 226, 188);
                AppendMonitorLog("RESUME\t监考复检通过");
            }
            catch (Exception ex)
            {
                lbMonitorPauseDetail.Text = ex.Message;
                MessageBox.Show(ex.Message, "复检未通过", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _resumingMonitor = false;
                btnMonitorResume.Enabled = true;
                btnMonitorResume.Text = "模拟监考核验并恢复";
            }
        }

        private Item[] BuildPaper()
        {
            List<Item> list = new List<Item>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<QJudge> js = _bank.judges
                .Where(item => item != null &&
                    seen.Add(QuestionBankDeduplicator.Key(true, item.q)))
                .ToList();
            Shuffle(js);
            js = js.Take(70).ToList();
            foreach (QJudge j in js)
                list.Add(MakeItem(true, j.q, new[] { "正确", "错误" }, j.a == 1 ? 0 : 1));
            List<QSingle> ss = _bank.singles
                .Where(item => item != null &&
                    seen.Add(QuestionBankDeduplicator.Key(false, item.q)))
                .ToList();
            Shuffle(ss);
            ss = ss.Take(30).ToList();
            foreach (QSingle s in ss)
                list.Add(MakeItem(false, s.q, s.o, s.a));
            return list.ToArray();
        }

        private Item[] BuildBankPracticePool()
        {
            List<Item> list = new List<Item>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (QJudge judge in _bank.judges)
            {
                if (judge == null ||
                    !seen.Add(QuestionBankDeduplicator.Key(true, judge.q))) continue;
                list.Add(MakeItem(true, judge.q, new[] { "正确", "错误" },
                    judge.a == 1 ? 0 : 1));
            }
            foreach (QSingle single in _bank.singles)
            {
                if (single == null ||
                    !seen.Add(QuestionBankDeduplicator.Key(false, single.q))) continue;
                list.Add(MakeItem(false, single.q, single.o, single.a));
            }
            return list.ToArray();
        }

        private Item[] BuildPracticePaper(List<string> keys)
        {
            List<Item> result = new List<Item>();
            if (keys == null || keys.Count == 0) return result.ToArray();
            Dictionary<string, Item> items = BuildBankPracticePool()
                .ToDictionary(item => ExamHistoryStore.BuildQuestionKey(item.IsJudge, item.Text),
                    StringComparer.Ordinal);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                Item item;
                if (items.TryGetValue(key, out item))
                {
                    string logical = QuestionBankDeduplicator.Key(item.IsJudge, item.Text);
                    if (seen.Add(logical)) result.Add(item);
                }
            }
            return result.ToArray();
        }

        private bool PreparePracticeRound()
        {
            _practiceProgress = PracticeProgressStore.Load();
            if (PracticeProgressStore.HasResumableRound(_practiceProgress))
            {
                int answered = _practiceProgress.RoundAnswers.Count(value => value >= 0);
                DialogResult choice = SkipCameraForAutomatedTests
                    ? DialogResult.Yes
                    : MessageBox.Show(
                        "检测到上一轮普通刷题尚未完成（已答 " + answered + " / " +
                        _practiceProgress.RoundAnswers.Length + " 题）。\n\n" +
                        "「是」继续上一轮，「否」按当前掌握状态重新生成完整练习卷。",
                        "继续普通刷题", MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
                if (choice == DialogResult.Cancel)
                {
                    ShowPage("entry");
                    return false;
                }
                if (choice == DialogResult.Yes)
                {
                    _paper = BuildPracticePaper(_practiceProgress.RoundKeys);
                    if (_paper.Length == _practiceProgress.RoundKeys.Count)
                        return _paper.Length > 0;
                }
                PracticeProgressStore.ClearRound(_practiceProgress);
            }

            List<Item> judges = new List<Item>();
            List<Item> singles = new List<Item>();
            foreach (Item item in BuildBankPracticePool())
            {
                string key = ExamHistoryStore.BuildQuestionKey(item.IsJudge, item.Text);
                if (!PracticeProgressStore.IsEligible(_practiceProgress, key)) continue;
                if (item.IsJudge) judges.Add(item); else singles.Add(item);
            }
            Shuffle(judges);
            Shuffle(singles);
            judges.AddRange(singles);
            List<Item> eligible = judges;
            if (eligible.Count == 0)
            {
                MessageBox.Show(
                    "普通刷题题库已全部掌握。若想重新覆盖全部题目，请点击入场页“重置练习进度”。",
                    "普通刷题", MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowPage("entry");
                return false;
            }

            _practiceProgress.RoundKeys = eligible
                .Select(item => ExamHistoryStore.BuildQuestionKey(item.IsJudge, item.Text))
                .ToList();
            _practiceProgress.RoundAnswers =
                Enumerable.Repeat(-1, _practiceProgress.RoundKeys.Count).ToArray();
            _practiceProgress.RoundIndex = 0;
            _practiceProgress.StartedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            try
            {
                PracticeProgressStore.Save(_practiceProgress);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "刷题进度无法保存，本轮仍可作答，但关闭程序后不能续刷：\n" + ex.Message,
                    "进度保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            _paper = eligible.ToArray();
            return true;
        }

        private Item MakeItem(bool isJudge, string text, string[] options, int answer)
        {
            Item item = new Item
            {
                IsJudge = isJudge,
                Text = text,
                Options = options ?? new string[0],
                Answer = answer
            };
            ExplanationStore.Attach(item);
            return item;
        }

        private Item[] BuildWrongPracticePaper(List<WrongQuestionRecord> wrongBook)
        {
            // 与正式试卷一致：判断题在前、单选题在后，答题卡才能正确分区。
            List<Item> judges = new List<Item>();
            List<Item> singles = new List<Item>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (WrongQuestionRecord wrong in wrongBook)
            {
                if (wrong == null || string.IsNullOrWhiteSpace(wrong.Text)) continue;
                if (!seen.Add(QuestionBankDeduplicator.Key(wrong.IsJudge, wrong.Text)))
                    continue;
                Item item = MakeItem(
                    wrong.IsJudge,
                    wrong.Text,
                    wrong.IsJudge
                        ? new[] { "正确", "错误" }
                        : (wrong.Options ?? new string[0]),
                    wrong.CorrectAnswer);
                if (wrong.IsJudge) judges.Add(item); else singles.Add(item);
            }
            Shuffle(judges);
            Shuffle(singles);
            judges.AddRange(singles);
            return judges.ToArray();
        }

        private int SelectedRoundSize()
        {
            return ErrorProneStore.Count;
        }

        // 易错精练：按「越错越练」加权抽题，并把整轮题目与作答落盘以便断点续刷。
        // 返回 false 表示用户取消或题库不可用，不进入答题页。
        private bool PrepareErrorProneRound()
        {
            if (!ErrorProneStore.IsAvailable)
            {
                MessageBox.Show(
                    "易错题专项库未能加载，请重新安装或重新构建程序。",
                    "易错题精练", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ShowPage("entry");
                return false;
            }
            _errorProneProgress = ErrorProneProgressStore.Load();
            if (ErrorProneProgressStore.HasResumableRound(_errorProneProgress))
            {
                int answered = _errorProneProgress.RoundAnswers.Count(value => value >= 0);
                DialogResult choice = SkipCameraForAutomatedTests
                    ? DialogResult.Yes
                    : MessageBox.Show(
                        "检测到上一轮易错精练尚未完成（已答 " + answered + " / " +
                        _errorProneProgress.RoundAnswers.Length + " 题）。\n\n" +
                        "「是」接着上轮继续做，「否」重新抽题开始新一轮。",
                        "易错题精练", MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
                if (choice == DialogResult.Cancel) { ShowPage("entry"); return false; }
                if (choice == DialogResult.Yes)
                {
                    _paper = BuildErrorPronePaper(_errorProneProgress.RoundIds);
                    return _paper.Length > 0;
                }
                ErrorProneProgressStore.ClearRound(_errorProneProgress);
            }

            ErrorProneQuestion[] pool = ErrorProneStore.Questions;
            int roundSize = Math.Min(SelectedRoundSize(), pool.Length);
            List<int> picked = ErrorProneSampler.Pick(
                pool, _errorProneProgress.Stats, roundSize, _rnd);
            if (picked.Count == 0)
            {
                MessageBox.Show(
                    "500 道易错题已全部掌握。若想重新覆盖全部专项题，请点击入场页“重置练习进度”。",
                    "易错题精练", MessageBoxButtons.OK, MessageBoxIcon.Information);
                ShowPage("entry");
                return false;
            }
            // 固定卷面顺序：判断在前、单选在后，组内按易错分从高到低。
            // RoundIds 一经保存就不再变动，续刷时题号与作答数组严格对齐。
            picked.Sort((x, y) =>
            {
                bool jx = string.Equals(pool[x].kind, "judge", StringComparison.Ordinal);
                bool jy = string.Equals(pool[y].kind, "judge", StringComparison.Ordinal);
                if (jx != jy) return jx ? -1 : 1;
                return pool[x].rank.CompareTo(pool[y].rank);
            });
            _errorProneProgress.RoundIds = picked.Select(i => pool[i].id).ToList();
            _errorProneProgress.RoundAnswers =
                Enumerable.Repeat(-1, _errorProneProgress.RoundIds.Count).ToArray();
            _errorProneProgress.RoundIndex = 0;
            _errorProneProgress.RoundSize = roundSize;
            _errorProneProgress.StartedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            try
            {
                ErrorProneProgressStore.Save(_errorProneProgress);
            }
            catch (Exception saveError)
            {
                // 进度写盘失败不阻断练习，只是下次无法续刷，需要明确告知。
                MessageBox.Show(
                    "易错精练进度无法保存，本轮仍可正常练习，但关闭程序后无法续刷：\n" +
                    saveError.Message,
                    "进度保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            _paper = BuildErrorPronePaper(_errorProneProgress.RoundIds);
            return _paper.Length > 0;
        }

        private Item[] BuildErrorPronePaper(List<string> ids)
        {
            List<Item> list = new List<Item>();
            if (ids == null) return list.ToArray();
            foreach (string id in ids)
            {
                ErrorProneQuestion q = ErrorProneStore.Find(id);
                if (q == null) continue;
                Item item = ErrorProneStore.ToItem(q);
                // 专项题自带解析；万一缺解析，回退到按题干索引的通用解析库。
                if (item.Explanation == null) ExplanationStore.Attach(item);
                list.Add(item);
            }
            return list.ToArray();
        }

        private void RecordErrorProneAnswer(bool correct)
        {
            if (_errorProneProgress == null || _errorProneProgress.RoundIds == null ||
                _cur >= _errorProneProgress.RoundIds.Count) return;
            string id = _errorProneProgress.RoundIds[_cur];
            if (_errorProneProgress.RoundAnswers != null &&
                _cur < _errorProneProgress.RoundAnswers.Length)
                _errorProneProgress.RoundAnswers[_cur] = _answers[_cur];
            _errorProneProgress.RoundIndex =
                Math.Min(_cur + 1, Math.Max(0, _paper.Length - 1));
            ErrorProneProgressStore.RecordAnswer(
                _errorProneProgress, id, _answers[_cur], correct);
            try
            {
                ErrorProneProgressStore.Save(_errorProneProgress);
            }
            catch
            {
                // 进度写盘失败只影响断点续刷与统计，不打断当前作答。
            }
        }

        private void RecordPracticeAnswer(bool correct)
        {
            if (_practiceProgress == null || _practiceProgress.RoundKeys == null ||
                _cur >= _practiceProgress.RoundKeys.Count) return;
            string key = _practiceProgress.RoundKeys[_cur];
            if (_practiceProgress.RoundAnswers != null &&
                _cur < _practiceProgress.RoundAnswers.Length)
                _practiceProgress.RoundAnswers[_cur] = _answers[_cur];
            _practiceProgress.RoundIndex =
                Math.Min(_cur + 1, Math.Max(0, _paper.Length - 1));
            PracticeProgressStore.RecordAnswer(
                _practiceProgress, key, _answers[_cur], correct);
            try
            {
                PracticeProgressStore.Save(_practiceProgress);
            }
            catch
            {
                // 当前作答继续；统计/续刷失败不影响判分。
            }
        }

        private void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _rnd.Next(i + 1);
                T temp = list[i];
                list[i] = list[j];
                list[j] = temp;
            }
        }

        private void UpdateClock()
        {
            int m = Math.Max(0, _remain) / 60, sec = Math.Max(0, _remain) % 60;
            lbClock.Text = m.ToString("00") + ":" + sec.ToString("00");
            lbClock.ForeColor = _remain <= 600 ? Color.FromArgb(255, 140, 130) : Color.White;
        }

        private void LayoutQuestionFooter()
        {
            if (btnPrev == null || btnFlag == null || btnNext == null ||
                btnExplain == null ||
                lbDone == null || btnPrev.Parent == null) return;
            int hostWidth = btnPrev.Parent.Width;
            bool compact = hostWidth < 560;
            int sideWidth = compact ? 84 : (hostWidth < 720 ? 96 : 112);
            int explainWidth = compact ? 80 : (hostWidth < 720 ? 88 : 100);
            int nextWidth = compact ? 108 : (hostWidth < 720 ? 118 : 130);
            int gap = compact ? 7 : 10;

            btnPrev.Size = new Size(sideWidth, 44);
            btnFlag.Size = new Size(sideWidth, 44);
            btnExplain.Size = new Size(explainWidth, 44);
            btnNext.Size = new Size(nextWidth, 44);

            int groupWidth = btnPrev.Width + gap + btnFlag.Width + gap;
            if (btnExplain.Visible)
                groupWidth += btnExplain.Width + gap;
            groupWidth += btnNext.Width;
            int x = Math.Max(14, (hostWidth - groupWidth) / 2);
            btnPrev.Location = new Point(x, 10); x += btnPrev.Width + gap;
            btnFlag.Location = new Point(x, 10); x += btnFlag.Width + gap;
            if (btnExplain.Visible)
            {
                btnExplain.Location = new Point(x, 10);
                x += btnExplain.Width + gap;
            }
            btnNext.Location = new Point(x, 10);
            lbDone.Location = new Point(16, 58);
            lbDone.Size = new Size(Math.Max(100, hostWidth - 32), 22);
        }

        private void RenderQ()
        {
            if (_paper == null) return;
            int count = _paper.Length;
            Item it = _paper[_cur];
            lbQType.Text = it.IsJudge ? "判断题" : "单项选择题";
            lbQType.ForeColor = it.IsJudge ? Color.FromArgb(26, 122, 72) : C.Navy;
            lbQIdx.Text = "第 " + (_cur + 1) + " 题 / 共 " + count + " 题";

            qv.Item = it;
            qv.Index = _cur;
            qv.Selected = _answers[_cur];
            qv.Pending = _answers[_cur] >= 0 ? -1 : _pendingOption;
            qv.Revealed = _practiceMode && _answers[_cur] >= 0;
            qv.AnswerIndex = it.Answer;
            // 考试模式全程不显示对错和解析；练习模式可即时查看。
            qv.ExplanationVisible = _practiceMode &&
                (_showExplanation || _answers[_cur] >= 0);
            btnPrev.Visible = true;
            btnPrev.Enabled = _cur > 0;
            LayoutQuestionFooter();
            btnNext.Visible = true;
            btnNext.Enabled = _practiceMode
                ? (_practiceAnswered || _answers[_cur] >= 0)
                : true;
            btnNext.Text = _cur >= count - 1
                ? (_practiceMode ? "完成本轮" : "交　卷")
                : "下一题";
            qv.ResetScroll();
            qv.Refresh2();

            btnFlag.Text = _flags[_cur] ? "取消标记" : "标记";

            int done = 0;
            for (int i = 0; i < count; i++) if (_answers[i] >= 0) done++;
            if (_answers[_cur] < 0 && _pendingOption >= 0)
            {
                lbDone.Text = "已选择 " + ExamLogic.FormatAnswer(_paper[_cur], _pendingOption) +
                              "，再次点击相同选项确认";
            }
            else
            {
                lbDone.Text = "已答 " + done + " / " + count +
                              (_practiceMode ? "　即时反馈" : "");
            }

            if (sheet != null) { sheet.Current = _cur; sheet.Refresh2(); }
            if (sheet != null) sheet.EnsureVisible(_cur);
        }

        private void SetAnswerSheetPage(int page)
        {
            if (sheet == null) return;
            sheet.SetPage(page);
            UpdateAnswerSheetPager();
        }

        private void UpdateAnswerSheetPager()
        {
            if (sheet == null || lbSheetPage == null ||
                btnSheetPrev == null || btnSheetNext == null) return;
            lbSheetPage.Text = (sheet.PageIndex + 1) + " / " + sheet.PageCount;
            btnSheetPrev.Enabled = sheet.PageIndex > 0;
            btnSheetNext.Enabled = sheet.PageIndex + 1 < sheet.PageCount;
        }

        private void Choose(int i)
        {
            if (_answers[_cur] >= 0 && _practiceMode) return;
            // 考试模式单击即提交；练习模式保留两次点击，避免误触。
            if (_practiceMode && _pendingOption != i)
            {
                _pendingOption = i;
                qv.Selected = -1;
                qv.Pending = i;
                qv.Revealed = false;
                _practiceAnswered = false;
                btnNext.Enabled = !_practiceMode;
                qv.Refresh2();
                lbDone.Text = "已选择 " + ExamLogic.FormatAnswer(_paper[_cur], i) +
                              "，再次点击相同选项确认";
                return;
            }

            _pendingOption = -1;
            ConfirmAnswer(i);
        }

        private void ConfirmAnswer(int i)
        {
            _answers[_cur] = i;
            qv.Selected = i;
            qv.Pending = -1;
            bool correct = ExamLogic.IsCorrect(_paper[_cur], i);
            if (_errorProneMode) RecordErrorProneAnswer(correct);
            else if (_practiceMode && !_wrongPracticeMode) RecordPracticeAnswer(correct);
            int done = 0;
            for (int j = 0; j < _paper.Length; j++) if (_answers[j] >= 0) done++;
            if (_practiceMode)
            {
                qv.Revealed = true;
                qv.AnswerIndex = _paper[_cur].Answer;
                qv.ExplanationVisible = true;
                qv.Refresh2();
                _practiceAnswered = true;
                lbDone.Text = "已答 " + done + " / " + _paper.Length + "　本题" +
                    (correct ? "正确" : "错误 · 正确：" + ExamLogic.FormatAnswer(_paper[_cur], _paper[_cur].Answer));
                btnNext.Enabled = true;
                if (sheet != null) sheet.Refresh2();
                return;
            }

            // 正式考试模拟：只记录答案，不透露本题对错、正确答案或解析。
            qv.Revealed = false;
            qv.ExplanationVisible = false;
            qv.Refresh2();
            btnNext.Enabled = true;
            lbDone.Text = "已答 " + done + " / " + _paper.Length;
            if (sheet != null) sheet.Refresh2();
        }

        private void CompletePractice()
        {
            DoSubmit(false);
            if (!SkipCameraForAutomatedTests)
            {
                MessageBox.Show(
                    _errorProneMode
                        ? "本轮易错精练已完成，答错的题权重会自动提高，下一轮更容易再抽到。"
                        : (_wrongPracticeMode
                            ? "本轮错题练习已全部完成，可查看正确率和错题回顾。"
                            : "本轮刷题已全部完成，可查看本次正确率。"),
                    _errorProneMode ? "易错精练完成"
                        : (_wrongPracticeMode ? "错题练习完成" : "刷题完成"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        private void Go(int i)
        {
            if (_paper == null || i < 0 || i >= _paper.Length) return;
            _cur = i;
            _practiceAnswered = false;
            _pendingOption = -1;
            if (btnNext != null) btnNext.Enabled = false;
            RenderQ();
        }

        /* ================= 交卷 ================= */
        private void ConfirmSubmit()
        {
            int undone = 0;
            List<int> list = new List<int>();
            for (int i = 0; i < _paper.Length; i++)
                if (_answers[i] < 0) { undone++; if (list.Count < 20) list.Add(i + 1); }
            string body = "本场考试共 " + _paper.Length + " 题，已作答 " +
                          (_paper.Length - undone) + " 题。\n\n";
            if (undone > 0)
                body += "尚未作答 " + undone + " 题：" + string.Join("、", list.Select(x => x.ToString()).ToArray()) +
                        (undone > 20 ? " …等" : "") + "\n\n";
            else
                body += "全部题目均已作答。\n\n";
            body += "交卷后本场考试结束，不能再修改答案。是否确认交卷？";

            if (SkipCameraForAutomatedTests ||
                MessageBox.Show(body, "确认交卷", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                DoSubmit(false);
        }

        private void DoSubmit(bool auto)
        {
            if (!pExam.Visible) return;
            if (monitorWatchdog != null) monitorWatchdog.Stop();
            // 交卷后监控助手不再有用：发 stop 并释放进程，避免带着 OpenCV
            // 与两个 ONNX 模型的 Python 进程一直常驻到关窗。
            StopAndReleaseMonitor();
            _examPaused = false;
            if (pMonitorPause != null) pMonitorPause.Visible = false;
            AppendMonitorLog("STOP\t" + (auto ? "时间到自动交卷" : "考生确认交卷") +
                             "\t抓拍=" + _snapshotCount +
                             "\t中断=" + _absenceCount +
                             "\t身份预警=" + _identityWarningCount);
            if (timerClock != null)
            {
                timerClock.Stop();
                timerClock.Dispose();
                timerClock = null;
            }
            _clock.Stop();
            _submitTime = DateTime.Now;
            _usedSec = _practiceMode
                ? Math.Max(0, _clock.ElapsedSeconds)
                : Math.Min(ExamClock.DurationSeconds, Math.Max(0, _clock.ElapsedSeconds));

            int j = 0, s = 0;
            _wrongIdx.Clear();
            for (int i = 0; i < _paper.Length; i++)
            {
                bool ok = ExamLogic.IsCorrect(_paper[i], _answers[i]);
                if (ok) { if (_paper[i].IsJudge) j++; else s++; }
                else _wrongIdx.Add(i);
            }
            _jScore = j; _sScore = s; _score = j + s;

            _currentAttempt = new ExamAttemptRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                ExamNo = _examNo ?? "",
                Name = DisplayCandidateName(),
                MaskedId = MaskId(tbId.Text.Trim().ToUpper()),
                Mode = _errorProneMode ? "易错题精练"
                    : (_wrongPracticeMode ? "我的错题" : (_practiceMode ? "普通刷题" : "考试模式")),
                StartedAt = _startedAt,
                SubmittedAt = _submitTime,
                UsedSeconds = _usedSec,
                Score = _score,
                TotalQuestions = _paper.Length,
                JudgeScore = _jScore,
                SingleScore = _sScore,
                WrongCount = _wrongIdx.Count,
                UnansweredCount = _answers.Count(answer => answer < 0),
                Passed = !_practiceMode && _score >= 80,
                CameraEnabled = _cameraEnabled,
                SnapshotCount = _snapshotCount,
                AbsenceCount = _absenceCount,
                IdentityWarningCount = _identityWarningCount
            };
            foreach (int index in _wrongIdx)
            {
                _currentAttempt.WrongQuestions.Add(ExamHistoryStore.CreateWrongRecord(
                    _paper[index], index + 1, _answers[index], _examNo, _submitTime));
            }

            // 本轮完成后清除断点，累计正确率与「越错越练」权重保留。
            if (_errorProneMode && _errorProneProgress != null)
            {
                ErrorProneProgressStore.ClearRound(_errorProneProgress);
                try { ErrorProneProgressStore.Save(_errorProneProgress); }
                catch { /* 统计未落盘不影响成绩页与错题本 */ }
            }
            else if (_practiceMode && !_wrongPracticeMode && _practiceProgress != null)
            {
                PracticeProgressStore.ClearRound(_practiceProgress);
                try { PracticeProgressStore.Save(_practiceProgress); }
                catch { /* 统计未落盘不影响成绩页与错题本 */ }
            }

            RenderResult();
            _currentAttempt.PhotoPaths.AddRange(_reportPhotos.Select(item => item.Path));
            try
            {
                ExamHistoryStore.Save(_currentAttempt);
            }
            catch (Exception saveError)
            {
                // 成绩页照常展示，但必须明确告知持久化失败，不能静默吞掉。
                if (lbDesc != null)
                {
                    lbDesc.ForeColor = C.Bad;
                    lbDesc.Text += "\n⚠ 本场成绩未能写入本机历史：" + saveError.Message;
                }
                MessageBox.Show(
                    "成绩保存失败，本场不会出现在考试记录 / 错题本中：\n" +
                    saveError.Message + "\n\n成绩页仍可查看，可重启程序后再试。",
                    "记录保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            ShowPage("result");
            if (auto) MessageBox.Show("考试时间到，系统已自动交卷。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /* ================= 4. 成绩 ================= */
        private Panel resultCard;
        private Label lbScore, lbVerdict, lbDesc, lbStatJ, lbStatS, lbStatR, lbStatW;
        private Label lbStatJCap, lbStatSCap;
        private TextBox rtWrong;
        private Label lbReviewTitle;
        private FlatBtn btnExportWrong;

        private void BuildResult()
        {
            pResult = new Panel { Dock = DockStyle.Fill, BackColor = C.Bg, Visible = false, AutoScroll = true };
            Controls.Add(pResult);

            resultCard = new Panel { Width = 980, Height = 300, BackColor = Color.White, Location = new Point(20, 26) };
            pResult.Controls.Add(resultCard);
            pResult.Resize += (s, e) => resultCard.Left = Math.Max(20, (pResult.ClientSize.Width - resultCard.Width) / 2);

            ScoreRing ring = new ScoreRing { Location = new Point(26, 26), Size = new Size(150, 150) };
            resultCard.Controls.Add(ring);
            ring.Tag = 0;

            lbScore = new Label { Text = "0", Font = new Font("Microsoft YaHei UI", 26f, FontStyle.Bold), ForeColor = C.Navy, AutoSize = true, Location = new Point(76, 62), BackColor = Color.White };
            resultCard.Controls.Add(lbScore);
            lbScore.BringToFront();
            lbScore.Visible = false;

            lbVerdict = new Label { Text = "合　格", Font = new Font("Microsoft YaHei UI", 20f, FontStyle.Bold), ForeColor = C.Ok, AutoSize = true, Location = new Point(206, 42) };
            resultCard.Controls.Add(lbVerdict);
            lbDesc = new Label { Text = "", Font = new Font("Microsoft YaHei UI", 10f), ForeColor = Color.FromArgb(74, 93, 112), Location = new Point(208, 96), Size = new Size(740, 52) };
            resultCard.Controls.Add(lbDesc);

            lbStatJ = AddStat(resultCard, 206, "判断题", out lbStatJCap);
            lbStatS = AddStat(resultCard, 306, "单选题", out lbStatSCap);
            lbStatR = AddStat(resultCard, 406, "答对题数");
            lbStatW = AddStat(resultCard, 506, "答错或未答");

            lbMonitorStat = new Label
            {
                Text = "监考记录：—",
                Location = new Point(206, 210),
                Size = new Size(740, 26),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = C.Muted
            };
            resultCard.Controls.Add(lbMonitorStat);

            btnMonitorRecords = new FlatBtn
            {
                Text = "查看抓拍记录",
                Size = new Size(130, 40),
                Outline = true,
                Location = new Point(350, 246)
            };
            btnMonitorRecords.Click += (s, e) => OpenMonitorRecordFolder();
            resultCard.Controls.Add(btnMonitorRecords);

            FlatBtn btnBackHome = new FlatBtn
            {
                Name = "BackHomeButton",
                Text = "返回首页",
                Size = new Size(130, 40),
                Outline = true,
                Location = new Point(490, 246)
            };
            btnBackHome.Click += (s, e) => ReturnToEntry();
            resultCard.Controls.Add(btnBackHome);

            FlatBtn bp = new FlatBtn { Text = "打印模拟成绩单", Size = new Size(130, 40), Outline = true };
            bp.Location = new Point(630, 246);
            bp.Click += (s, e) => PrintCert();
            resultCard.Controls.Add(bp);

            FlatBtn br = new FlatBtn { Text = "再练一套", Size = new Size(150, 40) };
            br.Location = new Point(770, 246);
            br.Click += (s, e) => RestartSameMode();
            resultCard.Controls.Add(br);

            evidenceCard = new Panel
            {
                Width = 980,
                Height = 240,
                BackColor = Color.White,
                Location = new Point(20, 342),
                Visible = false
            };
            pResult.Controls.Add(evidenceCard);
            evidenceTitle = new Label
            {
                Text = "考中随机抓拍核验",
                Location = new Point(20, 12),
                Size = new Size(940, 24),
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
                ForeColor = C.Navy
            };
            evidenceCard.Controls.Add(evidenceTitle);
            evidenceStrip = new EvidencePhotoStrip
            {
                Location = new Point(20, 40),
                Size = new Size(940, 184)
            };
            evidenceCard.Controls.Add(evidenceStrip);

            lbReviewTitle = new Label { Text = "错题回顾与答案对照", Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold), ForeColor = C.Navy, AutoSize = true };
            pResult.Controls.Add(lbReviewTitle);
            btnExportWrong = new FlatBtn
            {
                Text = "导出本场错题",
                Size = new Size(132, 32),
                Outline = true,
                Radius = 6
            };
            btnExportWrong.Click += (s, e) => ExportCurrentWrongQuestions();
            pResult.Controls.Add(btnExportWrong);

            rtWrong = new TextBox
            {
                ReadOnly = true,
                Multiline = true,
                WordWrap = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5f),
                ScrollBars = ScrollBars.Vertical
            };
            pResult.Controls.Add(rtWrong);

            pResult.Resize += (s, e) =>
            {
                LayoutResultSections();
            };
        }

        private Label AddStat(Panel host, int x, string caption)
        {
            Label ignored;
            return AddStat(host, x, caption, out ignored);
        }

        private Label AddStat(Panel host, int x, string caption, out Label captionLabel)
        {
            Label v = new Label { Text = "0", Font = new Font("Microsoft YaHei UI", 17f, FontStyle.Bold), ForeColor = C.Navy, AutoSize = true, Location = new Point(x, 152) };
            Label c = new Label { Text = caption, Font = new Font("Microsoft YaHei UI", 8.5f), ForeColor = C.Muted, AutoSize = true, Location = new Point(x, 190) };
            host.Controls.Add(v); host.Controls.Add(c);
            captionLabel = c;
            return v;
        }

        private List<EvidencePhotoEntry> SelectReportPhotos(out int availableCount)
        {
            availableCount = 0;
            List<EvidencePhotoEntry> selected = new List<EvidencePhotoEntry>();
            if (!_cameraEnabled || _practiceMode ||
                string.IsNullOrEmpty(_monitorRecordDir) ||
                !Directory.Exists(_monitorRecordDir))
                return selected;

            try
            {
                List<FileInfo> files = Directory.GetFiles(_monitorRecordDir, "*.jpg", SearchOption.TopDirectoryOnly)
                    .Select(path => new FileInfo(path))
                    .Where(file => file.Exists && file.Length > 0)
                    .ToList();
                availableCount = files.Count;

                // Fisher-Yates keeps the report choice unbiased and stable for
                // both the on-screen report and the print preview.
                for (int i = files.Count - 1; i > 0; i--)
                {
                    int j = _rnd.Next(i + 1);
                    FileInfo temp = files[i];
                    files[i] = files[j];
                    files[j] = temp;
                }

                foreach (FileInfo file in files.Take(3))
                {
                    selected.Add(new EvidencePhotoEntry
                    {
                        Path = file.FullName,
                        CapturedAt = file.LastWriteTime
                    });
                }
            }
            catch
            {
                availableCount = 0;
                selected.Clear();
            }
            return selected;
        }

        private void LayoutResultSections()
        {
            if (resultCard == null || evidenceCard == null) return;
            evidenceCard.Left = resultCard.Left;
            int reviewTop = evidenceCard.Visible ? 598 : 346;
            lbReviewTitle.Location = new Point(resultCard.Left, reviewTop);
            btnExportWrong.Location = new Point(resultCard.Right - btnExportWrong.Width, reviewTop - 4);
            rtWrong.Location = new Point(resultCard.Left, reviewTop + 30);
            rtWrong.Width = resultCard.Width;
            rtWrong.Height = Math.Max(200, pResult.ClientSize.Height - reviewTop - 54);
        }

        private void RenderResult()
        {
            int total = _paper == null ? 0 : _paper.Length;
            int percent = total == 0 ? 0 : (int)Math.Round(_score * 100.0 / total);
            bool pass = !_practiceMode && _score >= 80;
            lbDesc.ForeColor = Color.FromArgb(74, 93, 112);
            lbScore.Text = (_practiceMode ? percent : _score).ToString();
            if (_practiceMode)
            {
                if (_errorProneMode)
                {
                    lbVerdict.Text = "易错精练完成";
                    lbVerdict.ForeColor = C.Navy;
                    string summary = "";
                    if (_errorProneProgress != null)
                    {
                        int answered = _errorProneProgress.TotalAnswered;
                        int correct = _errorProneProgress.TotalCorrect;
                        int overall = answered == 0 ? 0 :
                            (int)Math.Round(correct * 100.0 / answered);
                        int mastered = _errorProneProgress.Stats.Values.Count(
                            value => value != null && value.Seen > 0 && value.Wrong == 0);
                        summary = "　累计已练 " + answered + " 题次，累计正确率 " +
                                  overall + "%，一次就答对 " + mastered + " 题。";
                    }
                    lbDesc.Text = "本轮易错精练共 " + total + " 题，答对 " + _score +
                                  " 题，正确率 " + percent + "%。" + summary +
                                  " 答错的题权重会自动提高，下一轮更容易再抽到。";
                }
                else
                {
                    lbVerdict.Text = _wrongPracticeMode ? "错题练习完成" : "刷题完成";
                    lbVerdict.ForeColor = C.Navy;
                    lbDesc.Text = (_wrongPracticeMode ? "本轮我的错题" : "本轮刷题") +
                                  "共完成 " + total + " 题，答对 " + _score +
                                  " 题，正确率 " + percent + "%。下方可查看本轮错题与正确答案。";
                }
            }
            else
            {
                lbVerdict.Text = pass ? "模拟合格" : "模拟不合格";
                lbVerdict.ForeColor = pass ? C.Ok : C.Bad;
                lbDesc.Text = pass
                    ? "本次模拟达到 80 分合格线，结果仅供练习自测，不代表官方考试结论。用时 " + (_usedSec / 60) + " 分 " + (_usedSec % 60) + " 秒。"
                    : "本次模拟未达到 80 分合格线，结果仅供练习自测。建议对照错题复习后点击“再练一套”。用时 " + (_usedSec / 60) + " 分 " + (_usedSec % 60) + " 秒。";
            }
            lbStatJ.Text = _jScore.ToString();
            lbStatS.Text = _sScore.ToString();
            lbStatR.Text = _score.ToString();
            lbStatW.Text = Math.Max(0, total - _score).ToString();
            lbStatJCap.Text = "判断题 / " + (_paper == null ? 0 : _paper.Count(item => item.IsJudge));
            lbStatSCap.Text = "单选题 / " + (_paper == null ? 0 : _paper.Count(item => !item.IsJudge));
            lbMonitorStat.Text = _cameraEnabled && !string.IsNullOrEmpty(_monitorRecordDir)
                ? "监考记录：随机抓拍 " + _snapshotCount + " 张 · 离开中断 " + _absenceCount +
                  " 次 · 身份相似度预警 " + _identityWarningCount + " 次"
                : "本次未启用摄像头监控";
            btnMonitorRecords.Enabled =
                !string.IsNullOrEmpty(_monitorRecordDir) && Directory.Exists(_monitorRecordDir);

            int availablePhotos;
            _reportPhotos.Clear();
            _reportPhotos.AddRange(SelectReportPhotos(out availablePhotos));
            bool showEvidence = _cameraEnabled && !_practiceMode;
            evidenceCard.Visible = showEvidence;
            if (showEvidence)
            {
                evidenceTitle.Text = _reportPhotos.Count > 0
                    ? "考中随机抓拍核验（本场抓拍 " + availablePhotos + " 张，随机抽取 " +
                      _reportPhotos.Count + " 张）"
                    : "考中随机抓拍核验（本场未形成可展示抓拍）";
                evidenceStrip.SetPhotos(_reportPhotos);
            }
            else
            {
                evidenceTitle.Text = "考中随机抓拍核验";
                evidenceStrip.SetPhotos(new List<EvidencePhotoEntry>());
            }
            LayoutResultSections();

            foreach (Control c in resultCard.Controls)
            {
                ScoreRing r = c as ScoreRing;
                if (r != null) { r.Value = _practiceMode ? percent : _score; r.Pass = _practiceMode || pass; r.Invalidate(); }
            }

            StringBuilder sb = new StringBuilder();
            lbReviewTitle.Text = "错题回顾与答案对照（共 " + _wrongIdx.Count + " 题）";
            btnExportWrong.Visible = _wrongIdx.Count > 0;
            if (_wrongIdx.Count == 0) sb.AppendLine("本场全部答对，无错题。");
            foreach (int i in _wrongIdx)
            {
                Item it = _paper[i];
                sb.AppendLine((i + 1) + ". " + it.Text);
                for (int k = 0; k < it.Options.Length; k++)
                {
                    if (it.IsJudge) sb.AppendLine("    " + (k == 0 ? "正确" : "错误"));
                    else sb.AppendLine("    " + (char)('A' + k) + ". " + it.Options[k]);
                }
                string mine = ExamLogic.FormatAnswer(it, _answers[i]);
                string real = ExamLogic.FormatAnswer(it, it.Answer);
                sb.AppendLine("    你的答案：" + mine + "　|　正确答案：" + real);
                string explanation = ExamLogic.BuildExplanationText(it);
                if (!string.IsNullOrEmpty(explanation))
                    sb.AppendLine("    " + explanation.Replace("\n", "\n    "));
                sb.AppendLine();
            }
            rtWrong.Text = sb.ToString();
        }

        // 交卷 / 返回首页后彻底释放监控助手：Python 进程、摄像头句柄与
        // 上一位考生的人脸基准都不应跨越场次保留。
        private void StopAndReleaseMonitor()
        {
            MonitorClient client = _monitorClient;
            _monitorClient = null;
            if (client == null) return;
            try { client.StopMonitoring(); }
            catch { }
            try { client.Dispose(); }
            catch { }
        }

        private void ResetSessionForNewAttempt()
        {
            StopAndReleaseMonitor();
            if (timerClock != null)
            {
                timerClock.Stop();
                timerClock.Dispose();
                timerClock = null;
            }
            if (monitorWatchdog != null) monitorWatchdog.Stop();
            _clock.Stop();
            _examPaused = false;
            _resumingMonitor = false;
            _awaitingFirstMonitorFrame = false;
            if (pMonitorPause != null) pMonitorPause.Visible = false;
            _monitorRecordDir = "";
            _reportPhotos.Clear();
            _snapshotCount = 0;
            _absenceCount = 0;
            _identityWarningCount = 0;
            _lastLogLine = null;
            _logSuppressedCount = 0;
            faceOK = false;
            if (faceBox != null)
            {
                faceBox.State = FaceBox.FaceState.Idle;
                faceBox.Preview = null;
            }
            if (faceBar != null) faceBar.Value = 0;
            if (lbFaceState != null)
            {
                lbFaceState.Text = "人脸识别身份核验　请正对摄像头并确保光线充足";
                lbFaceState.ForeColor = Color.FromArgb(52, 69, 87);
            }
            if (cbAgree != null) cbAgree.Checked = false;
            if (btnStart != null) btnStart.Enabled = false;
            GenerateExamNo();
            // 新客户端 = 新的 Python 进程 = 空的入场人脸基准。
            _monitorClient = CreateMonitorClient();
            if (cbCamera != null) SetCameraMonitoringEnabled(cbCamera.Checked);
            else UpdateEntryModeUi();
            ShowPage("entry");
        }

        private void ReturnHomeFromQuestion()
        {
            if (pExam == null || !pExam.Visible) return;
            string prompt;
            if (!_practiceMode)
                prompt = "返回主页将放弃本场模拟考试，当前作答不会生成成绩记录。\n\n确定返回吗？";
            else if (_wrongPracticeMode)
                prompt = "返回主页将结束本轮“我的错题”，历史错题记录不会删除。\n\n确定返回吗？";
            else
                prompt = "返回主页？已作答内容与练习进度已自动保存，下次可继续本轮。\n\n确定返回吗？";
            if (!SkipCameraForAutomatedTests &&
                MessageBox.Show(prompt, "返回主页", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            if (!_practiceMode) AbandonExamOnExit();
            ResetSessionForNewAttempt();
        }

        private void AbandonPausedExam()
        {
            if (pExam == null || !pExam.Visible) return;
            if (!SkipCameraForAutomatedTests &&
                MessageBox.Show(
                    "当前答题计时已暂停。返回首页将放弃本场模拟考试，且不会生成成绩记录。\n\n确定放弃本场吗？",
                    "放弃本场考试",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            AbandonExamOnExit();
            ResetSessionForNewAttempt();
        }

        // 成绩页「返回首页」：完整重置，允许换模式、改名、改摄像头开关。
        private void ReturnToEntry()
        {
            ResetSessionForNewAttempt();
        }

        // 成绩页「再练一套」：练习模式可直接重开；考试模式必须重新走
        // 考生须知、身份信息与人脸核验，不能沿用上一场的核验结果。
        private void RestartSameMode()
        {
            string prompt = _errorProneMode
                ? "将按「越错越练」重新抽取一轮易错题，确认继续？"
                : (_wrongPracticeMode
                    ? "将重新加载历史错题并开始新一轮错题练习，确认继续？"
                    : (_practiceMode
                        ? "将按当前掌握状态重新生成完整题量的刷题卷，确认继续？"
                        : "开始新一场模拟考试需要重新确认考生须知与身份核验，确认返回入场页？"));
            if (MessageBox.Show(prompt, Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
                return;
            ResetSessionForNewAttempt();
            if (_practiceMode)
                StartExam();
            else
                MessageBox.Show(
                    "已回到入场页。请确认考生信息并重新完成人脸核验后再开始新一场。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OpenMonitorRecordFolder()
        {
            if (string.IsNullOrEmpty(_monitorRecordDir) || !Directory.Exists(_monitorRecordDir))
            {
                MessageBox.Show("本场考试没有可查看的监控记录。", Text);
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + _monitorRecordDir + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开监控记录目录：\n" + ex.Message, Text);
            }
        }

        private void ExportCurrentWrongQuestions()
        {
            if (_currentAttempt == null || _currentAttempt.WrongQuestions.Count == 0)
            {
                MessageBox.Show("本场没有可导出的错题。", Text);
                return;
            }
            using (SaveFileDialog dialog = new SaveFileDialog
            {
                Title = "导出本场错题",
                Filter = "文本文件 (*.txt)|*.txt|CSV 表格 (*.csv)|*.csv",
                FileName = "低压电工错题_" + _submitTime.ToString("yyyyMMdd_HHmmss")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ExamHistoryStore.ExportWrongQuestions(
                        _currentAttempt.WrongQuestions,
                        dialog.FileName,
                        "错题导出 · " + _currentAttempt.Mode + " · " + _examNo);
                    MessageBox.Show("错题已导出：\n" + dialog.FileName, Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出失败：\n" + ex.Message, Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        /* ================= 打印成绩单 ================= */
        private void PrintCert()
        {
            // 未安装打印机 / 打印子系统异常时不能让未处理异常打断成绩页。
            try
            {
                using (PrintDocument doc = new PrintDocument())
                using (PrintPreviewDialog dlg = new PrintPreviewDialog
                {
                    Document = doc,
                    Width = 900,
                    Height = 720,
                    Text = "模拟成绩单预览"
                })
                {
                    doc.DocumentName = "低压电工作业理论模拟考试成绩单";
                    doc.PrintPage += (s, e) => DrawCert(e.Graphics);
                    dlg.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "无法打开打印预览，请检查是否已安装打印机或 PDF 虚拟打印机。\n\n" +
                    ex.Message,
                    "打印不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void DrawCert(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = 60, y = 50, w = 690;
            using (Font fTitle = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold))
            using (Font fSub = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold))
            using (Font fCell = new Font("Microsoft YaHei UI", 9.5f))
            using (Font fSmall = new Font("Microsoft YaHei UI", 8f))
            using (Font fScoreLabel = new Font("Microsoft YaHei UI", 12f))
            using (Font fScore = new Font("Microsoft YaHei UI", 24f, FontStyle.Bold))
            using (Font fSign = new Font("Microsoft YaHei UI", 10f))
            using (Pen frame = new Pen(C.Navy, 2))
            using (SolidBrush navy = new SolidBrush(C.Navy))
            using (SolidBrush black = new SolidBrush(Color.Black))
            using (SolidBrush muted = new SolidBrush(C.Muted))
            using (SolidBrush cellText = new SolidBrush(Color.FromArgb(40, 56, 72)))
            using (SolidBrush labelBack = new SolidBrush(Color.FromArgb(238, 243, 248)))
            using (Pen grid = new Pen(Color.FromArgb(150, 165, 182)))
            using (StringFormat center = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            })
            {
                g.DrawRectangle(frame, x, y, w, 900);
                g.DrawString("低压电工作业理论模拟考试", fTitle, navy, x + w / 2 - 155, y + 24);
                g.DrawString("模拟练习成绩单 · 非正式证明", fSub, navy, x + w / 2 - 92, y + 58);
                g.DrawLine(frame, x + 20, y + 92, x + w - 20, y + 92);

                int total = _paper == null ? 0 : _paper.Length;
                int judgeTotal = _paper == null ? 0 : _paper.Count(item => item.IsJudge);
                int singleTotal = total - judgeTotal;
                string structure = "判断题 " + judgeTotal + " + 单选题 " + singleTotal;
                string totalLabel = _practiceMode
                    ? "共 " + total + " 题"
                    : "100 分（模拟合格线 80 分）";
                string conclusion = _errorProneMode
                    ? "易错题精练完成"
                    : (_wrongPracticeMode ? "我的错题完成"
                        : (_practiceMode ? "普通刷题完成" : (_score >= 80 ? "模拟合格" : "模拟不合格")));
                string[,] rows =
                {
                    { "姓　　名", DisplayCandidateName(), "身份证号", MaskId(tbId.Text.Trim()) },
                    { "模拟准考证号", _examNo ?? "—", "模拟项目", "低压电工作业" },
                    { "模拟科目", "理论练习（" + structure + "）", "作答方式", "计算机模拟" },
                    { "交卷时间", _submitTime.ToString("yyyy-MM-dd HH:mm:ss"), "考试用时", (_usedSec / 60) + " 分 " + (_usedSec % 60) + " 秒" },
                    { "卷面总分", totalLabel, "模拟结论", conclusion },
                    { "随机抓拍", _snapshotCount + " 张", "离开画面中断", _absenceCount + " 次" },
                    { "身份相似度预警", _identityWarningCount + " 次", "监控记录", "本机私有目录" },
                };

                float ty = y + 112, rh = 46, cellW = (w - 40) / 4;
                for (int r = 0; r < rows.GetLength(0); r++)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        RectangleF cell = new RectangleF(x + 20 + c * cellW, ty + r * rh, cellW, rh);
                        if (c % 2 == 0) g.FillRectangle(labelBack, cell);
                        g.DrawRectangle(grid, cell.X, cell.Y, cell.Width, cell.Height);
                        g.DrawString(rows[r, c], fCell, cellText, cell, center);
                    }
                }

                float evidenceTop = ty + rows.GetLength(0) * rh + 18;
                g.DrawString("考中随机抓拍核验（从本场记录中随机抽取）", fSub, navy,
                    x + 22, evidenceTop);

                float photoGap = 12;
                float photoLeft = x + 20;
                float photoWidth = (w - 40 - photoGap * 2) / 3;
                float photoHeight = 142;
                float photoTop = evidenceTop + 28;
                for (int i = 0; i < 3; i++)
                {
                    RectangleF card = new RectangleF(
                        photoLeft + i * (photoWidth + photoGap), photoTop,
                        photoWidth, photoHeight + 30);
                    g.FillRectangle(labelBack, card);
                    g.DrawRectangle(grid, card.X, card.Y, card.Width, card.Height);

                    EvidencePhotoEntry photo = i < _reportPhotos.Count ? _reportPhotos[i] : null;
                    RectangleF imageArea = new RectangleF(card.X + 6, card.Y + 6,
                        card.Width - 12, photoHeight - 12);
                    using (SolidBrush imageBack = new SolidBrush(Color.FromArgb(232, 238, 245)))
                        g.FillRectangle(imageBack, imageArea);

                    if (photo != null)
                    {
                        bool drewPhoto = false;
                        try
                        {
                            using (FileStream stream = new FileStream(
                                photo.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            using (Image image = Image.FromStream(stream))
                            {
                                float scale = Math.Min(imageArea.Width / image.Width,
                                                       imageArea.Height / image.Height);
                                float drawWidth = image.Width * scale;
                                float drawHeight = image.Height * scale;
                                RectangleF target = new RectangleF(
                                    imageArea.X + (imageArea.Width - drawWidth) / 2,
                                    imageArea.Y + (imageArea.Height - drawHeight) / 2,
                                    drawWidth, drawHeight);
                                g.DrawImage(image, target);
                                drewPhoto = true;
                            }
                        }
                        catch
                        {
                            drewPhoto = false;
                        }
                        if (!drewPhoto)
                            g.DrawString("照片不可读取", fSmall, muted, imageArea, center);

                        g.DrawString("拍摄时间 " + photo.CapturedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                            fSmall, cellText,
                            new RectangleF(card.X + 4, card.Bottom - 26, card.Width - 8, 22),
                            center);
                    }
                    else
                    {
                        g.DrawString("本场无可展示抓拍", fSmall, muted, imageArea, center);
                    }
                }

                float sy = evidenceTop + 218;
                g.DrawString(_practiceMode ? "本轮答对：" : "本次模拟得分：",
                    fScoreLabel, black, x + 24, sy);
                g.DrawString(_practiceMode ? _score + " / " + total : _score.ToString(),
                    fScore, navy, x + 148, sy - 10);
                if (!_practiceMode)
                    g.DrawString("分", fScoreLabel, black, x + 200, sy);

                g.DrawString("随机抓拍仅作为本场模拟流程记录，不作为官方身份核验或监考结论。", fSmall, muted, x + 24, sy + 58);
                g.DrawString("本成绩单由非官方低压电工理论模拟练习系统生成，仅用于考前自测。", fSmall, muted, x + 24, sy + 76);
                g.DrawString("练习者签名：____________　　模拟监考员：____________", fSign, black, x + 40, sy + 136);
                g.DrawString("打印时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), fSmall, muted, x + 24, sy + 186);
            }
        }
    }

    /* ============ 小控件 ============ */
    class ProcessBar : Control
    {
        private int _v;
        public int Value { get { return _v; } set { _v = Math.Max(0, Math.Min(100, value)); Invalidate(); } }
        public ProcessBar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = FlatBtn.Round(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(227, 235, 244)))
                g.FillPath(b, p);
            if (_v > 0)
            {
                int w = Math.Max(Height, Width * _v / 100);
                using (GraphicsPath p2 = FlatBtn.Round(new Rectangle(0, 0, w, Height - 1), Height / 2))
                using (LinearGradientBrush b2 = new LinearGradientBrush(new Rectangle(0, 0, w, Height), Color.FromArgb(37, 176, 107), Color.FromArgb(95, 208, 255), 0f))
                    g.FillPath(b2, p2);
            }
        }
    }

    class EvidencePhotoStrip : Control
    {
        private readonly List<EvidencePhotoEntry> _photos = new List<EvidencePhotoEntry>();
        private readonly List<Bitmap> _images = new List<Bitmap>();
        private readonly Font _timeFont = new Font("Microsoft YaHei UI", 8.5f);
        private readonly Font _emptyFont = new Font("Microsoft YaHei UI", 9.5f);

        public EvidencePhotoStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        public void SetPhotos(List<EvidencePhotoEntry> photos)
        {
            foreach (Bitmap image in _images) image.Dispose();
            _images.Clear();
            _photos.Clear();
            if (photos != null)
            {
                foreach (EvidencePhotoEntry photo in photos.Take(3))
                {
                    _photos.Add(photo);
                    Bitmap bitmap = null;
                    try
                    {
                        using (FileStream stream = new FileStream(
                            photo.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (Image source = Image.FromStream(stream))
                            bitmap = new Bitmap(source);
                    }
                    catch
                    {
                        bitmap = null;
                    }
                    _images.Add(bitmap);
                }
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Bitmap image in _images) image.Dispose();
                _images.Clear();
                _timeFont.Dispose();
                _emptyFont.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.White);
            if (_photos.Count == 0)
            {
                using (StringFormat format = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                })
                using (SolidBrush brush = new SolidBrush(C.Muted))
                    g.DrawString("本场没有可用于成绩单的抓拍照片", _emptyFont, brush,
                        new RectangleF(0, 0, Width, Height), format);
                return;
            }

            const int gap = 12;
            int cardWidth = (Width - gap * 2) / 3;
            for (int i = 0; i < _photos.Count; i++)
            {
                Rectangle card = new Rectangle(i * (cardWidth + gap), 0, cardWidth, Height);
                using (GraphicsPath path = FlatBtn.Round(card, 7))
                using (SolidBrush borderFill = new SolidBrush(Color.FromArgb(248, 251, 254)))
                using (Pen border = new Pen(C.Line))
                {
                    g.FillPath(borderFill, path);
                    g.DrawPath(border, path);
                }

                Rectangle imageArea = new Rectangle(card.X + 7, card.Y + 7,
                    card.Width - 14, card.Height - 38);
                using (SolidBrush photoBack = new SolidBrush(Color.FromArgb(235, 240, 246)))
                    g.FillRectangle(photoBack, imageArea);

                Bitmap image = i < _images.Count ? _images[i] : null;
                if (image != null)
                {
                    float scale = Math.Min((float)imageArea.Width / image.Width,
                                           (float)imageArea.Height / image.Height);
                    int drawWidth = Math.Max(1, (int)(image.Width * scale));
                    int drawHeight = Math.Max(1, (int)(image.Height * scale));
                    Rectangle target = new Rectangle(
                        imageArea.X + (imageArea.Width - drawWidth) / 2,
                        imageArea.Y + (imageArea.Height - drawHeight) / 2,
                        drawWidth, drawHeight);
                    g.DrawImage(image, target);
                }
                else
                {
                    using (StringFormat format = new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center
                    })
                    using (SolidBrush brush = new SolidBrush(C.Muted))
                        g.DrawString("照片不可读取", _emptyFont, brush, imageArea, format);
                }

                string time = "拍摄时间 " + _photos[i].CapturedAt.ToString("yyyy-MM-dd HH:mm:ss");
                using (StringFormat format = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center
                })
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(76, 94, 112)))
                    g.DrawString(time, _timeFont, brush,
                        new RectangleF(card.X + 4, card.Bottom - 30, card.Width - 8, 24), format);
            }
        }
    }

    class FaceBox : Control
    {
        public enum FaceState { Idle, Scanning, Passed }
        private FaceState _state = FaceState.Idle;
        public FaceState State
        {
            get { return _state; }
            set
            {
                if (_state == value) return;
                _state = value;
                if (_state == FaceState.Scanning)
                {
                    _line = 0;
                    _anim.Start();
                }
                else
                {
                    _anim.Stop();
                }
                Invalidate();
            }
        }
        private Timer _anim;
        private int _line;
        private readonly Font _font = new Font("Microsoft YaHei UI", 9f);
        private Bitmap _preview;

        public Bitmap Preview
        {
            get { return _preview; }
            set
            {
                if (_preview != null) _preview.Dispose();
                _preview = value;
                Invalidate();
            }
        }

        public FaceBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(11, 26, 43);
            _anim = new Timer { Interval = 40 };
            _anim.Tick += (s, e) => { _line = (_line + 6) % Math.Max(1, Height); Invalidate(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _anim.Stop();
                _anim.Dispose();
                _font.Dispose();
                if (_preview != null) _preview.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            bool waitingForPreview = _state == FaceState.Scanning && _preview == null;
            using (GraphicsPath p = FlatBtn.Round(r, 8))
            using (SolidBrush b = new SolidBrush(
                _state == FaceState.Passed ? Color.FromArgb(16, 58, 44) :
                (waitingForPreview ? Color.FromArgb(237, 243, 250) : Color.FromArgb(11, 26, 43))))
                g.FillPath(b, p);

            if (_preview != null)
            {
                Rectangle inner = new Rectangle(5, 5, Width - 10, Height - 10);
                float scale = Math.Max((float)inner.Width / _preview.Width,
                                       (float)inner.Height / _preview.Height);
                int drawWidth = (int)(_preview.Width * scale);
                int drawHeight = (int)(_preview.Height * scale);
                Rectangle destination = new Rectangle(
                    inner.X + (inner.Width - drawWidth) / 2,
                    inner.Y + (inner.Height - drawHeight) / 2,
                    drawWidth, drawHeight);
                GraphicsState state = g.Save();
                using (GraphicsPath clip = FlatBtn.Round(inner, 6))
                {
                    g.SetClip(clip);
                    g.DrawImage(_preview, destination);
                }
                g.Restore(state);
            }

            if (_state == FaceState.Scanning)
            {
                using (Pen pen = new Pen(Color.FromArgb(95, 208, 255), 2))
                    g.DrawLine(pen, 6, _line, Width - 6, _line);
            }
            using (Pen pen = new Pen(_state == FaceState.Passed ? C.Ok : Color.FromArgb(60, 110, 160), 2))
            using (GraphicsPath p = FlatBtn.Round(r, 8))
                g.DrawPath(pen, p);

            string txt = _state == FaceState.Passed
                ? "已通过"
                : (waitingForPreview ? "摄像头启动中…" : (_state == FaceState.Scanning ? "识别中" : "未核验"));
            using (StringFormat sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = _preview == null ? StringAlignment.Center : StringAlignment.Far
            })
            using (SolidBrush tb = new SolidBrush(
                _state == FaceState.Passed ? Color.FromArgb(120, 220, 170) :
                (waitingForPreview ? C.Blue : Color.FromArgb(77, 127, 179))))
            {
                if (_preview != null)
                    using (SolidBrush overlay = new SolidBrush(Color.FromArgb(170, 6, 18, 30)))
                        g.FillRectangle(overlay, 5, Height - 24, Width - 10, 19);
                g.DrawString(txt, _font, tb, new RectangleF(5, 5, Width - 10, Height - 10), sf);
            }
        }
    }

    class ScoreRing : Control
    {
        public int Value;
        public bool Pass = true;
        private readonly Font _valueFont = new Font("Microsoft YaHei UI", 26f, FontStyle.Bold);
        public ScoreRing() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.White; }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _valueFont.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Rectangle r = new Rectangle(6, 6, Width - 13, Height - 13);
            using (Pen bg = new Pen(Color.FromArgb(238, 242, 247), 10)) g.DrawArc(bg, r, 0, 360);
            using (Pen fg = new Pen(Pass ? C.Ok : C.Bad, 10)) g.DrawArc(fg, r, -90, (int)(360f * Math.Min(100, Math.Max(0, Value)) / 100f));
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (SolidBrush text = new SolidBrush(Pass ? C.Ok : C.Bad))
                g.DrawString(Value.ToString(), _valueFont, text, ClientRectangle, sf);
        }
    }
}
