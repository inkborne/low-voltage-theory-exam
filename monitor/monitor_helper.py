import base64
import json
import os
import queue
import random
import sys
import threading
import time

import cv2
import numpy as np

# 主程序用这个标记校验解压出来的助手版本，改动协议时请同步更新。
PROTOCOL_MARKER = "LVDG_MONITOR_PROTOCOL_V2"
# 部分 Windows 摄像头驱动在释放句柄后需要短暂冷却，否则立即重开会阻塞。
CAMERA_RELEASE_COOLDOWN = 6.0


def resource_path(relative_path):
    base = getattr(sys, "_MEIPASS", os.path.dirname(os.path.abspath(__file__)))
    return os.path.join(base, relative_path)


def model_path(filename):
    local_models = os.path.join(os.path.dirname(os.path.abspath(__file__)), "models")
    local_model = os.path.join(local_models, filename)
    if os.path.exists(local_model):
        return local_model
    if hasattr(sys, "_MEIPASS"):
        return os.path.join(sys._MEIPASS, "models", filename)
    project_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    return os.path.join(project_root, "models", filename)


def read_model(filename):
    with open(model_path(filename), "rb") as model_file:
        return model_file.read()


def emit(payload):
    sys.stdout.write(json.dumps(payload, ensure_ascii=False, separators=(",", ":")) + "\n")
    sys.stdout.flush()


def has_visible_frame(frame):
    return frame is not None and float(frame.mean()) >= 3.0


def enhance_low_light(frame):
    gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
    mean = float(gray.mean())
    if mean >= 68.0:
        return frame
    gamma = 0.50 if mean < 28.0 else (0.65 if mean < 48.0 else 0.78)
    lookup = ((np.arange(256) / 255.0) ** gamma * 255.0).clip(0, 255).astype("uint8")
    enhanced = cv2.LUT(frame, lookup)
    lab = cv2.cvtColor(enhanced, cv2.COLOR_BGR2LAB)
    l_channel, a_channel, b_channel = cv2.split(lab)
    l_channel = cv2.createCLAHE(clipLimit=2.0, tileGridSize=(8, 8)).apply(l_channel)
    return cv2.cvtColor(cv2.merge((l_channel, a_channel, b_channel)), cv2.COLOR_LAB2BGR)


def thumbnail_base64(frame):
    if not has_visible_frame(frame):
        return ""
    resized = cv2.resize(enhance_low_light(frame), (240, 180), interpolation=cv2.INTER_AREA)
    ok, encoded = cv2.imencode(".jpg", resized, [cv2.IMWRITE_JPEG_QUALITY, 76])
    return base64.b64encode(encoded.tobytes()).decode("ascii") if ok else ""


def save_jpeg(frame, path):
    ok, encoded = cv2.imencode(".jpg", frame, [cv2.IMWRITE_JPEG_QUALITY, 90])
    if not ok:
        return False
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as output:
        output.write(encoded.tobytes())
    return True


def open_camera(face_detector, attempt=0, preferred=None):
    # Return the first visible stream immediately. Scanning every backend and
    # reopening the selected device caused several seconds of black UI.
    api_by_name = {
        "MSMF": cv2.CAP_MSMF,
        "DSHOW": cv2.CAP_DSHOW,
        "ANY": cv2.CAP_ANY,
    }
    candidates = []
    if preferred and ":" in preferred:
        name, _, index_text = preferred.partition(":")
        try:
            preferred_index = int(index_text)
        except ValueError:
            preferred_index = None
        if name in api_by_name and preferred_index is not None:
            candidates.append((api_by_name[name], name, preferred_index))
    for api, api_name in ((cv2.CAP_MSMF, "MSMF"), (cv2.CAP_DSHOW, "DSHOW"), (cv2.CAP_ANY, "ANY")):
        for index in range(3):
            if (api, api_name, index) not in candidates:
                candidates.append((api, api_name, index))

    for api, api_name, index in candidates:
        capture = cv2.VideoCapture(index, api)
        if not capture.isOpened():
            capture.release()
            continue
        capture.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
        capture.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
        capture.set(cv2.CAP_PROP_FPS, 15)
        first = None
        second = None
        for _ in range(10):
            ok, frame = capture.read()
            if ok and has_visible_frame(frame):
                if first is None:
                    first = frame
                else:
                    second = frame
                    break
            time.sleep(0.1)
        if first is not None and second is not None:
            motion = float(cv2.absdiff(first, second).mean())
            face_detector.setInputSize((first.shape[1], first.shape[0]))
            _, faces = face_detector.detect(enhance_low_light(first))
            face_count = 0 if faces is None else len(faces)
            return capture, "{}:{}".format(api_name, index), motion, face_count
        capture.release()
    if attempt < 3:
        time.sleep(0.5)
        return open_camera(face_detector, attempt + 1, preferred)
    raise RuntimeError("未找到可用摄像头，请检查摄像头连接和 Windows 相机权限。")


