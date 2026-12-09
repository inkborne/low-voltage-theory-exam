using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LvdgExam
{
    public sealed class MonitorEvent
    {
        public string EventName;
        public string Message;
        public int FaceCount;
        public double FaceArea;
        public double Brightness;
        public bool HasBrightness;
        public double Similarity;
        public bool HasSimilarity;
        public bool MultiFace;
        public bool IdentityAlert;
        public string Snapshot;
        public string Thumb;
        public string Timestamp;

        public static MonitorEvent FromJson(string json)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> data = serializer.Deserialize<Dictionary<string, object>>(json);
            MonitorEvent result = new MonitorEvent
            {
                EventName = ReadString(data, "event"),
                Message = ReadString(data, "message"),
                Snapshot = ReadString(data, "snapshot"),
                Thumb = ReadString(data, "thumb"),
                Timestamp = ReadString(data, "timestamp"),
                MultiFace = ReadBool(data, "multi_face"),
                IdentityAlert = ReadBool(data, "identity_alert")
            };
            result.FaceCount = (int)ReadDouble(data, "face_count");
            result.FaceArea = ReadDouble(data, "face_area");
            object brightness;
            if (data.TryGetValue("brightness", out brightness) && brightness != null)
            {
                result.Brightness = Convert.ToDouble(brightness);
                result.HasBrightness = true;
            }
            object similarity;
            if (data.TryGetValue("similarity", out similarity) && similarity != null)
            {
                result.Similarity = Convert.ToDouble(similarity);
                result.HasSimilarity = true;
            }
            return result;
        }

        private static string ReadString(Dictionary<string, object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) && value != null ? value.ToString() : "";
        }

        private static double ReadDouble(Dictionary<string, object> data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null) return 0;
            return Convert.ToDouble(value);
        }

        private static bool ReadBool(Dictionary<string, object> data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null) return false;
            return Convert.ToBoolean(value);
        }
    }

    public sealed class MonitorClient : IDisposable
    {
        private readonly object _sync = new object();
        private Process _process;
        private StreamWriter _stdin;
        private TaskCompletionSource<MonitorEvent> _pending;
        private TaskCompletionSource<bool> _ready;
        private string _pendingAction;
        private bool _disposed;
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();

        public event Action<MonitorEvent> MessageReceived;
        public event Action<string> ErrorLogged;
        // 启动阶段文字反馈：首次解压内置运行时可能耗时数十秒，界面不能毫无提示。
        public event Action<string> StatusChanged;

        private readonly object _stderrSync = new object();
        private string _lastStderr;
        private DateTime _lastStderrAt = DateTime.MinValue;
        private DateTime _stderrWindowStart = DateTime.MinValue;
        private int _stderrWindowCount;

        private void RaiseStatus(string text)
        {
            Action<string> handler = StatusChanged;
            if (handler != null) handler(text);
        }

        public bool IsReady
        {
            get
            {
                lock (_sync)
                {
                    // faulted / canceled 的启动任务不能算就绪。
                    if (_process == null || _ready == null ||
                        _ready.Task.Status != TaskStatus.RanToCompletion) return false;
                    try { return !_process.HasExited; }
                    catch { return false; }
                }
            }
        }

        public async Task StartAsync()
        {
            ThrowIfDisposed();
            if (IsReady) return;

            string helperOverride = Environment.GetEnvironmentVariable("LVDG_HELPER_PATH");
            MonitorRuntimePaths embedded = null;
            if (string.IsNullOrEmpty(helperOverride) && EmbeddedMonitorRuntime.IsAvailable)
            {
                RaiseStatus("正在准备本地监控组件（首次运行需解压，请稍候）…");
                try
                {
                    embedded = await Task.Run(new Func<MonitorRuntimePaths>(
                        EmbeddedMonitorRuntime.EnsureExtracted));
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        "内置监控运行时准备失败：" + ex.Message, ex);
                }
            }

            // 首次解压可能耗时数十秒；期间用户可能已经关窗或关闭摄像头。
            // 解压完成后必须重新检查，不能把已经废弃的客户端重新启动起来。
            ThrowIfDisposed();
            RaiseStatus("正在启动本地监控助手…");
            Task readyTask;
            lock (_sync)
            {
                ThrowIfDisposedLocked();
                if (_process == null || _process.HasExited)
                {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string helper = helperOverride;
                    string helperScript = Path.Combine(baseDir, "monitor", "monitor_helper.py");
                    string python = FindPython();

                    ProcessStartInfo info = new ProcessStartInfo
                    {
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    // 在装有 Python 的开发/自用电脑上，直接运行脚本对真实摄像头
                    // 的兼容性更好；没有 Python 的目标电脑仍回退到打包助手。
                    if (embedded != null)
                    {
                        info.FileName = embedded.PythonPath;
                        info.Arguments = "\"" + embedded.ScriptPath + "\"";
                    }
                    else if (!string.IsNullOrEmpty(helper) &&
                        string.Equals(Path.GetExtension(helper), ".py", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(python))
                            throw new FileNotFoundException(
                                "已指定监控脚本，但未找到可用的 Python。", helper);
                        info.FileName = python;
                        info.Arguments = "\"" + helper + "\"";
                    }
                    else if (!string.IsNullOrEmpty(helper))
                    {
                        info.FileName = helper;
                    }
                    else if (File.Exists(helperScript) && !string.IsNullOrEmpty(python))
                    {
                        info.FileName = python;
                        info.Arguments = "\"" + helperScript + "\"";
                    }
                    else if (File.Exists(helperScript))
                    {
                        throw new FileNotFoundException(
                            "找到 monitor/monitor_helper.py，但未找到可用的 Python。",
                            helperScript);
                    }
                    else
                    {
                        throw new FileNotFoundException(
                            "缺少监控助手。请联系发布者获取完整的单文件版本。", helperScript);
                    }

                    _ready = new TaskCompletionSource<bool>();
                    _process = new Process { StartInfo = info, EnableRaisingEvents = true };
                    _process.OutputDataReceived += Process_OutputDataReceived;
                    _process.ErrorDataReceived += Process_ErrorDataReceived;
                    _process.Exited += Process_Exited;
                    _process.Start();
                    // .NET Framework 的 ProcessStartInfo 没有 StandardInputEncoding。
                    // 在底层管道上显式包装 UTF-8，避免中文用户名/目录被系统 ANSI
                    // 编码破坏；抓拍目录本身仍使用 base64 二次防护。
                    _stdin = new StreamWriter(
                        _process.StandardInput.BaseStream, new UTF8Encoding(false));
                    _process.BeginOutputReadLine();
                    _process.BeginErrorReadLine();
                }
                readyTask = _ready == null ? null : _ready.Task;
            }
            if (readyTask == null)
                throw new InvalidOperationException("监控助手状态异常，请重新核验。");

            RaiseStatus("正在等待摄像头就绪…");
            Task completed = await Task.WhenAny(readyTask, Task.Delay(60000));
            if (completed != readyTask)
            {
                Dispose();
                throw new TimeoutException("监控助手启动超时。");
            }
            await readyTask;
        }

        private void Process_ErrorDataReceived(object sender, DataReceivedEventArgs e)
        {
            // 技术日志不直接弹窗，但要写入本机监控日志以便排障。
            // OpenCV / 摄像头驱动可能每秒刷出大量相同警告，这里先去重 + 限流，
            // 避免逐条投递到 UI 线程并反复写盘。
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            string text = e.Data.Length > 400 ? e.Data.Substring(0, 400) : e.Data;
            DateTime now = DateTime.Now;
            lock (_stderrSync)
            {
                if ((now - _stderrWindowStart).TotalSeconds >= 60)
                {
                    _stderrWindowStart = now;
                    _stderrWindowCount = 0;
                }
                if (string.Equals(text, _lastStderr, StringComparison.Ordinal) &&
                    (now - _lastStderrAt).TotalSeconds < 2) return;
                if (_stderrWindowCount >= 30) return;
                _lastStderr = text;
                _lastStderrAt = now;
                _stderrWindowCount++;
            }
            Action<string> handler = ErrorLogged;
            if (handler != null) handler(text);
        }

        private void Process_Exited(object sender, EventArgs e)
        {
            lock (_sync)
            {
                if (_pending != null)
                    _pending.TrySetException(new InvalidOperationException("监控助手已退出。"));
                if (_ready != null && !_ready.Task.IsCompleted)
                    _ready.TrySetException(new InvalidOperationException("监控助手启动后意外退出。"));
            }
        }

        private void Process_OutputDataReceived(object sender, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;

            MonitorEvent message;
            try
            {
                message = MonitorEvent.FromJson(e.Data);
            }
            catch
            {
                return;
            }

            TaskCompletionSource<MonitorEvent> pending = null;
            TaskCompletionSource<MonitorEvent> failed = null;
            lock (_sync)
            {
                if (message.EventName == "ready" && _ready != null)
                    _ready.TrySetResult(true);
                else if (message.EventName == "fatal" && _ready != null)
                    _ready.TrySetException(new InvalidOperationException(message.Message));

                if (_pending != null)
                {
                    if (message.EventName == _pendingAction)
                    {
                        pending = _pending;
                        _pending = null;
                        _pendingAction = null;
                    }
                    else if (message.EventName == "fatal" || message.EventName == "error")
                    {
                        failed = _pending;
                        _pending = null;
                        _pendingAction = null;
                    }
                }
            }
            if (failed != null)
                failed.TrySetException(new InvalidOperationException(
                    string.IsNullOrEmpty(message.Message) ? "监控助手发生错误。" : message.Message));
            if (pending != null) pending.TrySetResult(message);
            Action<MonitorEvent> handler = MessageReceived;
            if (handler != null) handler(message);
        }

        public Task<MonitorEvent> CaptureEntryAsync()
        {
            return RunSingleCaptureAsync("entry", 12000);
        }

        public Task<MonitorEvent> CheckFaceAsync()
        {
            return RunSingleCaptureAsync("check", 8000);
        }

        private async Task<MonitorEvent> RunSingleCaptureAsync(string action, int timeoutMs)
        {
            if (!IsReady) throw new InvalidOperationException("监控助手尚未就绪。");
            TaskCompletionSource<MonitorEvent> completion = new TaskCompletionSource<MonitorEvent>();
            lock (_sync)
            {
                if (_pending != null) throw new InvalidOperationException("已有监控请求正在处理。");
                _pending = completion;
                _pendingAction = action;
            }
            try
            {
                Send(new Dictionary<string, object> { { "cmd", action } });
            }
            catch
            {
                lock (_sync)
                {
                    if (_pending == completion) _pending = null;
                    _pendingAction = null;
                }
                throw;
            }

            Task completed = await Task.WhenAny(completion.Task, Task.Delay(timeoutMs));
            if (completed != completion.Task)
            {
                lock (_sync)
                {
                    if (_pending == completion) _pending = null;
                    _pendingAction = null;
                }
                throw new TimeoutException("摄像头抓拍超时。");
            }
            return await completion.Task;
        }

        public void StartMonitoring(string snapshotDirectory, string examNo)
        {
            Send(new Dictionary<string, object>
            {
                { "cmd", "start" },
                { "snapshot_dir_b64", Convert.ToBase64String(Encoding.UTF8.GetBytes(snapshotDirectory ?? "")) },
                { "exam_no", examNo ?? "exam" }
            });
        }

        public void StopMonitoring()
        {
            if (!IsProcessRunning()) return;
            Send(new Dictionary<string, object> { { "cmd", "stop" } });
        }

        public void SuspendCamera()
        {
            if (!IsProcessRunning()) return;
            Send(new Dictionary<string, object> { { "cmd", "suspend_camera" } });
        }

        public void ResumeCamera()
        {
            if (!IsProcessRunning()) return;
            Send(new Dictionary<string, object> { { "cmd", "resume_camera" } });
        }

        private bool IsProcessRunning()
        {
            lock (_sync)
            {
                if (_process == null) return false;
                try { return !_process.HasExited; }
                catch { return false; }
            }
        }

        private void Send(Dictionary<string, object> command)
        {
            // StandardInput 不是线程安全的：UI 线程、watchdog、异步复检可能同时写入。
            lock (_sync)
            {
                if (_process == null)
                    throw new InvalidOperationException("监控助手未运行。");
                bool exited;
                try { exited = _process.HasExited; }
                catch { exited = true; }
                if (exited) throw new InvalidOperationException("监控助手未运行。");
                try
                {
                    string line = _serializer.Serialize(command);
                    _stdin.WriteLine(line);
                    _stdin.Flush();
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("无法向监控助手发送指令。", ex);
                }
            }
        }

        public void Dispose()
        {
            Process process;
            StreamWriter stdin;
            TaskCompletionSource<MonitorEvent> pending;
            TaskCompletionSource<bool> ready;
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                process = _process;
                _process = null;
                stdin = _stdin;
                _stdin = null;
                pending = _pending;
                _pending = null;
                _pendingAction = null;
                ready = _ready;
                _ready = null;
            }
            if (pending != null) pending.TrySetCanceled();
            if (ready != null)
            {
                if (!ready.Task.IsCompleted) ready.TrySetCanceled();
                // 观察已故障的启动任务，避免 UnobservedTaskException。
                ready.Task.ContinueWith(delegate(Task task)
                {
                    GC.KeepAlive(task.Exception);
                }, TaskContinuationOptions.OnlyOnFaulted);
            }
            if (process == null)
            {
                if (stdin != null) stdin.Dispose();
                return;
            }
            try
            {
                if (!process.HasExited)
                {
                    try
                    {
                        stdin.WriteLine(
                            _serializer.Serialize(new Dictionary<string, object> { { "cmd", "shutdown" } }));
                        stdin.Flush();
                        if (!process.WaitForExit(1500)) process.Kill();
                    }
                    catch
                    {
                        try { process.Kill(); } catch { }
                    }
                }
            }
            finally
            {
                if (stdin != null) stdin.Dispose();
                process.Dispose();
            }
        }

        private void ThrowIfDisposed()
        {
            lock (_sync)
            {
                ThrowIfDisposedLocked();
            }
        }

        private void ThrowIfDisposedLocked()
        {
            if (_disposed) throw new ObjectDisposedException("MonitorClient");
        }

        private static string FindPython()
        {
            // 不硬编码开发者机器路径：优先 py 启动器，其次 PATH 中的 python/python3。
            foreach (string candidate in new[] { "py.exe", "python.exe", "python3.exe" })
            {
                string found = FindOnPath(candidate);
                if (!string.IsNullOrEmpty(found)) return found;
            }
            return null;
        }

        private static string FindOnPath(string fileName)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string full = Path.Combine(dir, fileName);
                if (File.Exists(full)) return full;
            }
            // Windows 上 py 启动器通常位于 System32，未必在 PATH 中，单独兜底。
            if (fileName == "py.exe")
            {
                string sysPy = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System), "py.exe");
                if (File.Exists(sysPy)) return sysPy;
            }
            return null;
        }

    }
}
