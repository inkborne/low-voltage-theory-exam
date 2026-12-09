using System;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace LvdgExam
{
    // 与界面分离的纯考试规则，便于自动测试和后续维护。
    public static class ExamLogic
    {
        public static bool IsCorrect(Item item, int answer)
        {
            return item != null && answer >= 0 && answer == item.Answer;
        }

        public static string FormatAnswer(Item item, int answer)
        {
            if (answer < 0) return "未作答";
            if (item == null || item.Options == null || answer >= item.Options.Length)
                return "无效答案";

            string value = item.Options[answer] ?? "";
            if (item.IsJudge) return value;
            return ((char)('A' + answer)) + ". " + value;
        }

        // 把一题的解析拼成纯文本，供成绩页错题回顾与错题导出复用。
        public static string BuildExplanationText(Item item)
        {
            QuestionExplanation ex = item == null ? null : item.Explanation;
            if (ex == null) return "";
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(item.Topic))
                sb.Append("【考点 · ").Append(item.Topic).Append("】").AppendLine();
            if (!string.IsNullOrEmpty(item.Trap))
                sb.Append("【为什么容易错】").Append(item.Trap).AppendLine();
            sb.Append("【解析");
            if (!string.IsNullOrEmpty(ex.Point)) sb.Append(" · ").Append(ex.Point);
            sb.Append("】");
            if (!item.IsJudge && ex.Options != null)
            {
                int n = Math.Min(item.Options == null ? 0 : item.Options.Length, ex.Options.Length);
                for (int i = 0; i < n; i++)
                    sb.AppendLine().Append(i < 4 ? ((char)('A' + i)).ToString() : (i + 1).ToString())
                      .Append("　").Append(ex.Options[i] ?? "");
            }
            else
            {
                if (!string.IsNullOrEmpty(ex.Why)) sb.AppendLine().Append(ex.Why);
                if (!string.IsNullOrEmpty(ex.Fix)) sb.AppendLine().Append("正确说法：").Append(ex.Fix);
            }
            return sb.ToString().TrimEnd();
        }
    }

    // 身份信息的纯规则：无论是否启用摄像头都要校验，且证件号一律脱敏后落盘。
    public static class IdentityInfo
    {
        private static readonly Regex IdPattern = new Regex(@"^\d{17}[\dXx]$");
        private static readonly string[] MockSurnames =
        {
            "赵", "钱", "孙", "李", "周", "吴", "郑", "王", "冯", "陈",
            "蒋", "沈", "韩", "杨", "朱", "许", "何", "吕", "施", "张"
        };
        private static readonly string[] MockGivenNames =
        {
            "伟", "芳", "娜", "敏", "静", "丽", "强", "磊", "军", "洋",
            "勇", "艳", "杰", "娟", "涛", "明", "超", "文博", "雨辰", "子涵",
            "浩然", "思远", "嘉怡", "雨桐", "宇航", "欣怡", "梓萱"
        };
        private static readonly string[] MockAreaCodes =
        {
            "110101", "320102", "330106", "370102",
            "420106", "440106", "510107", "610113"
        };

        public static bool IsValidName(string name)
        {
            return !string.IsNullOrWhiteSpace(name);
        }

        public static bool IsValidId(string id)
        {
            return id != null && IdPattern.IsMatch(id.Trim());
        }

        public static string GenerateMockName(Random random)
        {
            Random rnd = random ?? new Random();
            return MockSurnames[rnd.Next(MockSurnames.Length)] +
                   MockGivenNames[rnd.Next(MockGivenNames.Length)];
        }

        public static string GenerateMockId(Random random)
        {
            Random rnd = random ?? new Random();
            string area = MockAreaCodes[rnd.Next(MockAreaCodes.Length)];
            DateTime earliest = new DateTime(1975, 1, 1);
            DateTime latest = new DateTime(2003, 12, 31);
            DateTime birthday = earliest.AddDays(rnd.Next((latest - earliest).Days + 1));
            string body = area + birthday.ToString("yyyyMMdd") +
                          rnd.Next(0, 1000).ToString("000");
            return body + IdCheckDigit(body);
        }

        private static char IdCheckDigit(string body)
        {
            int[] weights = { 7, 9, 10, 5, 8, 4, 2, 1, 6, 3, 7, 9, 10, 5, 8, 4, 2 };
            char[] checks = { '1', '0', 'X', '9', '8', '7', '6', '5', '4', '3', '2' };
            int sum = 0;
            for (int i = 0; i < weights.Length; i++)
                sum += (body[i] - '0') * weights[i];
            return checks[sum % 11];
        }

        public static string MaskId(string id)
        {
            string value = (id ?? "").Trim();
            if (value.Length == 0) return "";
            if (value.Length <= 8) return new string('*', value.Length);
            return value.Substring(0, 4) + new string('*', value.Length - 8) +
                   value.Substring(value.Length - 4);
        }
    }

    // 墙钟计时：以「本段计时起点 + 已累计秒数」计算已用时间。
    // anchor 为 DateTime.MinValue 表示计时被暂停（人脸复检期间）。
    public static class ExamClock
    {
        public const int DurationSeconds = 90 * 60;

        public static int ElapsedSeconds(DateTime anchor, int elapsedBeforePause)
        {
            if (anchor == DateTime.MinValue) return elapsedBeforePause;
            long ticks = DateTime.Now.Ticks - anchor.Ticks;
            if (ticks <= 0) return elapsedBeforePause;
            double seconds = TimeSpan.FromTicks(ticks).TotalSeconds;
            if (seconds >= int.MaxValue) return int.MaxValue;
            return elapsedBeforePause + (int)seconds;
        }

        public static int RemainingSeconds(DateTime anchor, int elapsedBeforePause)
        {
            return DurationSeconds - ElapsedSeconds(anchor, elapsedBeforePause);
        }
    }

    // 单调时钟：不受改系统时间、NTP 校时、休眠唤醒时 DateTime 跳变影响。
    // 主界面计时一律使用此类；ExamClock 仅保留为可直接测试的纯函数。
    public sealed class MonotonicClock
    {
        private readonly Stopwatch _watch = new Stopwatch();
        private int _elapsedBeforePause;
        private bool _paused;

        public bool IsPaused { get { return _paused; } }

        public void Start()
        {
            _elapsedBeforePause = 0;
            _paused = false;
            _watch.Restart();
        }

        public void Pause()
        {
            if (_paused) return;
            // Stop() 不会清零 Elapsed，必须先累加再 Reset，
            // 否则 ElapsedSeconds 会把暂停前的时间重复算一遍。
            _watch.Stop();
            _elapsedBeforePause += (int)_watch.Elapsed.TotalSeconds;
            _watch.Reset();
            _paused = true;
        }

        public void Resume()
        {
            if (!_paused) return;
            _paused = false;
            _watch.Reset();
            _watch.Start();
        }

        public void Stop()
        {
            if (_watch.IsRunning) _watch.Stop();
        }

        public int ElapsedSeconds
        {
            get
            {
                long seconds = _elapsedBeforePause + (long)_watch.Elapsed.TotalSeconds;
                return seconds >= int.MaxValue ? int.MaxValue : (int)Math.Max(0, seconds);
            }
        }

        public int RemainingSeconds(int duration)
        {
            return duration - ElapsedSeconds;
        }
    }
}
