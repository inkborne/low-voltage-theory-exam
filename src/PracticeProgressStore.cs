using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace LvdgExam
{
    public class PracticeAnswerLogEntry
    {
        public string QuestionKey;
        public int Answer;
        public bool Correct;
        public string Timestamp;
    }

    public class PracticeStat
    {
        public int Seen;
        public int Wrong;
        public int Correct;
        public bool LastCorrect;
        public string LastSeen;
    }

    public class PracticeProgress
    {
        public int SchemaVersion = 1;
        public Dictionary<string, PracticeStat> Stats = new Dictionary<string, PracticeStat>();
        public List<string> RoundKeys = new List<string>();
        public int[] RoundAnswers = new int[0];
        public int RoundIndex;
        public string StartedAt = "";
        public int CompletedRounds;
        public int TotalAnswered;
        public int TotalCorrect;
        public List<PracticeAnswerLogEntry> AnswerLog = new List<PracticeAnswerLogEntry>();
    }

    public static class PracticeProgressStore
    {
        private const int MaxAnswerLogEntries = 5000;
        private static readonly JavaScriptSerializer Serializer =
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static string FilePath
        {
            get { return Path.Combine(AppPaths.RecordDirectory, "practice-progress.json"); }
        }

        public static PracticeProgress Load()
        {
            PracticeProgress progress = null;
            try
            {
                if (File.Exists(FilePath))
                    progress = Serializer.Deserialize<PracticeProgress>(
                        File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch
            {
                // 进度损坏时回退到全新状态，不影响题库主流程。
            }
            if (progress == null) progress = new PracticeProgress();
            if (progress.Stats == null)
                progress.Stats = new Dictionary<string, PracticeStat>();
            if (progress.RoundKeys == null) progress.RoundKeys = new List<string>();
            if (progress.RoundAnswers == null) progress.RoundAnswers = new int[0];
            if (progress.AnswerLog == null)
                progress.AnswerLog = new List<PracticeAnswerLogEntry>();
            return progress;
        }

        public static void Save(PracticeProgress progress)
        {
            if (progress == null) throw new ArgumentNullException("progress");
            Directory.CreateDirectory(AppPaths.RecordDirectory);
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

        public static void RecordAnswer(
            PracticeProgress progress, string questionKey, int answer, bool correct)
        {
            if (progress == null || string.IsNullOrEmpty(questionKey)) return;
            PracticeStat stat;
            if (!progress.Stats.TryGetValue(questionKey, out stat) || stat == null)
            {
                stat = new PracticeStat();
                progress.Stats[questionKey] = stat;
            }
            stat.Seen++;
            if (correct) stat.Correct++; else stat.Wrong++;
            stat.LastCorrect = correct;
            stat.LastSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            progress.TotalAnswered++;
            if (correct) progress.TotalCorrect++;
            progress.AnswerLog.Add(new PracticeAnswerLogEntry
            {
                QuestionKey = questionKey,
                Answer = answer,
                Correct = correct,
                Timestamp = stat.LastSeen
            });
            if (progress.AnswerLog.Count > MaxAnswerLogEntries)
                progress.AnswerLog.RemoveRange(0,
                    progress.AnswerLog.Count - MaxAnswerLogEntries);
        }

        public static bool HasResumableRound(PracticeProgress progress)
        {
            if (progress == null || progress.RoundKeys == null ||
                progress.RoundKeys.Count == 0) return false;
            return progress.RoundAnswers != null &&
                   progress.RoundAnswers.Length == progress.RoundKeys.Count;
        }

        public static bool IsEligible(PracticeProgress progress, string questionKey)
        {
            if (progress == null || progress.Stats == null ||
                string.IsNullOrEmpty(questionKey)) return true;
            PracticeStat stat;
            return !progress.Stats.TryGetValue(questionKey, out stat) ||
                   stat == null || !stat.LastCorrect;
        }

        public static void ClearRound(PracticeProgress progress)
        {
            if (progress == null) return;
            progress.RoundKeys = new List<string>();
            progress.RoundAnswers = new int[0];
            progress.RoundIndex = 0;
            progress.StartedAt = "";
            progress.CompletedRounds++;
        }

        public static int FirstUnanswered(PracticeProgress progress)
        {
            if (progress == null || progress.RoundAnswers == null) return 0;
            for (int i = 0; i < progress.RoundAnswers.Length; i++)
                if (progress.RoundAnswers[i] < 0) return i;
            return Math.Max(0, progress.RoundAnswers.Length - 1);
        }

        public static void Reset()
        {
            Save(new PracticeProgress());
        }
    }
}
