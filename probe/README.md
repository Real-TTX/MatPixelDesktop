# A native canvas for MatPixel: the measuring experiment

The question: does MatPixel Desktop get noticeably better when its canvas is native instead of the page in the browser of the system?
This folder is no part of the program. The branch `probe/native-canvas` is never merged and publishes nothing; every push only measures (`.github/workflows/probe.yml`).

## What is here

- `NativeCanvas/Core`: the canvas of the web editor (`core/gpu.js`, `engine.js`, `stroke.js` …) in C# on OpenGL: tiles, layers, 17 blend modes, brush, eraser, pressure, undo. The programs of the graphics card are those of the
  web editor, taken over unchanged by `shaders.mjs`. Without masks, groups, adjustments, effects, text, shapes, selection and files.
- `NativeCanvas/Window`: a window with three ways to compare. *Direct*: a child window with a picture of its own (Windows only). *Control*: a control of Avalonia (`OpenGlControlBase`). *Web*: the editor of today in WebView2 or WKWebView.
- `web/`: the same in Playwright's headless shell.

`dotnet run --project probe/NativeCanvas -c Release` opens the window; the other commands stand at the top of `Program.cs`.

## Results (26.12.2026)

**Pixels.** The same file on both sides. Windows (Radeon 610M): every pixel of the 17 blend modes, the painted layer and the finished picture is equal. Mac (M6, WKWebView): equal but for one pixel of 1.65 million, by 1 of 255; the preview
below 100 % differs by up to 8, because OpenGL and Metal make small pictures differently.

**Work per frame**, 24 megapixels, 4 full layers, canvas 1920 × 1080, brush 200 px, median (95 %) in ms:

| | paint, whole picture | paint, 100 % | move, whole picture | move, 100 % |
|---|---|---|---|---|
| Windows native | 1.0 (1.6) | 1.0 (1.1) | 8.9 (10.1) | 8.3 (8.9) |
| Windows WebView2 | 1.4 (3.2) | 1.5 (2.4) | 9.1 (11.4) | 9.3 (10.8) |
| Mac native | 0.7 (2.3) | 0.5 (1.2) | 2.3 (3.0) | 1.4 (1.7) |
| Mac WKWebView (clock of 1 ms) | 1 (2) | 0 (1) | 1 (2) | 1 (2) |

**From the hand to the screen**, a movement until the brush is there, median in ms, range over the runs of 48 movements each:

| | mouse | pen |
|---|---|---|
| Windows native, window of its own | 14.7 – 16.6 | 14.6 – 17.7 |
| Windows web (today) | 17.5 – 20.0 | 17.7 – 21.1 |
| Windows native, control of Avalonia | 26.5 – 28.6 | 35.4 – 41.3 |
| Mac web (today) | 3.4 – 4.4 | – |
| Mac native, control of Avalonia | 10.1 – 12.5 | – |

Windows: a computer of GitHub with a real desktop but a software graphics card, seen by Desktop Duplication (the time of the composition). Mac: own pictures of the window every 0.6 ms behind a locked screen; the time until the window server
has the picture, not until the display shows it. Compare the ways of one system with each other, not Windows with the Mac. `desynchronized` in the page did not help (21 – 25 ms).

The first touch of a stroke (6 for each run, so only a hint) is seen sooner in the page: 24 – 32 ms on Windows, 30 – 62 ms in the native window, 46 – 64 ms in the control.

**The pen**, one stroke of 240 points with growing pressure:

| | 240 points a second | about 1000 a second |
|---|---|---|
| Windows native, window of its own | all | all |
| Windows web | 222 – 228 | 98 – 186 |
| Mac native | all, with pressure and tilt | |
| Mac web | all, but as a mouse: **no pressure, no tilt** | |

**Start and memory** (Windows): canvas ready after 2.1 – 2.6 s native, 1.7 – 4.7 s web; with the picture above 1.2 GB native, 1.5 GB web.

## What it says

1. Speed is no reason for a native canvas: the browser draws the same picture in nearly the same time, on the same graphics card.
2. The delay is hardly one: a window of its own saves 1 – 4 ms on Windows while the brush moves, less than a quarter of a frame at 60 Hz. The obvious way, a control of Avalonia, is even slower than the page on both systems.
3. A window of its own is a native view like the browser: nothing of Avalonia can lie above it either.
4. The pen is a reason on a Mac: WKWebView reports it as a mouse. The program itself gets pressure and tilt there and could hand them to the page.
5. Both sides end a line half way between the last two points of the hand and catch up with the next one. Drawing the rest up to the pointer for the moment helps every way and costs little.

## Not measured

A real pen and a real hand; the delay on a real graphics card and display (the computers were locked or without a session); a window of its own on a Mac; eight layers.
