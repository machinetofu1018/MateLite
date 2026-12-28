# 版本记录

## 2.0.0 架构重构版（2026-12-28）

### 架构与体验重塑
- **彻底推倒重构为模块化 3 页极简架构**（`一键轻跑` / `核心优化` / `极速验证`），取代旧版 10 页实验台与单体 `partial class Studio`，采用结构化命名管道 JSON IPC 取代 104 字节裸内存偏移通信。
- **彻底解除版本号与 DLL 哈希硬编码**：改为动态读取 `launcher_config.json` 与运行进程路径，跨伴侣版本自适应；废弃无明显收益的 19 插件 DLL 搬运与高风险裸 NVAPI 锁界面帧率。

### 全新核心性能优化引擎
- **多核 CPU 智能隔离引擎（`CoreIsolator` + `CpuTopology`）**：自动识别 Intel 大小核或 AMD 多核拓扑（如 5800X3D 自动隔离至末 2 物理核），通过 Win32 `SetProcessDefaultCpuSets` 与 **Job Object 15% CPU 硬限速** 隔离伴侣 Electron 渲染进程与 Live2D/面捕，同时严密保护 `MediaSDK_Server` 推流与音频进程。
- **抖音直播伴侣深度瘦身（`MateOptimizer`）**：新增 NVENC 预设 `p6 → p4`（减少 CUDA/3D 抢占）、停用常驻特效合成器（`useEffectComposer`）与飞行礼物引擎、一键关闭 5 项后台 AI 流与礼物动效、捕获源对齐 60 FPS，及安全启动顺序编排。
- **VTube Studio & NVIDIA 面捕全链路降载（`VtsOptimizer`）**：一键关闭 VTS `Config_SetGPUPriority` 抢卡优先权、面捕输入降载至 `720p/480p + Level_4`、限制 720p 窗口、遮罩压缩至 4K/64，并支持开关 Spout2 直通（对接伴侣内置 `SpoutPlugin.dll`）。
- **Windows 系统体检与极速 60 秒对比**：支持一键开启 Windows 游戏模式，保留免 RTSS 即可运行的 60 秒直播/游戏对比验证与自动收益差值计算。

---

## 0.4.1 / 0.4 历史预览版

- 多游戏场景隔离、普通直播与 Live2D 模式分离、实时进程负载榜与 MIT 协议开源发布（历史发布包保留于本地归档，Git 历史可回溯）。
