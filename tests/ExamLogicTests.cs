using System;
using System.Collections.Generic;
using System.IO;

namespace LvdgExam
{
    internal static class ExamLogicTests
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
            Item judge = new Item
            {
                IsJudge = true,
                Text = "测试判断题",
                Options = new[] { "正确", "错误" },
                Answer = 0
            };
            Item single = new Item
            {
                IsJudge = false,
                Text = "测试单选题",
                Options = new[] { "甲", "乙", "丙" },
                Answer = 2
            };

            Assert(ExamLogic.IsCorrect(judge, 0), "判断题正确答案判定");
            Assert(!ExamLogic.IsCorrect(judge, 1), "判断题错误答案判定");
            Assert(ExamLogic.FormatAnswer(judge, 0) == "正确", "判断题“正确”显示");
            Assert(ExamLogic.FormatAnswer(judge, 1) == "错误", "判断题“错误”显示");
            Assert(ExamLogic.FormatAnswer(single, 2) == "C. 丙", "单选题选项字母和内容显示");
            Assert(ExamLogic.FormatAnswer(single, -1) == "未作答", "未作答显示");
            Assert(ExamLogic.FormatAnswer(single, 9) == "无效答案", "越界答案保护");
            ValidateHistoryStore(judge, single);

            Console.WriteLine("All " + _passed + " logic tests passed.");
            return 0;
        }

        private static void ValidateHistoryStore(Item judge, Item single)
        {
            string previous = Environment.GetEnvironmentVariable("LVDG_HISTORY_DIR");
            string directory = Path.Combine(Path.GetTempPath(),
                "LvdgHistoryTest_" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", directory);
            try
            {
                WrongQuestionRecord firstWrong = ExamHistoryStore.CreateWrongRecord(
                    judge, 1, 1, "D-TEST-1", new DateTime(2026, 11, 13, 9, 0, 0));
                WrongQuestionRecord secondWrong = ExamHistoryStore.CreateWrongRecord(
                    single, 2, 0, "D-TEST-2", new DateTime(2026, 11, 13, 10, 0, 0));
                ExamAttemptRecord first = new ExamAttemptRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ExamNo = "D-TEST-1",
                    Name = "测试",
                    MaskedId = "1111**********1111",
                    Mode = "考试模式",
                    StartedAt = new DateTime(2026, 11, 13, 8, 50, 0),
                    SubmittedAt = new DateTime(2026, 11, 13, 9, 0, 0),
                    Score = 99,
                    TotalQuestions = 100,
                    WrongQuestions = new List<WrongQuestionRecord> { firstWrong }
                };
                ExamAttemptRecord second = new ExamAttemptRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ExamNo = "D-TEST-2",
                    Name = "测试",
                    MaskedId = "1111**********1111",
                    Mode = "考试模式",
                    StartedAt = new DateTime(2026, 11, 13, 9, 50, 0),
                    SubmittedAt = new DateTime(2026, 11, 13, 10, 0, 0),
                    Score = 98,
                    TotalQuestions = 100,
                    WrongQuestions = new List<WrongQuestionRecord> { firstWrong, secondWrong }
                };
                ExamHistoryStore.Save(first);
                ExamHistoryStore.Save(second);

                List<ExamAttemptRecord> records = ExamHistoryStore.LoadAll();
                Assert(records.Count == 2, "考试记录保存与读取");
                List<WrongQuestionRecord> wrongBook = ExamHistoryStore.LoadWrongBook();
                Assert(wrongBook.Count == 2, "历史错题按题干去重");
                WrongQuestionRecord repeated = wrongBook.Find(item =>
                    item.QuestionKey == firstWrong.QuestionKey);
                Assert(repeated != null && repeated.WrongTimes == 2, "重复错题统计次数");

                string textPath = Path.Combine(directory, "wrong.txt");
                string csvPath = Path.Combine(directory, "wrong.csv");
                ExamHistoryStore.ExportWrongQuestions(wrongBook, textPath, "测试错题");
                ExamHistoryStore.ExportWrongQuestions(wrongBook, csvPath, "测试错题");
                Assert(File.ReadAllText(textPath).Contains(single.Text), "错题导出 TXT");
                Assert(File.ReadAllText(csvPath).Contains("正确答案"), "错题导出 CSV");
            }
            finally
            {
                Environment.SetEnvironmentVariable("LVDG_HISTORY_DIR", previous);
            }
        }
    }
}
