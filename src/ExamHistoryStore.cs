using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace LvdgExam
{
    public class WrongQuestionRecord
    {
        public string QuestionKey;
        public bool IsJudge;
        public string Text;
        public string[] Options;
        public int OriginalNumber;
        public int YourAnswer;
        public int CorrectAnswer;
        public string YourAnswerText;
        public string CorrectAnswerText;
        public string ExplanationText;
        public string SourceExamNo;
        public DateTime SourceTime;
        public int WrongTimes = 1;
    }

    public class ExamAttemptRecord
    {
        public int SchemaVersion = 1;
        public string Id;
        public string ExamNo;
        public string Name;
        public string MaskedId;
        public string Mode;
        public DateTime StartedAt;
        public DateTime SubmittedAt;
        public int UsedSeconds;
        public int Score;
        public int TotalQuestions;
        public int JudgeScore;
        public int SingleScore;
        public int WrongCount;
        public int UnansweredCount;
        public bool Passed;
        public bool CameraEnabled;
        public int SnapshotCount;
        public int AbsenceCount;
        public int IdentityWarningCount;
        public List<string> PhotoPaths = new List<string>();
        public List<WrongQuestionRecord> WrongQuestions = new List<WrongQuestionRecord>();
    }

    public static class ExamHistoryStore
    {
        private static readonly JavaScriptSerializer Serializer =
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // 单个错题本最多载入的题量。长期练习会积累上千条错题，
        // 全量载入会拖慢入场并生成超长试卷。
        public const int MaxWrongBookItems = 500;

        public static string RootDirectory
        {
            get { return AppPaths.RecordDirectory; }
        }

        public static ExamAttemptRecord Save(ExamAttemptRecord record)
        {
            if (record == null) throw new ArgumentNullException("record");
            Directory.CreateDirectory(RootDirectory);
            if (string.IsNullOrWhiteSpace(record.Id))
                record.Id = Guid.NewGuid().ToString("N");
            if (record.SubmittedAt == default(DateTime))
                record.SubmittedAt = DateTime.Now;
            if (record.WrongQuestions == null)
                record.WrongQuestions = new List<WrongQuestionRecord>();
            if (record.PhotoPaths == null)
                record.PhotoPaths = new List<string>();

            string baseName = "attempt-" + record.SubmittedAt.ToString("yyyyMMdd-HHmmss") +
                              "-" + record.Id.Substring(0, Math.Min(8, record.Id.Length));
            string target = Path.Combine(RootDirectory, baseName + ".json");
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string json = Serializer.Serialize(record);
            try
            {
                File.WriteAllText(temporary, json, new UTF8Encoding(false));
                // 原子替换，避免崩溃时留下半份 JSON 记录。
                if (File.Exists(target)) File.Replace(temporary, target, null);
                else File.Move(temporary, target);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            return record;
        }

        public static List<ExamAttemptRecord> LoadAll()
        {
            List<ExamAttemptRecord> records = new List<ExamAttemptRecord>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> files = new List<string>();
            AddRecordFiles(files, RootDirectory);
            // 兼容旧版本写在「文档」目录的记录，但测试 / 企业部署通过
            // LVDG_HISTORY_DIR / LVDG_DATA_DIR 指定独立目录时不应混入真实数据。
            bool isolated =
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR")) ||
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LVDG_DATA_DIR"));
            string legacy = AppPaths.LegacyRecordDirectory;
            if (!isolated &&
                !string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(RootDirectory),
                    StringComparison.OrdinalIgnoreCase))
                AddRecordFiles(files, legacy);

            foreach (string path in files)
            {
                try
                {
                    ExamAttemptRecord record = Serializer.Deserialize<ExamAttemptRecord>(
                        File.ReadAllText(path, Encoding.UTF8));
                    if (record == null) continue;
                    if (record.WrongQuestions == null)
                        record.WrongQuestions = new List<WrongQuestionRecord>();
                    if (record.PhotoPaths == null)
                        record.PhotoPaths = new List<string>();
                    // 旧记录没有解析文本：从内嵌解析库按题干补齐。
                    foreach (WrongQuestionRecord wrong in record.WrongQuestions)
                        if (wrong != null && string.IsNullOrEmpty(wrong.ExplanationText))
                            wrong.ExplanationText = EnsureExplanation(wrong);
                    string identity = string.IsNullOrEmpty(record.Id) ? path : record.Id;
                    if (!seen.Add(identity)) continue;
                    records.Add(record);
                }
                catch
                {
                    // A damaged record must not make the rest of the history unusable.
                }
            }
            return records.OrderByDescending(item => item.SubmittedAt).ToList();
        }

        private static void AddRecordFiles(List<string> files, string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
            files.AddRange(Directory.GetFiles(directory, "attempt-*.json",
                SearchOption.TopDirectoryOnly));
        }

        private static string EnsureExplanation(WrongQuestionRecord wrong)
        {
            if (wrong == null) return "";
            if (!string.IsNullOrEmpty(wrong.ExplanationText)) return wrong.ExplanationText;
            QuestionExplanation explanation = ExplanationStore.For(wrong.Text);
            if (explanation == null) return "";
            return ExamLogic.BuildExplanationText(new Item
            {
                IsJudge = wrong.IsJudge,
                Text = wrong.Text,
                Options = wrong.Options,
                Answer = wrong.CorrectAnswer,
                Explanation = explanation
            });
        }

        public static List<WrongQuestionRecord> LoadWrongBook()
        {
            Dictionary<string, WrongQuestionRecord> unique =
                new Dictionary<string, WrongQuestionRecord>(StringComparer.Ordinal);
            foreach (ExamAttemptRecord attempt in LoadAll().OrderBy(item => item.SubmittedAt))
            {
                foreach (WrongQuestionRecord wrong in attempt.WrongQuestions)
                {
                    string key = string.IsNullOrEmpty(wrong.QuestionKey)
                        ? BuildQuestionKey(wrong.IsJudge, wrong.Text)
                        : wrong.QuestionKey;
                    WrongQuestionRecord existing;
                    if (unique.TryGetValue(key, out existing))
                    {
                        existing.WrongTimes++;
                        existing.YourAnswer = wrong.YourAnswer;
                        existing.YourAnswerText = wrong.YourAnswerText;
                        existing.CorrectAnswer = wrong.CorrectAnswer;
                        existing.CorrectAnswerText = wrong.CorrectAnswerText;
                        existing.SourceExamNo = wrong.SourceExamNo;
                        existing.SourceTime = wrong.SourceTime;
                    }
                    else
                    {
                        wrong.QuestionKey = key;
                        unique[key] = wrong;
                    }
                }
            }
            List<WrongQuestionRecord> result = unique.Values
                .OrderByDescending(item => item.SourceTime)
                .ThenBy(item => item.Text)
                .Take(MaxWrongBookItems)
                .ToList();
            foreach (WrongQuestionRecord wrong in result)
                if (wrong != null && string.IsNullOrEmpty(wrong.ExplanationText))
                    wrong.ExplanationText = EnsureExplanation(wrong);
            return result;
        }

        public static WrongQuestionRecord CreateWrongRecord(
            Item item, int originalNumber, int yourAnswer, string examNo, DateTime sourceTime)
        {
            return new WrongQuestionRecord
            {
                QuestionKey = BuildQuestionKey(item.IsJudge, item.Text),
                IsJudge = item.IsJudge,
                Text = item.Text,
                Options = item.Options == null ? new string[0] : (string[])item.Options.Clone(),
                OriginalNumber = originalNumber,
                YourAnswer = yourAnswer,
                CorrectAnswer = item.Answer,
                YourAnswerText = ExamLogic.FormatAnswer(item, yourAnswer),
                CorrectAnswerText = ExamLogic.FormatAnswer(item, item.Answer),
                ExplanationText = ExamLogic.BuildExplanationText(item),
                SourceExamNo = examNo ?? "",
                SourceTime = sourceTime
            };
        }

        public static string BuildQuestionKey(bool isJudge, string text)
        {
            string normalized = (text ?? "").Trim();
            return (isJudge ? "J:" : "S:") + normalized;
        }

        public static void ExportWrongQuestions(
            IEnumerable<WrongQuestionRecord> questions,
            string path,
            string title)
        {
            List<WrongQuestionRecord> list = questions == null
                ? new List<WrongQuestionRecord>()
                : questions.ToList();
            bool csv = string.Equals(Path.GetExtension(path), ".csv",
                StringComparison.OrdinalIgnoreCase);
            string content = csv ? BuildCsv(list) : BuildText(list, title);
            Encoding encoding = csv ? new UTF8Encoding(true) : new UTF8Encoding(false);
            File.WriteAllText(path, content, encoding);
        }

        private static string BuildCsv(List<WrongQuestionRecord> questions)
        {
            StringBuilder output = new StringBuilder();
            output.AppendLine("序号,来源时间,准考证号,题型,题目,选项,你的答案,正确答案,解析");
            for (int i = 0; i < questions.Count; i++)
            {
                WrongQuestionRecord q = questions[i];
                output.Append(i + 1).Append(',')
                    .Append(Csv(q.SourceTime.ToString("yyyy-MM-dd HH:mm:ss"))).Append(',')
                    .Append(Csv(q.SourceExamNo)).Append(',')
                    .Append(Csv(q.IsJudge ? "判断题" : "单项选择题")).Append(',')
                    .Append(Csv(q.Text)).Append(',')
                    .Append(Csv(FormatOptions(q))).Append(',')
                    .Append(Csv(q.YourAnswerText)).Append(',')
                    .Append(Csv(q.CorrectAnswerText)).Append(',')
                    .Append(Csv(string.IsNullOrEmpty(q.ExplanationText)
                        ? EnsureExplanation(q) : q.ExplanationText)).AppendLine();
            }
            return output.ToString();
        }

        private static string BuildText(List<WrongQuestionRecord> questions, string title)
        {
            StringBuilder output = new StringBuilder();
            output.AppendLine(title ?? "低压电工理论模拟考试错题导出");
            output.AppendLine("导出时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            output.AppendLine("错题数量：" + questions.Count);
            output.AppendLine(new string('=', 60));
            output.AppendLine();
            if (questions.Count == 0)
            {
                output.AppendLine("暂无错题。");
                return output.ToString();
            }

            for (int i = 0; i < questions.Count; i++)
            {
                WrongQuestionRecord q = questions[i];
                output.AppendLine((i + 1) + ". [" + (q.IsJudge ? "判断题" : "单项选择题") + "] " + q.Text);
                output.AppendLine("   选项：" + FormatOptions(q));
                output.AppendLine("   你的答案：" + q.YourAnswerText);
                output.AppendLine("   正确答案：" + q.CorrectAnswerText);
                string explanation = string.IsNullOrEmpty(q.ExplanationText)
                    ? EnsureExplanation(q) : q.ExplanationText;
                if (!string.IsNullOrEmpty(explanation))
                    output.AppendLine("   " + explanation.Replace("\n", "\n   "));
                output.AppendLine("   来源：" + q.SourceExamNo + "  " +
                                  q.SourceTime.ToString("yyyy-MM-dd HH:mm:ss"));
                output.AppendLine();
            }
            return output.ToString();
        }

        private static string FormatOptions(WrongQuestionRecord question)
        {
            if (question.Options == null || question.Options.Length == 0) return "";
            if (question.IsJudge) return string.Join(" / ", question.Options);
            List<string> values = new List<string>();
            for (int i = 0; i < question.Options.Length; i++)
                values.Add(((char)('A' + i)) + ". " + question.Options[i]);
            return string.Join(" | ", values);
        }

        private static string Csv(string value)
        {
            string text = value ?? "";
            // 防止以 = + - @ 开头的题干/答案被 Excel 当成公式执行（CSV 注入）。
            if (text.Length > 0 && "=+-@\t\r\n".IndexOf(text[0]) >= 0)
                text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }
}
