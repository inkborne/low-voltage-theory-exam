"""无需摄像头的监控协议状态机测试（CI 可运行）。

用轻量 stub 顶替 cv2 / numpy，只验证命令分派、摄像头生命周期事件，
不触碰人脸模型与真实设备。
"""
import base64
import json
import os
import queue
import sys
import types

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if ROOT not in sys.path:
    sys.path.insert(0, ROOT)

if "cv2" not in sys.modules:
    try:
        import cv2  # noqa: F401
    except ImportError:
        sys.modules["cv2"] = types.ModuleType("cv2")
if "numpy" not in sys.modules:
    try:
        import numpy  # noqa: F401
    except ImportError:
        sys.modules["numpy"] = types.ModuleType("numpy")

import monitor.monitor_helper as helper  # noqa: E402

assert helper.PROTOCOL_MARKER == "LVDG_MONITOR_PROTOCOL_V2"

events = []
helper.emit = lambda payload: events.append(payload)


class FakeEngine:
    def __init__(self, active=True):
        self.camera_active = active
        self.capture = object()
        self.release_count = 0
        self.reopen_count = 0

    def release_camera(self):
        self.release_count += 1
        self.camera_active = False

    def pause_camera(self):
        self.camera_active = False

    def reopen_camera(self):
        self.reopen_count += 1
        self.camera_active = True

    def read_frame(self):
        raise AssertionError("摄像头挂起/命令处理期间不应读取画面")

    def inspect(self, frame):
        raise AssertionError("本测试不应执行人脸检测")

    def similarity(self, feature):
        return None


def run_loop(command_list, initial_active=True):
    events.clear()
    engine = FakeEngine(initial_active)
    helper.engine = engine
    helper.commands = queue.Queue()
    for command in command_list:
        helper.commands.put(command)
    helper.monitor_loop("snapshot-dir", "TEST")
    return engine, list(events)


def assert_event(received, name):
    if not any(item.get("event") == name for item in received):
        raise AssertionError("缺少事件：" + name + "，实际：" + json.dumps(received, ensure_ascii=False))


# 交卷后必须释放物理摄像头，否则程序不关闭时设备一直被占用。
engine, received = run_loop([{"cmd": "stop"}])
assert engine.release_count == 1 and engine.camera_active is False
assert_event(received, "camera_released")

# 监控期间下发 suspend_camera 必须生效，旧实现会静默丢弃该命令。
engine, received = run_loop([{"cmd": "suspend_camera"}, {"cmd": "stop"}])
assert_event(received, "camera_suspended")
assert engine.camera_active is False

# 未知命令要上报，而不是无声丢弃。
engine, received = run_loop([{"cmd": "bogus"}, {"cmd": "stop"}])
assert_event(received, "unsupported_command")
assert any(item.get("message") == "bogus" for item in received)

# 挂起后重新 start 会重连摄像头并广播 camera_reopened，供 C# 重置 watchdog。
encoded = base64.b64encode("D:\\snapshots".encode("utf-8")).decode("ascii")
engine, received = run_loop(
    [{"cmd": "start", "snapshot_dir_b64": encoded, "exam_no": "T2"},
     {"cmd": "stop"}],
    initial_active=False,
)
assert engine.reopen_count == 1
assert_event(received, "camera_reopened")
assert helper.decode_snapshot_dir(
    {"snapshot_dir_b64": encoded}, "fallback") == "D:\\snapshots"

# 复检指令在监控循环中仍被处理。
helper.handle_check = lambda: helper.emit({"event": "check"})
engine, received = run_loop([{"cmd": "check"}, {"cmd": "stop"}])
assert_event(received, "check")

print("MONITOR_PROTOCOL_TEST_PASS")
