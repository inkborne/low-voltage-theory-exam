using System;
using System.IO;
using System.Threading.Tasks;

namespace LvdgExam
{
    // 需要真实摄像头与本地 cv2/模型，不进入 CI；由维护者在本机手动执行。
    // 编译方式见 docs/usage.zh-CN.md「摄像头协议实测」一节。
    internal static class MonitorClientCameraTests
    {
        private static async Task<int> RunAsync()
        {
            string snapshotDir = Path.Combine(Path.GetTempPath(),
                "lvdg-client-monitor-" + Guid.NewGuid().ToString("N"));
            TaskCompletionSource<MonitorEvent> monitorEvent =
                new TaskCompletionSource<MonitorEvent>();
            using (MonitorClient client = new MonitorClient())
            {
                client.MessageReceived += message =>
                {
                    if (message.EventName == "monitor")
                        monitorEvent.TrySetResult(message);
                };

                await client.StartAsync();
                MonitorEvent entry = await client.CaptureEntryAsync();
                if (entry.EventName != "entry")
                    throw new Exception("C# 客户端未收到入场抓拍结果。");

                MonitorEvent check = await client.CheckFaceAsync();
                if (check.EventName != "check")
                    throw new Exception("C# 客户端未收到监考复检结果。");

                client.SuspendCamera();
                await Task.Delay(300);
                client.StartMonitoring(snapshotDir, "TEST");
                Task finished = await Task.WhenAny(monitorEvent.Task, Task.Delay(10000));
                if (finished != monitorEvent.Task)
                    throw new TimeoutException("C# 客户端未收到实时监测消息。");
                client.StopMonitoring();
            }
            Console.WriteLine("MONITOR_CLIENT_CAMERA_TEST_PASS");
            return 0;
        }

        private static int Main()
        {
            try
            {
                return RunAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.WriteLine("TYPE=" + ex.GetType().FullName);
                Console.WriteLine("MESSAGE=" + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 1;
            }
        }
    }
}
