using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace LvdgExam
{
    internal sealed class HistoryForm : Form
    {
        private readonly List<ExamAttemptRecord> _records;
        private readonly ListView _list;
        private readonly RichTextBox _details;
        private readonly Label _summary;

        public HistoryForm()
        {
            Text = "考试记录与错题本";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(1060, 690);
            BackColor = Color.FromArgb(242, 245, 249);
            Font = new Font("Microsoft YaHei UI", 9f);

            Panel header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = Color.FromArgb(14, 58, 103)
            };
            Controls.Add(header);
            header.Controls.Add(new Label
            {
                Text = "考试记录与错题本",
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(22, 11)
            });
            header.Controls.Add(new Label
            {
                Text = "本机保存 · 每次考试可查看错题详情 · 支持导出 TXT / CSV",
                ForeColor = Color.FromArgb(190, 211, 232),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                AutoSize = true,
                Location = new Point(24, 39)
            });

            _list = new ListView
            {
                Location = new Point(20, 82),
                Size = new Size(470, 535),
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false,
                MultiSelect = false,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            _list.Columns.Add("交卷时间", 125);
            _list.Columns.Add("模式", 70);
            _list.Columns.Add("得分", 55);
            _list.Columns.Add("错题", 45);
            _list.Columns.Add("准考证号", 160);
            _list.SelectedIndexChanged += (s, e) => ShowSelectedRecord();
            Controls.Add(_list);

            _details = new RichTextBox
            {
                Location = new Point(502, 82),
                Size = new Size(538, 535),
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f),
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical
            };
            Controls.Add(_details);

            _summary = new Label
            {
                Location = new Point(20, 628),
                Size = new Size(470, 40),
                ForeColor = Color.FromArgb(90, 108, 126),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(_summary);

            AddButton("导出全部错题", 584, 626, 118, ExportAllWrong);
            AddButton("导出选中错题", 712, 626, 118, ExportSelectedWrong);
            AddButton("记录目录", 840, 626, 84, OpenRecordDirectory);
            AddButton("关闭", 934, 626, 84, delegate { Close(); });

            _records = ExamHistoryStore.LoadAll();
            LoadRecords();
        }

        private void AddButton(string text, int x, int y, int width, EventHandler handler)
        {
            Button button = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(14, 58, 103)
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(199, 213, 228);
            button.Click += handler;
            Controls.Add(button);
        }

        private void LoadRecords()
        {
            _list.Items.Clear();
            foreach (ExamAttemptRecord record in _records)
            {
                ListViewItem row = new ListViewItem(record.SubmittedAt.ToString("yyyy-MM-dd HH:mm"));
                row.SubItems.Add(record.Mode ?? "");
                row.SubItems.Add(record.Score + "/" + record.TotalQuestions);
                row.SubItems.Add(record.WrongQuestions == null
                    ? "0" : record.WrongQuestions.Count.ToString());
                row.SubItems.Add(record.ExamNo ?? "");
                row.Tag = record;
                _list.Items.Add(row);
            }
            int totalWrong = _records.Sum(item =>
                item.WrongQuestions == null ? 0 : item.WrongQuestions.Count);
            _summary.Text = "共 " + _records.Count + " 次记录，累计错题 " + totalWrong + " 条";
            if (_list.Items.Count > 0)
                _list.Items[0].Selected = true;
            else
                _details.Text = "暂无考试记录。完成一次考试后会自动保存。";
        }

        private ExamAttemptRecord SelectedRecord()
        {
            return _list.SelectedItems.Count == 0
                ? null
                : _list.SelectedItems[0].Tag as ExamAttemptRecord;
        }

        private void ShowSelectedRecord()
        {
            ExamAttemptRecord record = SelectedRecord();
            if (record == null) return;
            StringBuilder output = new StringBuilder();
            output.AppendLine("姓名：" + record.Name);
            output.AppendLine("准考证号：" + record.ExamNo);
            output.AppendLine("证件号：" + record.MaskedId);
            output.AppendLine("模式：" + record.Mode);
            output.AppendLine("开始时间：" + record.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"));
            output.AppendLine("交卷时间：" + record.SubmittedAt.ToString("yyyy-MM-dd HH:mm:ss"));
            output.AppendLine("用时：" + record.UsedSeconds / 60 + " 分 " + record.UsedSeconds % 60 + " 秒");
            output.AppendLine("成绩：" + record.Score + " / " + record.TotalQuestions +
                              (record.Passed ? "（模拟合格）" : ""));
            output.AppendLine("监控：抓拍 " + record.SnapshotCount + " 张，离开中断 " +
                              record.AbsenceCount + " 次，身份预警 " +
                              record.IdentityWarningCount + " 次");
            output.AppendLine();
            output.AppendLine("错题详情（" + record.WrongQuestions.Count + "）");
            output.AppendLine(new string('─', 58));
            if (record.WrongQuestions.Count == 0)
            {
                output.AppendLine("本次没有错题。");
            }
            else
            {
                for (int i = 0; i < record.WrongQuestions.Count; i++)
                {
                    WrongQuestionRecord wrong = record.WrongQuestions[i];
                    output.AppendLine((i + 1) + ". [" +
                                      (wrong.IsJudge ? "判断题" : "单项选择题") + "] " + wrong.Text);
                    output.AppendLine("   选项：" + FormatOptions(wrong));
                    output.AppendLine("   你的答案：" + wrong.YourAnswerText);
                    output.AppendLine("   正确答案：" + wrong.CorrectAnswerText);
                    string explanation = wrong.ExplanationText;
                    if (string.IsNullOrEmpty(explanation))
                    {
                        QuestionExplanation stored = ExplanationStore.For(wrong.Text);
                        if (stored != null)
                            explanation = ExamLogic.BuildExplanationText(new Item
                            {
                                IsJudge = wrong.IsJudge,
                                Text = wrong.Text,
                                Options = wrong.Options,
                                Answer = wrong.CorrectAnswer,
                                Explanation = stored
                            });
                    }
                    if (!string.IsNullOrEmpty(explanation))
                        output.AppendLine("   " + explanation.Replace("\n", "\n   "));
                    output.AppendLine();
                }
            }
            _details.Text = output.ToString();
            _details.SelectionStart = 0;
            _details.ScrollToCaret();
        }

        private static string FormatOptions(WrongQuestionRecord wrong)
        {
            if (wrong.Options == null || wrong.Options.Length == 0) return "";
            if (wrong.IsJudge) return string.Join(" / ", wrong.Options);
            List<string> values = new List<string>();
            for (int i = 0; i < wrong.Options.Length; i++)
                values.Add(((char)('A' + i)) + ". " + wrong.Options[i]);
            return string.Join(" | ", values);
        }

        private void ExportAllWrong(object sender, EventArgs e)
        {
            ExportWrong(ExamHistoryStore.LoadWrongBook(), "全部历史错题");
        }

        private void ExportSelectedWrong(object sender, EventArgs e)
        {
            ExamAttemptRecord record = SelectedRecord();
            if (record == null)
            {
                MessageBox.Show("请先选择一条考试记录。", Text);
                return;
            }
            ExportWrong(record.WrongQuestions,
                "考试记录错题 · " + record.SubmittedAt.ToString("yyyy-MM-dd HH:mm"));
        }

        private void ExportWrong(List<WrongQuestionRecord> questions, string title)
        {
            using (SaveFileDialog dialog = new SaveFileDialog
            {
                Title = "导出错题",
                Filter = "文本文件 (*.txt)|*.txt|CSV 表格 (*.csv)|*.csv",
                FileName = "低压电工错题_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ExamHistoryStore.ExportWrongQuestions(questions, dialog.FileName, title);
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

        private void OpenRecordDirectory(object sender, EventArgs e)
        {
            try
            {
                Directory.CreateDirectory(ExamHistoryStore.RootDirectory);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + ExamHistoryStore.RootDirectory + "\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开记录目录：\n" + ex.Message, Text);
            }
        }
    }
}
