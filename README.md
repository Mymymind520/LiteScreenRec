# 轻录 QingLu 1.1.0

一款中文 Windows x64 免安装录屏工具，支持整屏、矩形选区和单一应用窗口。输出无音轨的 H.264 MP4，按实际开始录制的本地时间命名。

直接运行 [QingLu.exe](portable/QingLu.exe)。图标、界面与计算着色器均嵌入 EXE。操作方式和快捷键见 [使用说明](portable/使用说明.txt)。

## 两种录制方式

**仅录变化帧** 适合压缩有长时间停顿的工作演示。保留首帧，随后仅保存与上一帧不同的画面。每一帧播放 1/30 秒。即便静止 10 分钟，也只占 1 帧。A → B → A 的往返变化会按原顺序留下 3 帧，成片 0.1 秒。鼠标、光标闪烁和时钟也可能造成变化。

**固定 30 FPS** 按实际时间录制，保留停顿。两种模式的文件都使用 30 FPS。录制浮条在仅录变化帧模式下同时显示实录用时与成片时长。

![轻录主界面](docs/change.png)

## 系统与构建

目标系统为 64 位 Windows 10 2004 或更新版本、Windows 11。需要系统的 .NET Framework 4.8、Windows Graphics Capture、Direct3D 11 和 Media Foundation。Windows N 版或精简系统可能缺少媒体功能包。

在源码目录的 Windows PowerShell 中执行以下命令。

~~~powershell
.\build.ps1
~~~

脚本使用 Windows 自带的 Framework64 C# 编译器和 System32 下的 WinMetadata，输出到 portable\QingLu.exe。无需安装 Visual Studio、.NET SDK、NuGet 包或 FFmpeg。图标源文件为 src\MakeIcon.ps1，仓库已包含生成的 ICO，常规构建直接使用它。

## 录制过程

- App.cs 和 Main.xaml 实现主窗口、悬浮条、停止热键和偏好设置。录制时通过 WDA_EXCLUDEFROMCAPTURE 排除浮条，调用失败会提示移出选区。
- Selection.cs 使用屏幕物理坐标实现移动、缩放和键盘微调，支持多屏和负坐标。选区截图只在选取期间暂存于内存。一个矩形应位于同一显示器内，应用窗口则直接按 HWND 捕获。
- Native.cs 与 Recorder.cs 通过 Windows.Graphics.Capture 取得画面。固定模式按实录时间填帧。仅录变化帧时由新画面事件驱动，连续变化时按 30 FPS 的节奏取最新画面，静止时不延长上一帧。
- Gpu.cs 与 Convert.hlsl 用 D3D11 计算着色器在 GPU 裁剪、逐像素比较 RGB 并转换为 BT.709 NV12。仅录变化帧时先读回 4 字节标记，画面相同时省去完整的 NV12 回读和编码。D3D 硬件设备不可用时尝试 WARP。
- Mp4.cs 按已写入的帧序号为每帧分配连续时间戳，成片时长等于帧数除以 30。允许 Media Foundation 选择硬件 H.264 编码器，实际选择取决于系统和显卡驱动。输出使用 4:2:0 偶数尺寸。超出单边 4096 或总计 8,847,360 像素的来源会等比缩小，录制中窗口大小变化沿用初始画布。
- Timeline.cs 只处理本程序生成的单视频轨 MP4 尾部元数据。它补充 BT.709 色彩标记，保留编码器的连续时间戳。录制结束后在同一目录改为最终文件名，已存在的文件不会被覆盖。

## 测试

在交互式 Windows 桌面运行。测试会显示短暂的纯色测试窗，区域测试时请勿遮挡它或把鼠标移入。输出保存在 build 子目录。

~~~powershell
.\build.ps1 -Test
.\build\Check.exe window-bench-static-long
.\build\Check.exe window-bench-pause
.\build\Check.exe region-static
.\build\Check.exe region-low
.\build\Check.exe window-fixed-high
.\build\Check.exe window-resize
.\build\Check.exe window-bench-fixed-motion
.\build\Check.exe window-bench-motion
.\build.ps1 -UiTest
.\build\UiCheck.exe
.\build\UiCheck.exe .\portable\QingLu.exe
~~~

最后一条命令经过正式程序入口加载并关闭主界面。UiCheck 的选区测试用纯色背景模拟拖动、缩放、移动，录制测试通过触发按钮录制自建测试窗口中的一块区域。相关结果见 [测试记录](docs/测试记录.md)。

## 接口参考

- [Windows 屏幕捕获](https://learn.microsoft.com/windows/uwp/audio-video-camera/screen-capture)
- [Win32 按窗口创建捕获对象](https://learn.microsoft.com/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createforwindow)
- [Media Foundation Sink Writer 参数](https://learn.microsoft.com/windows/win32/medfound/sink-writer-attributes)