class MonitorEngine:
    def __init__(self):
        self.detector = cv2.FaceDetectorYN.create(
            "ONNX",
            read_model("face_detection_yunet_2023mar.onnx"),
            "",
            (640, 480),
            0.75,
            0.3,
            5000,
        )
        self.recognizer = cv2.FaceRecognizerSF.create(
            "ONNX",
            read_model("face_recognition_sface_2021dec.onnx"),
            "",
        )
        self.reference = None
        self.entry_thumbnail = ""
        self.camera_label = ""
        self.camera_motion = 0.0
        self.camera_faces = 0
        self.camera_active = False
        self.capture = None
        self.last_release = 0.0

    def read_frame(self):
        ok, frame = self.capture.read()
        if not ok or frame is None:
            raise RuntimeError("摄像头未返回画面。")
        if not has_visible_frame(frame):
            raise RuntimeError("摄像头返回黑帧，正在重新连接。")
        return frame

    def release_camera(self):
        """Release the physical device and record that no stream is active."""
        was_active = self.camera_active
        capture = self.capture
        self.capture = None
        try:
            if capture is not None:
                capture.release()
        except Exception:
            pass
        self.camera_active = False
        if was_active:
            self.last_release = time.monotonic()

    def pause_camera(self):
        """Stop reading frames while keeping the already-open device handle.

        Some Windows UVC/DSHOW drivers cannot reliably reacquire the same device
        immediately after release. The camera is still exclusively reserved by
        this process, but no frames are read or saved until the exam starts.
        """
        self.camera_active = False

    def reopen_camera(self):
        if self.capture is not None:
            try:
                if self.capture.isOpened():
                    self.camera_active = True
                    return
            except Exception:
                pass
        self.release_camera()
        # 驱动释放不可假定是瞬时完成的。立即重开曾在 DSHOW 设备上稳定阻塞，
        # 导致开考后既没有 monitor 心跳，也无法及时响应复检命令。
        wait = CAMERA_RELEASE_COOLDOWN - (time.monotonic() - self.last_release)
        if wait > 0:
            time.sleep(wait)
        self.capture, self.camera_label, self.camera_motion, self.camera_faces = open_camera(
            self.detector, preferred=self.camera_label
        )
        self.camera_active = True

    def inspect(self, frame):
        height, width = frame.shape[:2]
        detection_frame = enhance_low_light(frame)
        self.detector.setInputSize((width, height))
        _, faces = self.detector.detect(detection_frame)
        if faces is None or len(faces) == 0:
            return {
                "face_count": 0,
                "face_area": 0.0,
                "feature": None,
                "face_row": None,
            }
        face = max(faces, key=lambda row: float(row[2]) * float(row[3]))
        feature = self.recognizer.feature(self.recognizer.alignCrop(detection_frame, face))
        area = float(face[2]) * float(face[3]) / float(width * height)
        return {
            "face_count": int(len(faces)),
            "face_area": area,
            "feature": feature,
            "face_row": face,
        }

    def similarity(self, feature):
        if self.reference is None or feature is None:
            return None
        try:
            cosine = self.recognizer.match(
                self.reference,
                feature,
                cv2.FaceRecognizerSF_FR_COSINE,
            )
            return max(0.0, min(100.0, float(cosine) * 100.0))
        except Exception:
            return None

    def start(self):
        self.capture, self.camera_label, self.camera_motion, self.camera_faces = open_camera(
            self.detector
        )
        # start() 已经打开摄像头，入场核验/复检不应再重复 reopen_camera()。
        self.camera_active = True


engine = None
commands = queue.Queue()


def command_reader():
    for line in sys.stdin:
        try:
            commands.put(json.loads(line))
        except Exception as exc:
            commands.put({"cmd": "invalid", "detail": str(exc), "line": line[:300]})
    commands.put({"cmd": "shutdown"})


