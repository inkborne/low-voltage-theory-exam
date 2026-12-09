# 人脸模型

ONNX 模型不提交到 Git，以避免仓库包含约 39 MB 的二进制文件。请在仓库根目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\fetch-models.ps1
```

| 文件 | SHA-256 |
|---|---|
| `face_detection_yunet_2023mar.onnx` | `8F2383E4DD3CFBB4553EA8718107FC0423210DC964F9F4280604804ED2552FA4` |
| `face_recognition_sface_2021dec.onnx` | `0BA9FBFA01B5270C96627C4EF784DA859931E02F04419C829E83484087C34E79` |

两个模型来自 [OpenCV Zoo](https://github.com/opencv/opencv_zoo)，按 Apache-2.0
许可证分发。模型只在本机内存中用于人脸检测与一致性比对。

`scripts\build.ps1` 会在编译前按上表 SHA-256 校验两个模型，并把它们放入内置运行时
压缩包的 `models\` 目录；同时写入 `runtime-manifest.json` 记录运行时布局与监控协议
标记。模型文件本身不提交、也不单独随 EXE 分发。
