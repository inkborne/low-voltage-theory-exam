# Third-Party Notices

This project is an unofficial local practice tool. It is not affiliated with,
endorsed by, or certified by any examination authority.
The complete use, privacy, biometric, monitoring and liability disclaimer is in
`DISCLAIMER.md`. Do not use this project unless you accept that disclaimer.

## Bundled in the standalone release

The generated single-file executable embeds a portable Python monitor runtime.
The runtime contains its own upstream license files. `build.ps1` writes a
`runtime-manifest.json` into the archive recording the runtime layout, the
location of `cv2`, and the monitor protocol marker; the main program verifies
that marker before reusing an extracted cache. Redundant standard-library test
files, bytecode caches and Python news/selftest files are stripped from the
archive before compilation.

| Component | Version | License | Source |
|---|---:|---|---|
| Python | 3.12.10 | Python Software Foundation License 2.0 | https://www.python.org/ |
| NumPy | 2.5.3 | BSD-3-Clause and bundled component licenses | https://numpy.org/ |
| opencv-python | 5.0.0 | MIT; bundles OpenCV under Apache-2.0 and other notices | https://github.com/opencv/opencv-python |
| OpenCV | 5.0.0 | Apache-2.0 | https://opencv.org/ |

When preparing the portable runtime, the following upstream notice files are
redistributed inside `monitor_runtime.zip`:

- `LICENSE.txt` (Python)
- `cv2/LICENSE.txt` (opencv-python)
- `cv2/LICENSE-3RD-PARTY.txt` (OpenCV and bundled dependencies)
- NumPy license files under the installed NumPy package

## Models downloaded separately

| Model | License | Source |
|---|---|---|
| YuNet face detection | Apache-2.0 | https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet |
| SFace face recognition | Apache-2.0 | https://github.com/opencv/opencv_zoo/tree/main/models/face_recognition_sface |

The Apache-2.0 license text is included at `LICENSES/Apache-2.0.txt` and is
also placed inside generated monitor runtimes.

## Question data

The question data in `src/bank.json` is provided by the project author and is
excluded from the project's MIT code license. It may only be used to build,
run and personally study this application. Unauthorized reproduction,
redistribution, mirroring or inclusion in another product is prohibited.
See `QUESTION_BANK_LICENSE.md` for the complete terms.

The explanations in `src/explanations.json` and the selected question set in
`src/error-prone.json` are derived data and are covered by the same restricted
data license. See `docs/question-bank-notes.zh-CN.md` for the known
answer/standard conflicts.

## Microsoft .NET Framework

The application is compiled against Microsoft .NET Framework 4.x libraries.
The framework is supplied by Windows and is not bundled as a separate runtime.