def capture_verification_frame(timeout=5.0, preview=False):
    """Wait for one usable face instead of relying on a single camera frame."""
    deadline = time.monotonic() + timeout
    next_preview = 0.0
    best_frame = None
    best_result = None
    latest_frame = None
    latest_result = None
    while True:
        try:
            frame = engine.read_frame()
        except Exception:
            engine.reopen_camera()
            frame = engine.read_frame()
        result = engine.inspect(frame)
        latest_frame = frame
        latest_result = result

        now = time.monotonic()
        if preview and now >= next_preview:
            emit({
                "event": "entry_preview",
                "face_count": result["face_count"],
                "face_area": result["face_area"],
                "brightness": float(frame.mean()),
                "thumb": thumbnail_base64(frame),
            })
            next_preview = now + 0.3

        if result["face_count"] == 1 and result["feature"] is not None:
            if best_result is None or result["face_area"] > best_result["face_area"]:
                best_frame = frame
                best_result = result
            # Small frames can be detected while the candidate is still moving
            # into position. Require a basic usable size before ending early.
            if result["face_area"] >= 0.02:
                return frame, result

        if now >= deadline:
            if best_frame is not None:
                return best_frame, best_result
            return latest_frame, latest_result
        time.sleep(0.18)


def handle_entry():
    if not engine.camera_active:
        engine.reopen_camera()
    frame, result = capture_verification_frame(preview=True)
    engine.entry_thumbnail = thumbnail_base64(frame)
    if result["feature"] is not None:
        engine.reference = result["feature"]
    emit({
        "event": "entry",
        "face_count": result["face_count"],
        "face_area": result["face_area"],
        "brightness": float(frame.mean()),
        "thumb": engine.entry_thumbnail,
    })


def handle_check():
    if not engine.camera_active:
        engine.reopen_camera()
    frame, result = capture_verification_frame(4.0)
    emit({
        "event": "check",
        "face_count": result["face_count"],
        "face_area": result["face_area"],
        "similarity": engine.similarity(result["feature"]),
        "thumb": thumbnail_base64(frame),
    })


def decode_snapshot_dir(command, fallback):
    value = command.get("snapshot_dir") or ""
    if command.get("snapshot_dir_b64"):
        try:
            value = base64.b64decode(command["snapshot_dir_b64"]).decode("utf-8")
        except Exception as exc:
            emit({"event": "error", "message": "抓拍目录解码失败：" + str(exc)})
    return value or fallback


def monitor_loop(snapshot_dir, exam_no):
    next_snapshot = time.monotonic() + random.uniform(18.0, 35.0)
    next_reopen = 0.0
    next_error = 0.0
    next_inspect = 0.0
    next_preview = 0.0
    low_similarity_streak = 0
    identity_alert = False
    sequence = 0
    last_result = {"face_count": 0, "face_area": 0.0, "feature": None, "face_row": None}
    last_similarity = None
    while True:
        # 所有命令都显式分派。旧实现只认 stop/shutdown/check，其余一律静默丢弃，
        # 导致监控期间的 suspend_camera 无效、未知指令无从排查。
        try:
            command = commands.get(timeout=0.06 if engine.camera_active else 0.25)
        except queue.Empty:
            command = None

        if command is not None:
            name = command.get("cmd")
            if os.environ.get("LVDG_DEBUG_PROTOCOL") == "1":
                emit({"event": "command_received", "command": str(name),
                      "detail": command.get("detail", ""),
                      "line": command.get("line", ""),
                      "loop": "monitor"})
            if name in ("stop", "shutdown"):
                # 交卷后释放物理摄像头，否则程序不关闭时设备一直被占用。
                engine.release_camera()
                emit({"event": "camera_released"})
                if name == "shutdown":
                    commands.put(command)
                return
            if name == "check":
                handle_check()
                continue
            if name == "suspend_camera":
                engine.pause_camera()
                emit({"event": "camera_suspended"})
                continue
            if name == "resume_camera" or name == "start":
                if name == "start":
                    emit({"event": "camera_opening"})
                if name == "start":
                    snapshot_dir = decode_snapshot_dir(command, snapshot_dir)
                    exam_no = command.get("exam_no") or exam_no
                if not engine.camera_active:
                    engine.reopen_camera()
                    emit({"event": "camera_reopened"})
                    next_inspect = 0.0
                    next_snapshot = time.monotonic() + random.uniform(18.0, 35.0)
                continue
            if name == "ping":
                emit({"event": "pong"})
                continue
            emit({"event": "unsupported_command", "message": str(name)})
            continue

        if not engine.camera_active:
            # 摄像头被挂起期间不读帧、不抓拍，只等待恢复或结束指令。
            continue

        try:
            frame = engine.read_frame()
            now = time.monotonic()
            if now >= next_inspect:
                last_result = engine.inspect(frame)
                last_similarity = engine.similarity(last_result["feature"])
                if (last_result["face_count"] == 1 and last_similarity is not None
                        and last_similarity < 25.0):
                    low_similarity_streak += 1
                else:
                    low_similarity_streak = 0
                identity_alert = low_similarity_streak >= 3
                next_inspect = now + 1.15

            snapshot_path = ""
            if now >= next_snapshot:
                sequence += 1
                stamp = time.strftime("%Y%m%d_%H%M%S")
                filename = "{}_{:04d}_{}.jpg".format(exam_no or "exam", sequence, stamp)
                candidate = os.path.join(snapshot_dir, filename)
                if save_jpeg(frame, candidate):
                    snapshot_path = candidate
                next_snapshot = now + random.uniform(18.0, 35.0)

            if now >= next_preview or snapshot_path:
                emit({
                    "event": "monitor",
                    "face_count": last_result["face_count"],
                    "face_area": last_result["face_area"],
                    "similarity": last_similarity,
                    "identity_alert": identity_alert,
                    "multi_face": last_result["face_count"] > 1,
                    "snapshot": snapshot_path,
                    "thumb": thumbnail_base64(frame),
                    "timestamp": time.strftime("%Y-%m-%d %H:%M:%S"),
                })
                next_preview = now + 0.2
        except Exception as exc:
            now = time.monotonic()
            if now >= next_error:
                emit({"event": "camera_error", "message": str(exc)})
                next_error = now + 2.0
            if now >= next_reopen:
                try:
                    engine.reopen_camera()
                    emit({"event": "camera_reopened"})
                    next_inspect = 0.0
                except Exception as reopen_exc:
                    engine.release_camera()
                    emit({"event": "camera_error", "message": str(reopen_exc)})
                next_reopen = now + 3.0

        time.sleep(0.06)


