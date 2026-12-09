using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LvdgExam
{
    /* ============ 数据模型 ============ */
    public class QSingle { public string q; public string[] o; public int a; public int Index; }
    public class QJudge { public string q; public int a; public int Index; }
    public class Bank { public QSingle[] singles; public QJudge[] judges; }

    // 题库中少量条目只差空格、全半角标点或末尾句号。界面仍保留原始记录，
    // 但抽题与统计使用归一化指纹，避免同一道题在一轮练习里重复出现。
    public static class QuestionBankDeduplicator
    {
        public static string Key(bool isJudge, string text)
        {
            string normalized = (text ?? "").Normalize(NormalizationForm.FormKC);
            StringBuilder builder = new StringBuilder(normalized.Length);
            foreach (char ch in normalized)
                if (char.IsLetterOrDigit(ch)) builder.Append(ch);
            return (isJudge ? "J:" : "S:") + builder.ToString().ToUpperInvariant();
        }
    }

    public class Item
    {
        public bool IsJudge;
        public string Text;
        public string[] Options;
        public int Answer;
        public QuestionExplanation Explanation;
        // 易错题专项库附加信息；普通题库的题目这些字段为空。
        public string Topic;
        public string Trap;
        public int Level;              // 3/2/1，0 表示非易错专项题
    }

    // 一题的解析。单选题 Options 与选项一一对应；判断题用 Why / Fix。
    public class QuestionExplanation
    {
        public string Point;
        public string[] Options;
        public string Why;
        public string Fix;
    }

    public class ExplanationSingle { public string p; public string[] opts; }
    public class ExplanationJudge { public string p; public string why; public string fix; }
    public class ExplanationBank
    {
        public int version;
        public string note;
        public ExplanationSingle[] singles;
        public ExplanationJudge[] judges;
    }

    public class EvidencePhotoEntry
    {
        public string Path;
        public DateTime CapturedAt;
    }

    /* ============ 配色 ============ */
    static class C
    {
        public static readonly Color Navy = Color.FromArgb(14, 58, 103);
        public static readonly Color Navy2 = Color.FromArgb(22, 75, 128);
        public static readonly Color Bg = Color.FromArgb(242, 245, 249);
        public static readonly Color Line = Color.FromArgb(223, 230, 239);
        public static readonly Color Text = Color.FromArgb(27, 39, 51);
        public static readonly Color Muted = Color.FromArgb(120, 136, 155);
        public static readonly Color Blue = Color.FromArgb(22, 104, 193);
        public static readonly Color Ok = Color.FromArgb(26, 158, 92);
        public static readonly Color Bad = Color.FromArgb(208, 52, 44);
        public static readonly Color Gold = Color.FromArgb(200, 162, 74);
        public static readonly Color Mark = Color.FromArgb(205, 168, 111);
    }

    /* ============ 本机私有数据目录 ============ */
    // 成绩、人脸抓拍、日志都放在当前用户私有目录，避免「文档」被 OneDrive /
    // 企业漫游接管后把人脸照片自动同步到云端。
    static class AppPaths
    {
        public static string LocalRoot
        {
            get
            {
                string overrideDirectory = Environment.GetEnvironmentVariable("LVDG_DATA_DIR");
                if (!string.IsNullOrWhiteSpace(overrideDirectory))
                    return Path.GetFullPath(overrideDirectory);
                string local = Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) return LegacyRoot;
                return Path.Combine(local, "LvdgExam", "Data");
            }
        }

        // 旧版本写入「文档」的数据仍要能读到，但不再往那里写。
        public static string LegacyRoot
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "低压电工模拟考试");
            }
        }

        public static string LegacyRecordDirectory
        {
            get { return Path.Combine(LegacyRoot, "考试记录"); }
        }

        public static string RecordDirectory
        {
            get
            {
                string overrideDirectory = Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR");
                if (!string.IsNullOrWhiteSpace(overrideDirectory))
                    return Path.GetFullPath(overrideDirectory);
                return Path.Combine(LocalRoot, "考试记录");
            }
        }

        public static string MonitorRecordDirectory
        {
            get { return Path.Combine(LocalRoot, "监控记录"); }
        }

        public static string LogDirectory
        {
            get { return Path.Combine(LocalRoot, "日志"); }
        }

        public static void EnsureDirectory(string path)
        {
            if (!string.IsNullOrEmpty(path)) Directory.CreateDirectory(path);
        }
    }

    internal static class EmbeddedDocumentStore
    {
        public static string Load(string suffix, string fallback)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string name = null;
                foreach (string candidate in asm.GetManifestResourceNames())
                    if (candidate.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        name = candidate;
                        break;
                    }
                if (string.IsNullOrEmpty(name)) return fallback ?? "";
                using (Stream stream = asm.GetManifestResourceStream(name))
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch
            {
                return fallback ?? "";
            }
        }
    }

    /* ============ 程序入口 ============ */
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 未处理异常统一落到本机日志，避免后台线程/自绘控件异常直接终结进程。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ReportFatal(e.Exception);
            AppDomain.CurrentDomain.UnhandledException +=
                (s, e) => ReportFatal(e.ExceptionObject as Exception);
            try
            {
                Bank bank = BankLoader.Load();
                if (bank == null || bank.judges == null || bank.judges.Length == 0)
                {
                    MessageBox.Show("题库资源加载失败。", "低压电工作业理论模拟考试系统", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Application.Run(new MainForm(bank));
            }
            catch (Exception ex)
            {
                ReportFatal(ex);
            }
        }

        private static readonly object FatalSync = new object();
        private static DateTime _lastFatalPrompt = DateTime.MinValue;

        private static void ReportFatal(Exception ex)
        {
            string detail = ex == null ? "未知异常" : ex.ToString();
            string logPath = "";
            try
            {
                AppPaths.EnsureDirectory(AppPaths.LogDirectory);
                logPath = Path.Combine(AppPaths.LogDirectory, "error.log");
                File.AppendAllText(logPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                    "\t" + detail + Environment.NewLine + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
                // 日志写入失败时仍要给出可见提示。
            }

            // 每一次异常都要让用户看见：若只在首次提示，之后的异常会被静默吞掉，
            // 界面可能处于半失效状态却继续运行。这里只做短时间窗节流防止刷屏。
            lock (FatalSync)
            {
                DateTime now = DateTime.Now;
                if ((now - _lastFatalPrompt).TotalSeconds < 2) return;
                _lastFatalPrompt = now;
            }
            MessageBox.Show(
                "程序遇到未处理的异常，详细信息已写入本机日志：\n" +
                (string.IsNullOrEmpty(logPath) ? AppPaths.LogDirectory : logPath) + "\n\n" +
                "若异常反复出现，说明当前场次可能已无法正常作答，建议重新启动程序。\n\n" +
                (ex == null ? "" : ex.Message),
                "低压电工作业理论模拟考试系统",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    static class BankLoader
    {
        public static Bank Load()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            string name = null;
            foreach (string n in asm.GetManifestResourceNames())
                if (n.EndsWith("bank.json", StringComparison.OrdinalIgnoreCase)) { name = n; break; }
            if (name == null) return null;
            using (Stream s = asm.GetManifestResourceStream(name))
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            {
                string json = r.ReadToEnd();
                JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                Bank bank = ser.Deserialize<Bank>(json);
                if (bank != null)
                {
                    if (bank.singles != null)
                        for (int i = 0; i < bank.singles.Length; i++)
                            if (bank.singles[i] != null) bank.singles[i].Index = i;
                    if (bank.judges != null)
                        for (int i = 0; i < bank.judges.Length; i++)
                            if (bank.judges[i] != null) bank.judges[i].Index = i;
                    ExplanationStore.Initialize(asm, bank);
                }
                // 易错题专项库与题库一起预加载，失败只影响该专项模式。
                ErrorProneStore.Initialize(asm);
                return bank;
            }
        }
    }

    // 解析单独内嵌为 explanations.json，与题库解耦；按题干文本建立索引，
    // 因此随机抽题、错题重练都能取到同一份解析。
    static class ExplanationStore
    {
        private static readonly object Sync = new object();
        private static Dictionary<string, QuestionExplanation> _map;

        public static int Count
        {
            get { lock (Sync) { return _map == null ? 0 : _map.Count; } }
        }

        public static bool IsAvailable
        {
            get { return Count > 0; }
        }

        public static void Initialize(Assembly asm, Bank bank)
        {
            lock (Sync)
            {
                if (_map != null) return;
                _map = new Dictionary<string, QuestionExplanation>(StringComparer.Ordinal);
                string name = null;
                foreach (string n in asm.GetManifestResourceNames())
                    if (n.EndsWith("explanations.json", StringComparison.OrdinalIgnoreCase))
                    { name = n; break; }
                if (name == null || bank == null) return;
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        ExplanationBank doc = ser.Deserialize<ExplanationBank>(r.ReadToEnd());
                        if (doc == null) return;
                        if (bank.singles != null && doc.singles != null)
                            for (int i = 0; i < bank.singles.Length && i < doc.singles.Length; i++)
                            {
                                ExplanationSingle one = doc.singles[i];
                                if (one == null || bank.singles[i] == null) continue;
                                _map[bank.singles[i].q] = new QuestionExplanation
                                {
                                    Point = one.p,
                                    Options = one.opts ?? new string[0]
                                };
                            }
                        if (bank.judges != null && doc.judges != null)
                            for (int i = 0; i < bank.judges.Length && i < doc.judges.Length; i++)
                            {
                                ExplanationJudge one = doc.judges[i];
                                if (one == null || bank.judges[i] == null) continue;
                                _map[bank.judges[i].q] = new QuestionExplanation
                                {
                                    Point = one.p,
                                    Why = one.why ?? "",
                                    Fix = one.fix ?? ""
                                };
                            }
                    }
                }
                catch
                {
                    // 解析资源缺失或损坏时只影响解析展示，不影响考试主流程。
                }
            }
        }

        public static QuestionExplanation For(string questionText)
        {
            if (string.IsNullOrEmpty(questionText)) return null;
            lock (Sync)
            {
                if (_map == null) return null;
                QuestionExplanation value;
                return _map.TryGetValue(questionText, out value) ? value : null;
            }
        }

        public static void Attach(Item item)
        {
            if (item != null && item.Explanation == null)
                item.Explanation = For(item.Text);
        }
    }

    /* ============ 自绘：圆角按钮 ============ */
    class FlatBtn : Button
    {
        public Color Fill = C.Navy;
        public Color FillHover = C.Navy2;
        public Color TextColor = Color.White;
        public int Radius = 8;
        public bool Outline = false;

        public FlatBtn()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Font = new Font("Microsoft YaHei UI", 10.5f);
            Cursor = Cursors.Hand;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Font != null) Font.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Enabled ? (ClientRectangle.Contains(PointToClient(Cursor.Position)) ? FillHover : Fill) : Color.FromArgb(190, 199, 210);
            using (GraphicsPath p = Round(r, Radius))
            using (SolidBrush b = new SolidBrush(Outline ? Color.White : fill))
            {
                g.FillPath(b, p);
                if (Outline)
                {
                    using (Pen pen = new Pen(C.Line)) g.DrawPath(pen, p);
                }
            }
            TextRenderer.DrawText(g, Text, Font, r, Outline ? C.Navy : TextColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // 监控画面按“铺满并居中裁切”绘制，避免摄像头比例与竖长面板不一致时出现黑边。
    class CoverPictureBox : PictureBox
    {
        public CoverPictureBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Image image = this.Image;
            if (image == null || Width <= 0 || Height <= 0) return;

            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float scale = Math.Max((float)Width / image.Width,
                                   (float)Height / image.Height);
            int drawWidth = Math.Max(Width, (int)Math.Ceiling(image.Width * scale));
            int drawHeight = Math.Max(Height, (int)Math.Ceiling(image.Height * scale));
            Rectangle destination = new Rectangle(
                (Width - drawWidth) / 2,
                (Height - drawHeight) / 2,
                drawWidth,
                drawHeight);
            g.DrawImage(image, destination);
        }
    }


    /* ============ 自绘：答题卡 ============ */
    class AnswerSheet : Control
    {
        public Item[] Paper;
        public int[] Answers;
        public bool[] Flags;
        public int Current;
        public bool JumpEnabled = true;
        // 试卷前 JudgeCount 题为判断题，其后为单选题。考试模式是 70，
        // 易错精练 / 错题刷题按实际题数设置，避免把 50 题的卷子画成两套 70 题分区。
        public int JudgeCount = 70;
        // 固定一页最多绘制 100 格，避免长练习卷把答题卡拉成数米高。
        public const int PageSize = 100;
        public int PageIndex;
        public event EventHandler<int> Jump;
        public event EventHandler PageChanged;

        private const int PadX = 10;
        private int _cellH = 26;
        private int _gap = 6;
        private int _topY = 34;
        private int _secGap = 30;

        public AnswerSheet()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 8.5f);
            DoubleBuffered = true;
        }

        private void UpdateMetrics()
        {
            if (Height < 560)
            {
                _cellH = 20; _gap = 4; _topY = 28; _secGap = 24;
            }
            else if (Height < 610)
            {
                _cellH = 22; _gap = 4; _topY = 30; _secGap = 24;
            }
            else if (Height < 650)
            {
                _cellH = 24; _gap = 5; _topY = 32; _secGap = 24;
            }
            else
            {
                _cellH = 26; _gap = 6; _topY = 34; _secGap = 30;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Font != null) Font.Dispose();
            base.Dispose(disposing);
        }

        private int Columns
        {
            get { return Width >= 340 ? 6 : 5; }
        }

        private int RowsFor(int count)
        {
            return (count + Columns - 1) / Columns;
        }

        public int TotalCells
        {
            get { return Paper == null ? 0 : Paper.Length; }
        }

        public int PageCount
        {
            get { return Math.Max(1, (TotalCells + PageSize - 1) / PageSize); }
        }

        public int PageStart
        {
            get { return Math.Min(TotalCells, Math.Max(0, PageIndex) * PageSize); }
        }

        public int PageEnd
        {
            get { return Math.Min(TotalCells, PageStart + PageSize); }
        }

        public void SetPage(int page)
        {
            int next = Math.Max(0, Math.Min(PageCount - 1, page));
            if (next == PageIndex) return;
            PageIndex = next;
            Invalidate();
            EventHandler handler = PageChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        public void EnsureVisible(int index)
        {
            if (index < 0 || index >= TotalCells) return;
            SetPage(index / PageSize);
        }

        private Rectangle CellRect(int idx)
        {
            int start = PageStart;
            int end = PageEnd;
            if (idx < start || idx >= end) return Rectangle.Empty;
            int split = PageJudgeCount;
            int local = idx - start;
            int grp = local < split ? 0 : 1;
            int i = grp == 0 ? local : local - split;
            int baseY = grp == 0
                ? _topY
                : _topY + RowsFor(split) * (_cellH + _gap) + _secGap;
            int col = i % Columns, row = i / Columns;
            int cw = (Width - PadX * 2 - _gap * (Columns - 1)) / Columns;
            return new Rectangle(PadX + col * (cw + _gap), baseY + row * (_cellH + _gap), cw, _cellH);
        }

        // 当前页内属于“一、判断题”的数量。
        private int PageJudgeCount
        {
            get
            {
                int start = PageStart;
                int end = PageEnd;
                return Math.Min(end, Math.Max(start, JudgeCount)) - start;
            }
        }

        private string Done(int a, int b)
        {
            int n = 0;
            if (Answers == null) return "0";
            int end = Math.Min(b, Math.Min(Answers.Length, PageEnd));
            for (int i = a; i < end; i++) if (Answers[i] >= 0) n++;
            return n.ToString();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UpdateMetrics();
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.White);
            int start = PageStart;
            int end = PageEnd;
            int cells = end - start;
            int split = PageJudgeCount;
            string done1 = Done(start, start + split);
            string done2 = Done(start + split, end);
            int headerY = Math.Max(4, _topY - 24);
            int y2 = _topY + RowsFor(split) * (_cellH + _gap) + 2;

            if (cells <= 0)
            {
                using (SolidBrush muted = new SolidBrush(C.Muted))
                    g.DrawString("暂无题目", Font, muted, PadX, headerY);
                return;
            }

            using (Font bf = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            using (Font f = new Font("Microsoft YaHei UI", 8.5f))
            using (SolidBrush navy = new SolidBrush(C.Navy))
            using (SolidBrush muted = new SolidBrush(C.Muted))
            {
                if (split > 0)
                {
                    g.DrawString("一、判断题（" + (start + 1) + "-" +
                        (start + split) + "）", bf, navy, PadX, headerY);
                    g.DrawString(done1 + "/" + split, f, muted, Width - PadX - 34, headerY);
                }
                if (cells > split)
                {
                    g.DrawString("二、单项选择题（" + (start + split + 1) + "-" +
                        end + "）",
                        bf, navy, PadX, y2);
                    g.DrawString(done2 + "/" + (cells - split), f, muted,
                        Width - PadX - 34, y2);
                }
            }

            for (int i = start; i < end; i++) DrawCell(g, i);
        }

        private void DrawCell(Graphics g, int idx)
        {
            Rectangle r = CellRect(idx);
            bool done = Answers != null && idx < Answers.Length && Answers[idx] >= 0;
            bool flagged = Flags != null && idx < Flags.Length && Flags[idx];
            bool cur = idx == Current;
            Color back = flagged
                ? C.Mark
                : (done ? Color.FromArgb(203, 226, 247) : Color.White);
            Color border = flagged
                ? Color.FromArgb(174, 133, 72)
                : (done ? Color.FromArgb(151, 190, 227) : Color.FromArgb(196, 207, 220));
            using (GraphicsPath p = FlatBtn.Round(r, 5))
            using (SolidBrush b = new SolidBrush(back))
            using (Pen pen = new Pen(border))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            if (cur)
            {
                using (Pen pen = new Pen(C.Blue, 2))
                    g.DrawRectangle(pen, r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3);
            }
            TextRenderer.DrawText(g, (idx + 1).ToString(), Font, r,
                C.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!JumpEnabled)
            {
                base.OnMouseDown(e);
                return;
            }
            UpdateMetrics();
            for (int i = PageStart; i < PageEnd; i++)
            {
                if (CellRect(i).Contains(e.Location))
                {
                    if (Jump != null) Jump(this, i);
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (PageCount > 1)
            {
                SetPage(PageIndex + (e.Delta < 0 ? 1 : -1));
                return;
            }
            base.OnMouseWheel(e);
        }

        public void Refresh2() { Invalidate(); }
    }

    /* ============ 自绘：题目视图 ============ */
    class QuestionView : Control
    {
        public Item Item;
        public int Index;
        public int Selected = -1;
        // 第一次点击只进入待确认状态；再次点击同一选项才写入答案。
        public int Pending = -1;
        public bool Revealed = false;
        // 练习模式允许查看解析；考试模式全程不展开，交卷后才在成绩页回顾。
        public bool ExplanationVisible = false;
        public int AnswerIndex = -1;
        public event EventHandler<int> Pick;

        private int _hover = -1;
        private int _scrollY;
        private int _contentHeight;
        private int _qBottom = 100;
        private Rectangle[] _rects = new Rectangle[0];
        private readonly Font _qFont = new Font("Microsoft YaHei UI", 12f);
        private readonly Font _oFont = new Font("Microsoft YaHei UI", 10.5f);
        private readonly Font _kFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        private readonly Font _eFont = new Font("Microsoft YaHei UI", 9.2f);
        private readonly Font _eHeadFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);

        public QuestionView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            BackColor = Color.White;
            TabStop = true;
        }

        public void Refresh2() { Invalidate(); }
        public void ResetScroll() { _scrollY = 0; Invalidate(); }

        // 供窗体转发滚轮消息；题目视图不获焦点时也能查看长题干。
        public void ApplyWheel(int delta)
        {
            int maxScroll = Math.Max(0, _contentHeight - Height);
            if (maxScroll <= 0) return;
            int next = Math.Max(0, Math.Min(maxScroll, _scrollY - delta));
            if (next == _scrollY) return;
            _scrollY = next;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _qFont.Dispose();
                _oFont.Dispose();
                _kFont.Dispose();
                _eFont.Dispose();
                _eHeadFont.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.White);
            if (Item == null) return;

            int padL = 24, padR = 24;
            int w = Width - padL - padR;
            if (w < 100) return;

            string qtext = (Index + 1) + ". " + (string.IsNullOrEmpty(Item.Text) ? "[题干为空]" : Item.Text);
            using (StringFormat sfq = new StringFormat())
            {
                sfq.FormatFlags = StringFormatFlags.LineLimit;
                SizeF qsz = g.MeasureString(qtext, _qFont, new SizeF(w, 8000));
                RectangleF qr = new RectangleF(padL, 16 - _scrollY, w, Math.Max(qsz.Height + 6, 24));
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(22, 34, 47)))
                    g.DrawString(qtext, _qFont, tb, qr);
                _qBottom = (int)qr.Bottom;
            }

            string[] keys = Item.IsJudge ? new[] { "√", "×" } : new[] { "A", "B", "C", "D" };
            int n = Item.Options == null ? 0 : Item.Options.Length;
            _rects = new Rectangle[n];
            int y = _qBottom + 20;
            for (int i = 0; i < n; i++)
            {
                int textLeft = padL + 22 + 13 + 14;
                int textWidth = Math.Max(80, w - (textLeft - padL) - 16);
                SizeF textSize = g.MeasureString(Item.Options[i] ?? "", _oFont,
                    new SizeF(textWidth, 4000));
                int rowHeight = Math.Max(48, (int)Math.Ceiling(textSize.Height) + 20);
                Rectangle r = new Rectangle(padL, y, w, rowHeight);
                _rects[i] = r;
                bool sel = Selected == i;
                bool pending = !Revealed && Pending == i;
                bool hov = _hover == i;
                bool isAns = Revealed && i == AnswerIndex;
                bool isWrong = Revealed && i == Selected && Selected != AnswerIndex;

                Color back, border;
                if (isAns) { back = Color.FromArgb(240, 251, 245); border = C.Ok; }
                else if (isWrong) { back = Color.FromArgb(253, 242, 241); border = C.Bad; }
                else if (pending) { back = Color.FromArgb(226, 245, 235); border = C.Ok; }
                else
                {
                    back = sel ? Color.FromArgb(239, 246, 255) : Color.White;
                    border = sel ? C.Blue : (hov ? Color.FromArgb(185, 207, 230) : C.Line);
                }
                using (GraphicsPath pth = FlatBtn.Round(r, 8))
                using (SolidBrush b = new SolidBrush(back))
                using (Pen pen = new Pen(border, (sel || pending || isAns || isWrong) ? 2f : 1f))
                {
                    g.FillPath(b, pth);
                    g.DrawPath(pen, pth);
                }
                int cx = r.X + 22, cy = r.Y + r.Height / 2, rad = 13;
                Color kFill = (isAns || pending) ? C.Ok :
                    (isWrong ? C.Bad : (sel ? C.Blue : Color.FromArgb(251, 253, 255)));
                Color kLine = (isAns || pending) ? C.Ok :
                    (isWrong ? C.Bad : (sel ? C.Blue : Color.FromArgb(201, 214, 229)));
                using (SolidBrush kb = new SolidBrush(kFill))
                using (Pen kp = new Pen(kLine))
                {
                    g.FillEllipse(kb, cx - rad, cy - rad, rad * 2, rad * 2);
                    g.DrawEllipse(kp, cx - rad, cy - rad, rad * 2, rad * 2);
                }
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (SolidBrush kb2 = new SolidBrush((sel || pending || isAns || isWrong) ? Color.White : Color.FromArgb(90, 111, 133)))
                    g.DrawString(i < keys.Length ? keys[i] : (i + 1).ToString(),
                        _kFont, kb2, new RectangleF(cx - rad, cy - rad, rad * 2, rad * 2), sf);

                Rectangle tr = new Rectangle(cx + rad + 14, r.Y, r.Width - (cx + rad + 14 - r.X) - 16, r.Height);
                Color textColor = isAns ? Color.FromArgb(20, 120, 70)
                                : (isWrong ? Color.FromArgb(180, 40, 32)
                                : (pending ? Color.FromArgb(18, 112, 70)
                                : (sel ? Color.FromArgb(21, 90, 158) : Color.FromArgb(27, 39, 51))));
                using (StringFormat sfo = new StringFormat { LineAlignment = StringAlignment.Center })
                using (SolidBrush ob = new SolidBrush(textColor))
                    g.DrawString(Item.Options[i] ?? "", _oFont, ob, new RectangleF(tr.X, tr.Y, tr.Width, tr.Height), sfo);

                y += rowHeight + 10;
            }

            if (Revealed && Selected >= 0 && Selected != AnswerIndex)
            {
                using (SolidBrush tb = new SolidBrush(C.Bad))
                    g.DrawString("答错了。正确答案已用绿色标出，请点下方「下一题」继续。", _oFont, tb, padL, y + 2);
                y += 32;
            }

            if (!Revealed && Pending >= 0)
            {
                using (SolidBrush tb = new SolidBrush(C.Ok))
                    g.DrawString("已选择该选项，请再次点击相同选项确认作答。", _oFont, tb, padL, y + 2);
                y += 32;
            }

            if (ExplanationVisible)
                y = DrawExplanation(g, y + 6, padL, w);

            // 所有内容都按 -_scrollY 绘制，因此完整内容高度必须把偏移加回来。
            // 若直接使用视口坐标 y，滚动越深计算出的总高度反而越小，
            // 用户只能滚到真实内容的一半左右。
            _contentHeight = y + _scrollY + 8;
            if (_contentHeight > Height)
            {
                int trackX = Width - 7;
                int trackTop = 10;
                int trackHeight = Math.Max(20, Height - 20);
                int thumbHeight = Math.Max(30, trackHeight * Height / _contentHeight);
                int maxScroll = Math.Max(1, _contentHeight - Height);
                int thumbY = trackTop + (trackHeight - thumbHeight) * _scrollY / maxScroll;
                using (SolidBrush track = new SolidBrush(Color.FromArgb(238, 242, 247)))
                using (SolidBrush thumb = new SolidBrush(Color.FromArgb(174, 191, 210)))
                {
                    g.FillRectangle(track, trackX, trackTop, 4, trackHeight);
                    g.FillRectangle(thumb, trackX, thumbY, 4, thumbHeight);
                }
            }
        }

        // 解析区：单选题逐项说明「为什么对 / 为什么错」，判断题给出依据与正确说法。
        // 高度计入 _contentHeight，长解析可随题目一起滚动。
        private int DrawExplanation(Graphics g, int y, int padL, int w)
        {
            QuestionExplanation ex = Item.Explanation;
            if (ex == null) return y;

            List<string> lines = new List<string>();
            // 0 常规说明 / 1 正确选项（绿） / 2 考点与易错点（橙）
            List<int> tone = new List<int>();
            if (!Item.IsJudge && ex.Options != null)
            {
                int n = Math.Min(Item.Options == null ? 0 : Item.Options.Length, ex.Options.Length);
                for (int i = 0; i < n; i++)
                {
                    string key = i < 4 ? ((char)('A' + i)).ToString() : (i + 1).ToString();
                    lines.Add(key + "　" + (ex.Options[i] ?? ""));
                    tone.Add(i == AnswerIndex ? 1 : 0);
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(ex.Why)) { lines.Add(ex.Why); tone.Add(0); }
                if (!string.IsNullOrEmpty(ex.Fix)) { lines.Add("正确说法：" + ex.Fix); tone.Add(0); }
            }
            // 易错题专项库会带上知识点与「为什么容易错」，置顶显示。
            if (!string.IsNullOrEmpty(Item.Topic))
            {
                string level = Item.Level == 3 ? "高危易错" :
                               (Item.Level == 2 ? "重点易错" :
                               (Item.Level == 1 ? "典型易错" : ""));
                lines.Insert(0, "【考点 · " + Item.Topic + "】" +
                    (string.IsNullOrEmpty(level) ? "" : "　" + level));
                tone.Insert(0, 2);
            }
            if (!string.IsNullOrEmpty(Item.Trap))
            {
                lines.Insert(string.IsNullOrEmpty(Item.Topic) ? 0 : 1,
                    "【为什么容易错】" + Item.Trap);
                tone.Insert(string.IsNullOrEmpty(Item.Topic) ? 0 : 1, 2);
            }
            if (lines.Count == 0) return y;

            const int inner = 12;
            int textW = Math.Max(80, w - inner * 2);
            string head = "题目解析" + (string.IsNullOrEmpty(ex.Point) ? "" : " · " + ex.Point);
            float headH = g.MeasureString(head, _eHeadFont, textW).Height + 4;
            float[] heights = new float[lines.Count];
            float bodyH = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                heights[i] = g.MeasureString(lines[i], _eFont, new SizeF(textW, 4000)).Height + 2;
                bodyH += heights[i] + 4;
            }
            int boxH = (int)Math.Ceiling(headH + bodyH + inner * 2 + 6);
            Rectangle box = new Rectangle(padL, y, w, boxH);
            using (GraphicsPath pth = FlatBtn.Round(box, 8))
            using (SolidBrush back = new SolidBrush(Color.FromArgb(246, 249, 253)))
            using (Pen border = new Pen(Color.FromArgb(210, 224, 239)))
            {
                g.FillPath(back, pth);
                g.DrawPath(border, pth);
            }
            float cy = y + inner;
            using (SolidBrush hb = new SolidBrush(C.Navy))
                g.DrawString(head, _eHeadFont, hb, new RectangleF(padL + inner, cy, textW, headH));
            cy += headH + 4;
            for (int i = 0; i < lines.Count; i++)
            {
                Color color = tone[i] == 1 ? Color.FromArgb(20, 120, 70)
                    : (tone[i] == 2 ? Color.FromArgb(150, 88, 18) : Color.FromArgb(70, 86, 104));
                using (SolidBrush lb = new SolidBrush(color))
                    g.DrawString(lines[i], _eFont, lb,
                        new RectangleF(padL + inner, cy, textW, heights[i]));
                cy += heights[i] + 4;
            }
            return box.Bottom + 10;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover >= 0) { _hover = -1; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // 让题目区域可以获得焦点并直接接收滚轮事件。
            if (CanFocus) Focus();
            int h = HitTest(e.Location);
            if (h >= 0 && Pick != null) Pick(this, h);
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ApplyWheel(e.Delta);
            base.OnMouseWheel(e);
        }

        private int HitTest(Point pt)
        {
            for (int i = 0; i < _rects.Length; i++)
                if (_rects[i].Contains(pt)) return i;
            return -1;
        }
    }
}
