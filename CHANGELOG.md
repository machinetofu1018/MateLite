# 版本记录

## 0.6.0 架构与视觉重塑预览版（2026-12-28）

> 说明：在功能与实测收益最终定型前，统一采用 `0.x` 预览版迭代，定型后发布 `1.0.0` 正式版。

### 全新视觉设计与矢量数据图表
- **极夜青蓝（Obsidian Slate + Electric Cyan/Emerald）视觉重塑**：告别旧版灰紫配色、默认白框勾选框与 emoji 侧栏，全面升级为自定义现代拨动开关（Pill Toggle Switch）、细长暗色滚动条与 MDL2 矢量导航。
- **原生 WPF 矢量可视化组件（`UI/Charts.cs`）**：
  - 实时 60 秒双曲线梯度面积图（直播链路 CPU & GPU 3D）与 KPI 迷你走势曲线；
  - 物理 CPU 核心拓扑热力视图（直观展示游戏独占核心与后台隔离核心）；
  - 组件耗时拆解内嵌比例进度条；
  - 60 秒验证页全新分组水平柱状对比图与绿/红收益胶囊。

### 架构重构与真实性能引擎
- **彻底推倒旧版 10 页实验台与单体 `partial class Studio`**：拆分为模块化 `Core` / `UI` / `Tests`，采用结构化命名管道 JSON IPC 取代 104 字节裸内存偏移通信；彻底移除硬编码伴侣版本号与 19 插件 DLL 哈希搬运及裸 NVAPI 锁界面帧率。
- **多核 CPU 智能隔离引擎（`CoreIsolator` + `CpuTopology`）**：自动识别 Intel 大小核或 AMD 多核拓扑（如 5800X3D 自动隔离至末 2 物理核），通过 Win32 `SetProcessDefaultCpuSets` 与 **Job Object 15% CPU 硬限速**隔离伴侣 Electron 渲染进程与 Live2D/面捕，严密保护 `MediaSDK_Server` 推流与音频进程。
- **抖音直播伴侣深度瘦身（`MateOptimizer`）**：动态读取伴侣版本，支持 NVENC 预设 `p6 → p4`、停用常驻特效合成器（`useEffectComposer`）与飞行礼物、关闭后台 AI 流与礼物动效、对齐 60 FPS 捕获及安全启动编排。
- **VTube Studio & NVIDIA 面捕全链路降载（`VtsOptimizer`）**：关闭 `Config_SetGPUPriority` 抢卡优先权、面捕输入降载至 `720p/480p + Level_4`、限制 720p 窗口、遮罩压缩至 4K/64，并支持开关 Spout2 直通（对接伴侣内置 `SpoutPlugin.dll`）。
- **Windows 游戏模式体检与免 RTSS 60 秒验证**：一键开启 Windows 游戏模式，支持无 RTSS 直接跑 60 秒伴侣/OBS 对比。

---

## 0.4.1 / 0.4 历史预览版

- 多游戏场景隔离、普通直播与 Live2D 模式分离、实时进程负载榜与 MIT 协议开源发布（历史发布包保留于本地归档，Git 历史可回溯）。