def main():
    global engine
    # 主程序通过管道发送 UTF-8 JSON；Windows 中文系统的默认 stdin 编码
    # 可能是 GBK，若不显式统一，包含中文用户名/目录的抓拍路径会被解坏。
    if hasattr(sys.stdin, "reconfigure"):
        sys.stdin.reconfigure(encoding="utf-8")
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8")

    threading.Thread(target=command_reader, daemon=True).start()
    try:
        engine = MonitorEngine()
        engine.start()
        preview_frame = engine.read_frame()
        emit({
            "event": "ready",
            "camera": True,
            "camera_device": engine.camera_label,
            "camera_motion": engine.camera_motion,
            "camera_faces": engine.camera_faces,
            "face_count": engine.camera_faces,
            "brightness": float(preview_frame.mean()),
            "thumb": thumbnail_base64(preview_frame),
        })
    except Exception as exc:
        emit({"event": "fatal", "message": str(exc)})
        return

    while True:
        try:
            command = commands.get(timeout=0.25)
        except queue.Empty:
            continue

        name = command.get("cmd")
        if os.environ.get("LVDG_DEBUG_PROTOCOL") == "1":
            emit({"event": "command_received", "command": str(name),
                  "detail": command.get("detail", ""),
                  "line": command.get("line", ""),
                  "loop": "main"})
        try:
            if name == "entry":
                handle_entry()
            elif name == "check":
                handle_check()
            elif name == "start":
                emit({"event": "camera_opening"})
                snapshot_dir = decode_snapshot_dir(command, "")
                if not engine.camera_active:
                    engine.reopen_camera()
                    emit({"event": "camera_reopened"})
                monitor_loop(
                    snapshot_dir or os.getcwd(),
                    command.get("exam_no") or "exam",
                )
            elif name == "suspend_camera":
                engine.pause_camera()
                emit({"event": "camera_suspended"})
            elif name == "resume_camera":
                if not engine.camera_active:
                    emit({"event": "camera_opening"})
                    engine.reopen_camera()
                    emit({"event": "camera_reopened"})
            elif name == "stop":
                engine.release_camera()
                emit({"event": "camera_released"})
            elif name == "shutdown":
                break
            elif name == "ping":
                emit({"event": "pong"})
            else:
                emit({"event": "unsupported_command", "message": str(name)})
        except Exception as exc:
            emit({"event": "error", "message": str(exc)})

    engine.release_camera()


if __name__ == "__main__":
    main()
