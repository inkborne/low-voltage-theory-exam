using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LvdgExam
{
    internal sealed class MonitorRuntimePaths
    {
        public string Root;
        public string PythonPath;
        public string ScriptPath;
    }

    internal static class EmbeddedMonitorRuntime
    {
        private const string ResourceName = "monitor_runtime.zip";
        // 脚本内的协议标记：解压后据此确认助手版本，避免复用被改过的旧缓存。
        private const string ProtocolMarker = "LVDG_MONITOR_PROTOCOL_V2";
        private static readonly object Sync = new object();
        private static string _runtimeKey;

        public static string RuntimeRootDirectory
        {
            get { return ResolveRoot(); }
        }

        public static bool IsAvailable
        {
            get
            {
                return Assembly.GetExecutingAssembly().GetManifestResourceInfo(ResourceName) != null;
            }
        }

        public static MonitorRuntimePaths EnsureExtracted()
        {
            string root = ResolveRoot();
            string runtimeKey = GetRuntimeKey();
            string target = Path.Combine(root, runtimeKey);

            lock (Sync)
            {
                // 跨进程互斥：多个实例同时首次启动不会并发解压同一份运行时。
                bool createdNew;
                using (Mutex mutex = new Mutex(true,
                    @"Local\LvdgExam_MonitorRuntime_" + runtimeKey, out createdNew))
                {
                    bool owns = createdNew;
                    if (!owns)
                    {
                        try { owns = mutex.WaitOne(TimeSpan.FromMinutes(5)); }
                        catch (AbandonedMutexException) { owns = true; }
                    }
                    try
                    {
                        // 无论缓存是否命中都执行清理：旧实现只在「缓存不可用
                        // 需要重新解压」时清理，正常启动永远不回收旧版本目录。
                        if (!IsUsable(target, runtimeKey))
                            ExtractRuntime(target, runtimeKey);
                        CleanupStaleDirectories(root, target);
                        return BuildPaths(target);
                    }
                    finally
                    {
                        if (owns)
                        {
                            try { mutex.ReleaseMutex(); }
                            catch { }
                        }
                    }
                }
            }
        }

        private static string ResolveRoot()
        {
            // 允许测试或企业部署改写缓存位置。
            string overrideDirectory = Environment.GetEnvironmentVariable("LVDG_RUNTIME_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDirectory))
                return Path.GetFullPath(overrideDirectory);

            // 旧版本使用「公共文档」，同机其他用户可伪造 .ready / 脚本并被本程序执行。
            // 改为当前用户私有目录，权限边界清晰。
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local))
                local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "LvdgExam", "AppData");
            return Path.Combine(local, "LvdgExam", "MonitorRuntime");
        }

        private static bool IsUsable(string target, string runtimeKey)
        {
            try
            {
                string marker = Path.Combine(target, ".ready");
                if (!File.Exists(marker)) return false;
                if (!string.Equals(File.ReadAllText(marker).Trim(), runtimeKey,
                        StringComparison.Ordinal)) return false;

                MonitorRuntimePaths paths = BuildPaths(target);
                if (!File.Exists(paths.PythonPath) || !File.Exists(paths.ScriptPath))
                    return false;
                string script = File.ReadAllText(paths.ScriptPath, Encoding.UTF8);
                return script.IndexOf(ProtocolMarker, StringComparison.Ordinal) >= 0;
            }
            catch
            {
                return false;
            }
        }

        private static void ExtractRuntime(string target, string runtimeKey)
        {
            string root = Path.GetDirectoryName(target);
            Directory.CreateDirectory(root);
            string staging = Path.Combine(root,
                ".staging-" + runtimeKey + "-" + Guid.NewGuid().ToString("N"));
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Directory.CreateDirectory(staging);

                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream resource = assembly.GetManifestResourceStream(ResourceName))
                {
                    if (resource == null)
                        throw new FileNotFoundException("主程序中缺少内置监控运行时。");

                    string stagingRoot = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                    using (ZipArchive archive = new ZipArchive(resource, ZipArchiveMode.Read))
                    {
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            string destination = Path.GetFullPath(
                                Path.Combine(staging, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                            if (!destination.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException("内置监控运行时包含非法路径。");
                            if (string.IsNullOrEmpty(entry.Name))
                            {
                                Directory.CreateDirectory(destination);
                                continue;
                            }
                            string directory = Path.GetDirectoryName(destination);
                            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                            using (Stream source = entry.Open())
                            using (FileStream output = new FileStream(
                                destination, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                source.CopyTo(output);
                            }
                        }
                    }
                }

                MonitorRuntimePaths paths = BuildPaths(staging);
                if (!File.Exists(paths.PythonPath) || !File.Exists(paths.ScriptPath))
                    throw new InvalidDataException("内置监控运行时缺少 python.exe 或监控助手脚本。");
                string scriptText = File.ReadAllText(paths.ScriptPath, Encoding.UTF8);
                if (scriptText.IndexOf(ProtocolMarker, StringComparison.Ordinal) < 0)
                    throw new InvalidDataException("内置监控助手版本与主程序不匹配。");

                // 全部就位后才写标记并一次性改名，杜绝半解压目录被误当成可用缓存。
                File.WriteAllText(Path.Combine(staging, ".ready"), runtimeKey);
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(staging, target);
                staging = null;
            }
            finally
            {
                if (staging != null && Directory.Exists(staging))
                {
                    try { Directory.Delete(staging, true); }
                    catch { }
                }
            }
        }

        // 缓存不再只增不减：立即清掉无标记的半解压残片和 staging 目录，
        // 其它版本目录在 14 天未使用后清理，避免长期累积数 GB。
        private static void CleanupStaleDirectories(string root, string keepTarget)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                string keepFull = Path.GetFullPath(keepTarget);
                foreach (string directory in Directory.GetDirectories(root))
                {
                    if (string.Equals(Path.GetFullPath(directory), keepFull,
                            StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        string name = Path.GetFileName(directory);
                        bool stale = name.StartsWith(".staging-", StringComparison.Ordinal) ||
                                     !File.Exists(Path.Combine(directory, ".ready"));
                        if (!stale)
                            stale = Directory.GetLastWriteTimeUtc(directory) <
                                    DateTime.UtcNow.AddDays(-14);
                        if (stale) Directory.Delete(directory, true);
                    }
                    catch
                    {
                        // 目录被占用时留给下次启动处理。
                    }
                }
            }
            catch
            {
                // 清理失败不影响本次使用。
            }
        }

        private static string GetRuntimeKey()
        {
            if (!string.IsNullOrEmpty(_runtimeKey)) return _runtimeKey;

            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream resource = assembly.GetManifestResourceStream(ResourceName))
            {
                if (resource == null)
                    throw new FileNotFoundException("主程序中缺少内置监控运行时。");
                using (SHA256 hash = SHA256.Create())
                {
                    _runtimeKey = ToHex(hash.ComputeHash(resource)).Substring(0, 16);
                }
            }
            return _runtimeKey;
        }

        private static string ToHex(byte[] bytes)
        {
            char[] chars = new char[bytes.Length * 2];
            const string digits = "0123456789abcdef";
            for (int i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = digits[bytes[i] >> 4];
                chars[i * 2 + 1] = digits[bytes[i] & 0x0F];
            }
            return new string(chars);
        }

        private static MonitorRuntimePaths BuildPaths(string root)
        {
            return new MonitorRuntimePaths
            {
                Root = root,
                PythonPath = Path.Combine(root, "python.exe"),
                ScriptPath = Path.Combine(root, "monitor_helper.py")
            };
        }
    }
}
