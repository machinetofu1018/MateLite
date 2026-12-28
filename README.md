# 伴侣轻跑 · MateLite 2.0

![版本](https://img.shields.io/badge/release-2.0.0-e884a7) ![平台](https://img.shields.io/badge/Windows-x64-0078d4) ![技术栈](https://img.shields.io/badge/C%23-WPF-512bd4) ![协议](https://img.shields.io/badge/license-MIT-63d297)

**伴侣轻跑（MateLite 2.0）** 是一款面向抖音游戏主播与 Live2D 主播的轻量开源 Windows 性能优化工具。  
针对抖音无法直接使用 OBS 推流、而官方「抖音直播伴侣」因 Electron 多进程空转、常驻特效合成、高复杂度 NVENC 预设以及 VTS/面捕争抢核心与显卡导致的掉帧卡顿问题，MateLite 2.0 从**硬件核心隔离、伴侣编码/合成瘦身、Live2D 全链路降载、系统调度体检**四个维度真正释放电脑性能，让直播伴侣更接近 OBS 的流畅手感。

---

## 为什么 2.0 要推倒重做？

通过本机实战排查（Ryzen 7 5800X3D + RTX 4070 Ti + APEX + Live2D），我们发现了旧版（0.4 / 0.5）收效甚微的真实原因：
- 抖音直播伴侣主进程显式禁用了 Chromium 全部后台休眠开关（`disable-renderer-backgrounding` / `disable-background-timer-throttling` / `disable-backgrounding-occluded-windows`），单纯最小化窗口或降低进程优先级无法阻止网页进程在后台抢核。
- 真正吃掉 GPU 3D 与 CPU 的核心大户并非伴侣界面 3D（仅 `~0.2%`），而是 **VTube Studio + NVIDIA 面捕（合计 ~10.8% CPU + ~7.6% 3D）** 与 **`MediaSDK_Server` 采集合成（~7.5% 3D，叠加 `NVENC preset p6` 与常驻 `useEffectComposer`）**。
- 旧版硬编码伴侣版本号与 19 个插件 DLL 哈希，只要伴侣更新就会失效。

因此，**MateLite 2.0 彻底抛弃无效的“安慰剂”与硬编码搬运，重构为极简 3 页、跨版本自适应、直击真实瓶颈的新一代加速引擎。**

---

## 核心功能（极简 3 页）

### 1. ⚡ 一键轻跑（实时核心隔离 + 瓶颈透视）
- **智能 CPU 核心拓扑识别**：自动识别 Intel 混合大小核（隔离至 E-Core）或 AMD 多核单/双 CCD（如 5800X3D 自动隔离至末 2 颗物理核，将前 6 核与 3D V-Cache 干净留给游戏）。
- **Win32 CPU Sets 软隔离 + Job Object 硬限速**：仅对伴侣 Electron 渲染进程施加 **15% CPU 硬上限** 与核心隔离，并可选隔离 VTS 与 NVIDIA 面捕；**严密保护 `MediaSDK_Server`（编码合成）、`RemoteAudioHost`（音频）与游戏进程**，绝不导致推流掉帧。
- **实时瓶颈拆解表**：按伴侣界面、采集合成、VTube Studio、NVIDIA 面捕、OBS、游戏分列实时 CPU / GPU 3D / 编码 / 内存，一眼定位谁在拖慢电脑。
- **安全启动编排**：一键按验证稳定的顺序启动 VTS → 抖音直播伴侣，避免共享纹理透明失效。

### 2. 🛠 核心优化（全部支持事务备份与一键字节级还原）
- **抖音直播伴侣瘦身（跨版本动态识别，不再写死版本号）**：
  - 将 NVENC 预设从 `p6` 调整为 `p4` 并关闭 `lookAhead` / `psychoVisualTuning`，把编码负载留在空闲的独立 NVENC 硅片，减少与游戏争抢 3D/CUDA 算力；
  - 停用常驻特效合成器（`useEffectComposer`）与飞行礼物引擎（`useLynxFlyMicGift`）；
  - 一键关闭 5 项后台 AI 分析流与花哨礼物/活动动效；
  - 自动对齐游戏与 VTS 捕获源至 60 FPS，并检测重复或隐藏的游戏捕获源。
- **VTube Studio & NVIDIA 面捕全链路降载**：
  - 关闭 `Config_SetGPUPriority`（停止 VTS 与游戏争抢显卡高优先级）；
  - 将 NVIDIA 面捕输入从 `1920×1080 / Level_6` 降载至 `1280×720`（或 `640×480`）`Level_4`，大幅释放 CPU 与 GPU 3D；
  - 限制 VTS 窗口分辨率至 `1280×720`（避免 `2560×1440` 四倍像素透明缩放开销）、压缩单模型遮罩至 `4K/64`、关闭闲置麦克风录音标记；
  - 支持一键开关 **Spout2 透明直通**（配合伴侣内置的 `SpoutPlugin.dll`）。
- **Windows 直播环境体检**：一键开关 Windows 游戏模式，检测 HAGS、GameDVR、电源计划及本机 OBS 参数基线。

### 3. 📊 极速验证（60 秒量化前后收益）
- **免 RTSS 也能测**：「直播链路 60 秒」无需启动游戏或安装微星小飞机/RTSS，直接对比伴侣优化前后或伴侣 vs OBS 的真实 CPU 与 GPU 3D 开销。
- **游戏实战 60 秒**：自动识别游戏前台（切出自动暂停计时），若本机运行 RTSS 则只读附带平均帧率、1% Low、P99 帧时间与 >33.3ms 长帧数。
- **自动前后差值对比**：选中任意两份记录，自动计算直播链路 CPU、GPU 3D、采集合成 3D、VTS+面捕以及帧率变化并标出 `[改善]` / `[变差]`。

---

## 快速上手

1. 下载并运行 `MateLiteSuite.exe`（Windows 10/11 x64，无需安装额外运行库）。
2. 在 **「核心优化」** 中确认勾选项：
   - 先完全退出抖音直播伴侣和 VTube Studio，点击 **「应用全部推荐优化」**（首次修改自动创建字节级原备份，随时可点 **「一键还原全部」**）；
   - 点击 **「一键开启 Windows 游戏模式」**。
3. 回到 **「一键轻跑」**，点击 **「安全启动伴侣」**，再点击 **「开启实时核心隔离」**（如伴侣以管理员运行，仅按提示为后台隔离进程授权一次即可）。
4. 可在 **「极速验证」** 中分别跑 60 秒对比优化前后的真实降载效果。

---

## 从源码构建

在 Windows x64 上使用系统自带 .NET Framework 4.x 编译器（`Framework64\v4.0.30319\csc.exe`），零 NuGet 依赖，在项目根目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\src\build.ps1
.\MateLiteSuite.exe
```

运行自动化自检（含拓扑识别、实机子进程 CPU Sets + Job Object 限速往返、伴侣/VTS 隔离目录配置写入与字节级还原测试及 UI 截图）：

```powershell
.\MateLiteSuite.exe --test
```

### 源码架构

```text
src/
├── Program.cs               # 单实例、托盘唤醒与 CLI 分发（--worker / --test）
├── Core/
│   ├── AppPaths.cs          # 动态版本发现（无硬编码版本号）与字节级事务备份
│   ├── CpuTopology.cs       # Win32 CPU 拓扑检测（大小核 / AMD CCD 自动隔离计算）
│   ├── CoreIsolator.cs      # Win32 CPU Sets + Job Object 软限速 + 命名管道守护进程
│   ├── MateOptimizer.cs     # 抖音直播伴侣编码/特效合成/AI/礼物/捕获优化器
│   ├── VtsOptimizer.cs      # VTube Studio & NVIDIA 面捕全链路降载器
│   ├── SystemTuner.cs       # Windows 游戏模式 / HAGS / OBS 参数基线体检
│   └── Telemetry.cs         # NVML + Win32 实时监控、可选 RTSS 帧率与 60 秒对比引擎
├── UI/
│   ├── Theme.cs             # 极夜暮樱深色设计系统
│   ├── MainWindow.cs        # 3 页精简壳层、系统托盘与动画 Toast 通知
│   ├── HomePage.cs          # 第 1 页：一键轻跑与实时瓶颈拆解
│   ├── TunePage.cs          # 第 2 页：核心优化与一键还原
│   └── VerifyPage.cs        # 第 3 页：60 秒极速验证与前后对比
└── Tests/
    └── SelfTest.cs          # 全链路非破坏自动化验证套件
```

---

## 安全与免责声明

- 本工具为独立开源项目，与抖音直播伴侣、VTube Studio、OBS Studio 及 RTSS 开发方无任何隶属关系。
- 本工具**不注入游戏进程、不读写游戏内存、不修改反作弊组件或驱动文件**，仅通过标准 Windows 调度 API 与本地 JSON 配置文件工作。
- 所有本地配置改动均支持字节级原备份与一键还原。

## 开源许可

本项目采用 [MIT 许可证](LICENSE)。
