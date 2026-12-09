using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace LvdgExam
{
    /* ============ 易错题专项题库的数据模型 ============ */
    // 字段与 src/error-prone.json 一一对应。题目、答案、解析均来自已复核的
    // bank.json / explanations.json，a 已转换成界面选项语义（判断题 0=正确、1=错误）。
    public class ErrorProneQuestion
    {
        public string id;
        public string kind;
        public int sourceIndex;
        public int rank;
        public int level;              // 3 高危易错 / 2 重点易错 / 1 典型易错
        public int score;
        public string topic;
        public string[] tags;
        public string[] features;
        public string trap;
        public string q;
        public string[] o;
        public int a;
        public int sourceAnswer;
        public string p;
        public string[] opts;          // 单选：逐选项解析
        public string why;             // 判断：判断依据
        public string fix;             // 判断：正确说法
    }

    public class ErrorProneBank
    {
        public int version;
        public int count;
        public string note;
        public string[] criteria;
        public int minScore;
        public ErrorProneQuestion[] questions;
    }

    // 单题的累计练习统计：越常错、越没练过的题，权重越高。
    public class ErrorProneStat
    {
        public int Seen;
        public int Wrong;
        public int Correct;
        public bool LastCorrect;
        public string LastSeen;
    }

    // 断点续刷：轮次题目与作答按题号保存，关闭程序后再进入可接着做。
    public class ErrorProneProgress
    {
        public int SchemaVersion = 2;
        public Dictionary<string, ErrorProneStat> Stats = new Dictionary<string, ErrorProneStat>();
        public List<string> RoundIds = new List<string>();
        public int[] RoundAnswers = new int[0];
        public int RoundIndex;
        public int RoundSize = 50;
        public string StartedAt = "";
        public int CompletedRounds;
        public int TotalAnswered;
        public int TotalCorrect;
        public List<PracticeAnswerLogEntry> AnswerLog = new List<PracticeAnswerLogEntry>();
    }

    /* ============ 专项题库加载 ============ */
    public static class ErrorProneStore
    {
        private const int ExpectedCount = 500;
        private static readonly object Sync = new object();
        private static ErrorProneBank _bank;
        private static Dictionary<string, ErrorProneQuestion> _byId;

        public static bool IsAvailable
        {
            get { lock (Sync) { return _bank != null && _bank.questions != null && _bank.questions.Length > 0; } }
        }

        public static int Count
        {
            get { lock (Sync) { return _bank == null || _bank.questions == null ? 0 : _bank.questions.Length; } }
        }

        public static void Initialize(Assembly asm)
        {
            lock (Sync)
            {
                if (_bank != null) return;
                _bank = new ErrorProneBank { questions = new ErrorProneQuestion[0] };
                _byId = new Dictionary<string, ErrorProneQuestion>(StringComparer.Ordinal);
                if (asm == null) return;
                string name = null;
                foreach (string candidate in asm.GetManifestResourceNames())
                    if (candidate.EndsWith("error-prone.json", StringComparison.OrdinalIgnoreCase))
                    { name = candidate; break; }
                if (name == null) return;
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (StreamReader reader = new StreamReader(s, Encoding.UTF8))
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                        ErrorProneBank doc = ser.Deserialize<ErrorProneBank>(reader.ReadToEnd());
                        if (doc == null || doc.questions == null) return;
                        _bank = doc;
                        foreach (ErrorProneQuestion q in doc.questions)
                            if (q != null && !string.IsNullOrEmpty(q.id)) _byId[q.id] = q;
                    }
                }
                catch
                {
                    // 专项题库缺失/损坏时只影响「易错题精练」入口，考试与刷题主流程照常可用。
                    _bank = new ErrorProneBank { questions = new ErrorProneQuestion[0] };
                    _byId = new Dictionary<string, ErrorProneQuestion>(StringComparer.Ordinal);
                }
            }
        }

        public static ErrorProneQuestion[] Questions
        {
            get { lock (Sync) { return _bank == null ? new ErrorProneQuestion[0] : _bank.questions; } }
        }

        public static ErrorProneQuestion Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (Sync)
            {
                ErrorProneQuestion q;
                return _byId != null && _byId.TryGetValue(id, out q) ? q : null;
            }
        }

        public static Item ToItem(ErrorProneQuestion q)
        {
            if (q == null) return null;
            return new Item
            {
                IsJudge = string.Equals(q.kind, "judge", StringComparison.Ordinal),
                Text = q.q,
                Options = q.o ?? new string[0],
                Answer = q.a,
                Topic = q.topic,
                Trap = q.trap,
                Level = q.level,
                Explanation = new QuestionExplanation
                {
                    Point = q.p ?? "",
                    Options = q.opts ?? new string[0],
                    Why = q.why ?? "",
                    Fix = q.fix ?? ""
                }
            };
        }

        // 结构与内容校验：构建脚本和测试都会调用，防止题库被改坏后静默失效。
        public static List<string> Validate()
        {
            List<string> errors = new List<string>();
            ErrorProneQuestion[] all = Questions;
            if (all.Length != ExpectedCount)
                errors.Add("题数应为 500，实际 " + all.Length);
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> texts = new HashSet<string>(StringComparer.Ordinal);
            int judges = 0, singles = 0;
            foreach (ErrorProneQuestion q in all)
            {
                if (q == null) { errors.Add("存在空题目"); continue; }
                string label = string.IsNullOrEmpty(q.id) ? "?" : q.id;
                if (string.IsNullOrEmpty(q.id) || !ids.Add(q.id))
                    errors.Add(label + " id 为空或重复");
                if (string.IsNullOrWhiteSpace(q.q) || !texts.Add(q.q))
                    errors.Add(label + " 题干为空或重复");
                if (string.IsNullOrWhiteSpace(q.topic) || string.IsNullOrWhiteSpace(q.trap))
                    errors.Add(label + " 缺少知识点或易错原因");
                if (q.score < 3 || q.level < 1 || q.level > 3)
                    errors.Add(label + " 易错分/等级异常");
                if (q.o == null || q.o.Length < 2 || q.o.Any(string.IsNullOrWhiteSpace))
                    errors.Add(label + " 选项异常");
                else if (q.a < 0 || q.a >= q.o.Length)
                    errors.Add(label + " 答案索引越界");
                if (string.Equals(q.kind, "judge", StringComparison.Ordinal))
                {
                    judges++;
                    if (q.o == null || q.o.Length != 2 || q.o[0] != "正确" || q.o[1] != "错误")
                        errors.Add(label + " 判断题选项异常");
                    if (string.IsNullOrWhiteSpace(q.why))
                        errors.Add(label + " 缺少判断依据");
                    if (q.a == 1 && string.IsNullOrWhiteSpace(q.fix))
                        errors.Add(label + " 错误陈述缺少正确说法");
                }
                else if (string.Equals(q.kind, "single", StringComparison.Ordinal))
                {
                    singles++;
                    if (q.opts == null || q.o == null || q.opts.Length != q.o.Length)
                        errors.Add(label + " 逐项解析条数与选项不符");
                    else if (q.opts.Any(string.IsNullOrWhiteSpace))
                        errors.Add(label + " 存在空解析");
                }
                else errors.Add(label + " 题型未知");
            }
            if (judges != 290 || singles != 210)
                errors.Add("题型配额异常：判断 " + judges + " / 单选 " + singles);
            return errors;
        }
    }

    /* ============ 加权抽题 ============ */
    public static class ErrorProneSampler
    {
        public const int DefaultRoundSize = 50;

        // 错得越多、越没练过、易错等级越高的题越应该被反复抽到。
        public static double Weight(ErrorProneQuestion q, ErrorProneStat stat)
        {
            if (q == null) return 0.5;
            double weight = 1.0 + q.level * 1.5 + q.score * 0.15;
            if (stat == null || stat.Seen == 0) weight += 6.0;
            else
            {
                weight += Math.Min(16.0, stat.Wrong * 5.0);
                weight -= Math.Min(4.5, stat.Seen * 0.45);
                if (stat.Correct == 0 && stat.Wrong > 0) weight += 3.0;
            }
            return Math.Max(0.5, weight);
        }

        public static bool IsEligible(ErrorProneStat stat)
        {
            // 最近一次答对即视为已掌握，后续轮次不再抽到；答错题继续保留。
            return stat == null || !stat.LastCorrect;
        }

        // Efraimidis-Spirakis 加权无放回抽样：key = U^(1/w)，取 key 最大的 count 个。
        // 相同随机序列下结果可复现，且不会重复抽到同一题。
        public static List<int> Pick(
            ErrorProneQuestion[] pool,
            IDictionary<string, ErrorProneStat> stats,
            int count,
            Random random)
        {
            List<int> result = new List<int>();
            if (pool == null || pool.Length == 0 || count <= 0 || random == null) return result;
            int eligible = 0;
            for (int i = 0; i < pool.Length; i++)
            {
                ErrorProneStat stat = null;
                if (stats != null && pool[i] != null && !string.IsNullOrEmpty(pool[i].id))
                    stats.TryGetValue(pool[i].id, out stat);
                if (IsEligible(stat)) eligible++;
            }
            int take = Math.Min(count, eligible);
            List<Tuple<double, int>> keys = new List<Tuple<double, int>>(pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                ErrorProneStat stat = null;
                if (stats != null && pool[i] != null && !string.IsNullOrEmpty(pool[i].id))
                    stats.TryGetValue(pool[i].id, out stat);
                if (!IsEligible(stat)) continue;
                double weight = Weight(pool[i], stat);
                double key = Math.Pow(random.NextDouble(), 1.0 / weight);
                keys.Add(Tuple.Create(key, i));
            }
            keys.Sort((a, b) => b.Item1.CompareTo(a.Item1));
            for (int i = 0; i < take; i++) result.Add(keys[i].Item2);
            return result;
        }
    }

    /* ============ 本机进度与统计 ============ */
    public static class ErrorProneProgressStore
    {
        private static readonly JavaScriptSerializer Serializer =
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static string FilePath
        {
            get { return Path.Combine(AppPaths.RecordDirectory, "error-prone-progress.json"); }
        }

        public static ErrorProneProgress Load()
        {
            ErrorProneProgress progress = null;
            try
            {
                if (File.Exists(FilePath))
                    progress = Serializer.Deserialize<ErrorProneProgress>(
                        File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch
            {
                // 进度文件损坏不应阻断练习，退回到全新进度。
            }
            if (progress == null) progress = new ErrorProneProgress();
            // v1 允许 20/50/100/500 自选题数；升级为完整剩余题模式后，
            // 旧轮次不能继续沿用，否则会再次出现 206/50 这类残缺卷面。
            if (progress.SchemaVersion < 2)
            {
                progress.RoundIds = new List<string>();
                progress.RoundAnswers = new int[0];
                progress.RoundIndex = 0;
                progress.StartedAt = "";
                progress.SchemaVersion = 2;
            }
            if (progress.Stats == null)
                progress.Stats = new Dictionary<string, ErrorProneStat>();
            if (progress.RoundIds == null) progress.RoundIds = new List<string>();
            if (progress.RoundAnswers == null) progress.RoundAnswers = new int[0];
            if (progress.AnswerLog == null)
                progress.AnswerLog = new List<PracticeAnswerLogEntry>();
            return progress;
        }

        public static void Save(ErrorProneProgress progress)
        {
            if (progress == null) throw new ArgumentNullException("progress");
            string directory = AppPaths.RecordDirectory;
            Directory.CreateDirectory(directory);
            string target = FilePath;
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, Serializer.Serialize(progress),
                    new UTF8Encoding(false));
                if (File.Exists(target)) File.Replace(temporary, target, null);
                else File.Move(temporary, target);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public static void RecordAnswer(ErrorProneProgress progress, string id, bool correct)
        {
            RecordAnswer(progress, id, -1, correct);
        }

        public static void RecordAnswer(
            ErrorProneProgress progress, string id, int answer, bool correct)
        {
            if (progress == null || string.IsNullOrEmpty(id)) return;
            ErrorProneStat stat;
            if (!progress.Stats.TryGetValue(id, out stat) || stat == null)
            {
                stat = new ErrorProneStat();
                progress.Stats[id] = stat;
            }
            stat.Seen++;
            if (correct) stat.Correct++; else stat.Wrong++;
            stat.LastCorrect = correct;
            stat.LastSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            progress.TotalAnswered++;
            if (correct) progress.TotalCorrect++;
            progress.AnswerLog.Add(new PracticeAnswerLogEntry
            {
                QuestionKey = id,
                Answer = answer,
                Correct = correct,
                Timestamp = stat.LastSeen
            });
            if (progress.AnswerLog.Count > 5000)
                progress.AnswerLog.RemoveRange(0, progress.AnswerLog.Count - 5000);
        }

        // 校验未完成轮次是否仍可用（题库可能被重新生成或文件被手工改过）。
        public static bool HasResumableRound(ErrorProneProgress progress)
        {
            if (progress == null || progress.RoundIds == null || progress.RoundIds.Count == 0)
                return false;
            if (progress.RoundAnswers == null ||
                progress.RoundAnswers.Length != progress.RoundIds.Count) return false;
            if (progress.RoundIds.Count > ErrorProneStore.Count) return false;
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < progress.RoundIds.Count; i++)
            {
                ErrorProneQuestion question = ErrorProneStore.Find(progress.RoundIds[i]);
                if (question == null || !ids.Add(progress.RoundIds[i])) return false;
                int answer = progress.RoundAnswers[i];
                if (answer < -1 || answer >= (question.o == null ? 0 : question.o.Length))
                    return false;
            }
            return true;
        }

        public static void ClearRound(ErrorProneProgress progress)
        {
            if (progress == null) return;
            progress.RoundIds = new List<string>();
            progress.RoundAnswers = new int[0];
            progress.RoundIndex = 0;
            progress.StartedAt = "";
            progress.CompletedRounds++;
        }

        public static int FirstUnanswered(ErrorProneProgress progress)
        {
            if (progress == null || progress.RoundAnswers == null) return 0;
            for (int i = 0; i < progress.RoundAnswers.Length; i++)
                if (progress.RoundAnswers[i] < 0) return i;
            return Math.Max(0, progress.RoundAnswers.Length - 1);
        }

        public static void Reset()
        {
            Save(new ErrorProneProgress());
        }
    }
}
