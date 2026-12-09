import json
import os
import queue
import shutil
import subprocess
import sys
import tempfile
import threading
import time

PYTHON = sys.executable  # 使用运行本测试的解释器，避免硬编码开发者机器路径
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

HELPER = os.path.join(ROOT, "monitor", "monitor_helper.py")


def read_lines(stream, output):
    for line in stream:
        output.put(line.rstrip("\r\n"))


def receive(lines, timeout):
    line = lines.get(timeout=timeout)
    return json.loads(line)


def receive_event(lines, expected, timeout):
    deadline = time.monotonic() + timeout
    while True:
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError("等待事件超时：" + expected)
        payload = receive(lines, remaining)
        if payload.get("event") == expected:
            return payload
        if payload.get("event") in ("command_received", "camera_opening", "camera_reopened",
                                    "camera_error", "error", "fatal"):
            print("INTERMEDIATE", payload)


def send(process, payload):
    process.stdin.write(json.dumps(payload, ensure_ascii=False) + "\n")
    process.stdin.flush()


command = [PYTHON, HELPER]
process = subprocess.Popen(
    command,
    cwd=ROOT,
    stdin=subprocess.PIPE,
    stdout=subprocess.PIPE,
    stderr=subprocess.PIPE,
    text=True,
    encoding="utf-8",
    bufsize=1,
)
lines = queue.Queue()
errors = queue.Queue()
threading.Thread(target=read_lines, args=(process.stdout, lines), daemon=True).start()
threading.Thread(target=read_lines, args=(process.stderr, errors), daemon=True).start()
snapshot_dir = None

try:
    ready = receive(lines, 60)
    print("READY", ready)
    if ready.get("event") != "ready":
        raise RuntimeError("监控助手未就绪：" + ready.get("message", ""))

    send(process, {"cmd": "entry"})
    entry = receive_event(lines, "entry", 20)
    print("ENTRY", {key: value for key, value in entry.items() if key != "thumb"})
    if entry.get("event") != "entry":
        raise RuntimeError("入场人脸采集未返回：" + json.dumps(entry, ensure_ascii=False))

    send(process, {"cmd": "check"})
    check = receive_event(lines, "check", 20)
    print("CHECK", {key: value for key, value in check.items() if key != "thumb"})
    if check.get("event") != "check":
        raise RuntimeError("监考复检未返回：" + json.dumps(check, ensure_ascii=False))

    send(process, {"cmd": "suspend_camera"})
    suspended = receive_event(lines, "camera_suspended", 10)
    print("SUSPEND", suspended)

    # 显式使用含中文的仓库路径，回归 Windows 管道 UTF-8 路径编码。
    snapshot_dir = tempfile.mkdtemp(prefix="lvdg-monitor-test-", dir=ROOT)
    send(process, {
        "cmd": "start",
        "snapshot_dir": snapshot_dir,
        "exam_no": "TEST",
    })
    monitor = receive_event(lines, "monitor", 30)
    print("MONITOR", {key: value for key, value in monitor.items() if key != "thumb"})
    if monitor.get("event") != "monitor":
        raise RuntimeError("实时监测未启动：" + json.dumps(monitor, ensure_ascii=False))

    send(process, {"cmd": "stop"})
    send(process, {"cmd": "shutdown"})
    process.wait(timeout=10)

    stderr_lines = []
    while not errors.empty():
        stderr_lines.append(errors.get())
    if stderr_lines:
        print("HELPER_STDERR")
        print("\n".join(stderr_lines[-20:]))
    print("MONITOR_HELPER_TEST_PASS")
finally:
    while not errors.empty():
        print("HELPER_STDERR_LATE", errors.get())
    if process.poll() is None:
        process.kill()
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            pass
    if snapshot_dir:
        shutil.rmtree(snapshot_dir, ignore_errors=True)
