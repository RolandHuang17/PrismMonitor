<div align="center">

<img src="docs/assets/logo.png" alt="PrismMonitor Logo" width="104" height="104" />

# PrismMonitor

**极致轻量、高颜值的 Windows 11 系统性能监控、Clash/Mihomo 直连梯子分流与无注入帧率监测工具**

*`0.72 MB` 单文件极简架构 · 核心零第三方 NuGet 依赖 · 零内核驱动 · 任务栏 `0 px` 零抖动*

[English](./README.md) · **简体中文**

<p>
  <a href="https://github.com/RolandHuang17/PrismMonitor/releases">
    <img src="https://img.shields.io/github/v/release/RolandHuang17/PrismMonitor?style=for-the-badge&color=38BDF8&label=Release" alt="Release" />
  </a>
  <a href="https://github.com/RolandHuang17/PrismMonitor/actions/workflows/ci.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/RolandHuang17/PrismMonitor/ci.yml?branch=main&style=for-the-badge&logo=githubactions&logoColor=white&label=CI" alt="CI" />
  </a>
  <img src="https://img.shields.io/badge/Windows_11-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-8.0_WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8 WPF" />
  <img src="https://img.shields.io/badge/单文件体积-0.72_MB-38BDF8?style=for-the-badge" alt="0.72 MB" />
  <img src="https://img.shields.io/badge/外部依赖-Zero_NuGet-A78BFA?style=for-the-badge" alt="Zero NuGet" />
  <img src="https://img.shields.io/badge/内核驱动-零驱动-34D399?style=for-the-badge" alt="Zero Kernel Drivers" />
  <img src="https://img.shields.io/badge/单元测试-50%2F50_通过-10B981?style=for-the-badge" alt="50/50 Passing" />
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/RolandHuang17/PrismMonitor?style=for-the-badge&color=64748B" alt="License" />
  </a>
  <a href="https://github.com/RolandHuang17/PrismMonitor/stargazers">
    <img src="https://img.shields.io/github/stars/RolandHuang17/PrismMonitor?style=for-the-badge&color=FBBF24" alt="Stars" />
  </a>
</p>

[核心特性](#-为什么选择-prismmonitor) ·
[界面预览](#-界面效果展示) ·
[轻量化实测](#-v200-实测性能与轻量化对比) ·
[同类对比](#-与热门开源监控软件对比) ·
[系统架构](#-系统架构) ·
[快速开始](#-快速开始与命令) ·
[常见问题](#-常见问题)

<br />

<img src="docs/assets/hero-banner.png" alt="PrismMonitor v2.0.0 Studio Showcase" width="100%" />

</div>

---

## ✨ 为什么选择 PrismMonitor？

传统 Windows 监控软件往往面临三个痛点：**看不清哪些流量走了直连/哪些走了代理**、**打包 Electron 或加载敏感驱动（`PawnIO` / `Npcap`）导致臃肿与反作弊冲突**、或**嵌入 Windows 11 任务栏时宽度不断抖动挡图标**。**PrismMonitor v2.0** 将纯 Win32 系统遥测、Clash Verge / Mihomo 命名管道实时剖析与现代化 Fluent Glass 界面融为一体，最终浓缩成 **`0.72 MB` 零外部依赖单文件**。

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>🌐 进程级「直连 vs 梯子」双轨分流</h3>
      原生直连 <b>Clash Verge / Mihomo</b> 命名管道（<code>\\.\pipe\verge-mihomo-*</code>），联动 Windows TCP/UDP 端口表与原生 Win32 内核 ETW（<code>NetworkTCPIP</code>）。精准拆解每个应用的直连与代理速率、今日/近 7 日堆叠柱状图、出口节点占比，支持在 TUN 模式下杜绝代理内核重复记账，并可<b>右键一键踢断单条或整应用代理连接</b>、导出 UTF-8 CSV 及非阻塞测延迟。
    </td>
    <td width="50%" valign="top">
      <h3>📌 任务栏常驻 0 抖动 + Fluent 托盘</h3>
      Windows 11 任务栏采用定宽固定网格（<code>SizeToContent="Manual"</code> + 物理像素缓存 <code>SetWindowPos</code>），彻底做到 <b>0 px 漂移</b>；支持深浅任务栏自动反色、三种视觉样式（微进度条 / 极简文字 / 纯净网速）及 Explorer 重启自恢复。完全移除 WinForms 依赖，改用纯 Win32 <code>Shell_NotifyIconW</code> + 自研深浅双色 Fluent 托盘卡片弹窗。
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🪶 0.72 MB · 零 NuGet · 零内核驱动</h3>
      v2.0.0 用自研纯 Win32 <code>advapi32.dll</code> 引擎（<code>NativeEtwSession</code>）彻底替换约 5 MB 的 <code>TraceEvent</code> 依赖栈；启用 WPF <code>SoftwareOnly</code> 渲染与零着色器光晕，并实现多窗体按需懒加载、收起即清空表格引用与图标缓存、后台常驻仅跑 <code>0.03 ms</code> NVML 快路径，使主程序与遥测模块达成 <b>0 外部 NuGet 包</b>与<b>零内核驱动</b>。
    </td>
    <td width="50%" valign="top">
      <h3>🎮 无注入游戏帧率与深层硬件遥测</h3>
      基于纯 Windows ETW（<code>DXGI</code> / <code>D3D9</code>）外部捕获前台窗口 <b>FPS</b>、<b>1% Low</b>、<b>0.1% Low</b> 与帧时间波动曲线，支持 <code>Alt+F12</code> 点击穿透悬浮 Game HUD。同时通过 <code>nvml.dll</code> + PDH 监测 NVIDIA 显卡负载/显存/功耗/频率、通过 <code>NtQuerySystemInformation</code>（~0.02 ms）渲染 16 核单核柱状图、监测每进程磁盘 I/O 与笔记本电池健康，并内置防误伤前后台安全内存清理。
    </td>
  </tr>
</table>

---

## 🎨 界面效果展示

<div align="center">

<img src="docs/assets/tray-taskbar-showcase.png" alt="PrismMonitor 托盘弹出卡片、零抖动任务栏与桌面悬浮胶囊" width="100%" />

<br /><br />

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_overview.png" alt="总览仪表盘" />
      <br /><sub><b>总览仪表盘</b> — Catmull-Rom 平滑双曲线、单核柱状条、GPU 功耗显存与 FPS/电池卡片</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_network.png" alt="网络与梯子分流" />
      <br /><sub><b>网络与梯子分流</b> — 7 日流量堆叠柱图、节点占比排行、按进程分流与右键断开实时连接</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_compute.png" alt="CPU / GPU / 内存 / 磁盘" />
      <br /><sub><b>硬件计算明细</b> — 支持按应用聚合 / PID 展开、磁盘 I/O 与 GPU 引擎查看、1 Hz 防跳滚动</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_settings.png" alt="系统设置" />
      <br /><sub><b>系统设置</b> — 5 套主题（支持跟随 Win11 系统）、任务栏样式切换、指定监控网卡与告警阈值</sub>
    </td>
  </tr>
</table>

</div>

> **5 套内置主题模式**：`DarkGlass`（深邃黑曜默认） · `LightGlass`（浅色云母） · `NordFrost`（北欧极光霜） · `CyberMidnight`（赛博霓虹） · `System`（实时跟随 Windows 深浅模式）。

---

## 📊 `v2.0.0` 实测性能与轻量化对比

以下数据均在 **Windows 11 x64** 真机开启任务栏常驻监控、`NVML` 与 `Clash Verge (Mihomo)` 在线状态下实测所得：

| 评测指标 | `v1.9.0`（独立打包版） | `v2.0.0`（零依赖极简版） | 优化幅度 |
| :--- | :---: | :---: | :---: |
| **单文件体积 (`PrismMonitor.App.exe`)** | `65.63 MB` | **`0.721 MB`** (`756,395 B`) | **缩小 98.9%** |
| **工程工作目录总大小（不含 `.git`）** | `78.27 MB` | **`13.25 MB`** | **缩小 83.1%** |
| **静态物理内存 (`WorkingSet64`)** | `73.59 MB` | **`57.89 MB`** | **降低 21.3%** |
| **静态私有提交内存 (`PrivateMemorySize64`)** | `100.38 MB` – `204.46 MB` | **`79.77 MB`** | **最高降低 61.0%** |
| **系统内核句柄数 (`Handles`)** | `807` – `909` | **`673`** | **减少 16.6% – 25.8%** |
| **5 秒后台静默平均 CPU 占用** | `0.059%` | **`0.098%` – `0.215%`** | 几乎零占用 |
| **任务栏 3 秒连续采样抖动（7 次）** | `0 px` 漂移 | **`0 px` 漂移** (`UNIQUE_RECTS=1`) | 绝对静止零闪烁 |
| **第三方 NuGet 依赖 / 内核驱动数** | `1` / `0` | **`0` / `0`** | **纯正 Win32 自研** |
| **自动化单元测试 (`PrismMonitor.Tests`)** | `35 / 35` | **`50 / 50`** (`85 ms`) | 新增 15 条原生 ETW 解析单测 |

---

## 🏆 与热门开源监控软件对比

| 核心能力 | PrismMonitor `v2.0` | TrafficMonitor | LiteMonitor | Sniffnet |
| :--- | :---: | :---: | :---: | :---: |
| **Windows 11 任务栏零抖动嵌入** | ✅ 定宽网格 + 像素缓存 `SetWindowPos` | ⚠️ 偶发重叠/移位 | ✅ | ❌ |
| **按应用拆分直连 vs 梯子流量** | ✅ Clash/Mihomo 管道 + 内核 ETW | ❌ | ❌ | ❌（无代理规则分流） |
| **右键断开实时代理连接 & 节点统计** | ✅ `DELETE` 踢线 + 7 日柱图 + CSV | ❌ | ❌ | ⚠️ 仅数据包/地理分布 |
| **单核 CPU / 进程磁盘 I/O / 显存明细** | ✅ 零 PDH + `GetProcessIoCounters` | ❌ | ⚠️ 偏整机概览 | ❌ |
| **无注入游戏 FPS / 0.1% Low / HUD** | ✅ 纯原生 ETW + 帧时间曲线 | ❌ | ⚠️ 基础帧率 | ❌ |
| **零外部依赖 & 零内核驱动** | ✅ 核心 `0` NuGet · `0` 驱动 | ✅ | ❌（依赖 `PawnIO`/`LHM`） | ❌（依赖 `Npcap`） |
| **主程序体积** | ✅ **`0.72 MB`**（也支持独立便携模式） | ~`3 MB` | ~`15 MB` | ~`20 MB` |

更多对比调研与迭代演进笔记请参阅 [docs/GITHUB_BENCHMARK.md](docs/GITHUB_BENCHMARK.md)。

---

## 🏗 系统架构

```mermaid
flowchart LR
    subgraph Telemetry["PrismMonitor.Telemetry（零第三方 NuGet 依赖）"]
        ETW["NativeEtwSession<br/>(advapi32 StartTraceW + ProcessTrace)"]
        M["MihomoPipeClient<br/>(命名管道 + 连接断开 + 测延迟)"]
        NIC["NicThroughputCollector<br/>(物理网卡精选器)"]
        PR["ProcessResourceCollector<br/>(GetSystemTimes + 进程 Disk I/O)"]
        PC["PerCoreCpuCollector<br/>(NtQuerySystemInformation ~0.02ms)"]
        GP["GpuProcessCollector<br/>(NVML 0.03ms + 懒加载 PDH)"]
        FPS["EtwFpsCollector<br/>(DXGI / D3D9 + 0.1% Low)"]
    end

    subgraph Core["PrismMonitor.Core"]
        FUS["TrafficFusionEngine"]
        LED["TrafficLedgerStore<br/>(14 天持久化账本 + CSV + 节点统计)"]
        ALT["AlertMonitorService<br/>(冷却 + 回差防抖告警)"]
    end

    subgraph UI["PrismMonitor.App（按需懒加载 WPF Fluent + Win32 托盘）"]
        TRAY["NativeTrayIconService<br/>(Shell_NotifyIconW) + TrayMenuWindow"]
        TB["TaskbarWidgetWindow<br/>(零抖动 3 种视觉样式)"]
        PL["FloatingPillWindow<br/>(贴边收起 / 鼠标穿透)"]
        HUD["GameHudWindow<br/>(Alt+F12 游戏内悬浮)"]
        DB["DashboardFlyoutWindow<br/>(Bento 面板 + 收起即释放列表内存)"]
    end

    ETW --> FUS
    M --> FUS
    NIC --> FUS
    FUS --> LED
    FUS & PR & PC & GP & FPS --> TRAY & TB & PL & HUD & DB
    LED & ALT --> DB
```

---

## 🚀 快速开始与命令

### 运行环境要求
- **Windows 11 x64**（`10.0.22000+`）
- **`.NET 8 Desktop Runtime (x64)`**（用于默认的 `0.72 MB` 极简版；若使用 `-SelfContained` 构建则无需任何前置运行时）
- 可选：**Clash Verge / Mihomo** 在线运行以解锁精细化直连/梯子分流与连接管控

### 编译、测试与部署

```powershell
# 运行全部 50 项单元测试
dotnet test PrismMonitor.sln -c Release

# 一键部署默认 < 1 MB 框架依赖单文件版并刷新桌面快捷方式
./scripts/deploy-local.ps1

# 或一键构建可跨机直接运行的独立便携版（Self-Contained）
./scripts/deploy-local.ps1 -SelfContained
```

### 命令行诊断与预览参数

```powershell
# 运行无头 3 秒遥测自检并输出结构化 JSON
PrismMonitor.App.exe --self-test

# 以 1.5x DPI 无头渲染全套 UI 截图（深浅托盘、任务栏、胶囊与 4 个面板页）
PrismMonitor.App.exe --preview ./screenshots

# 通过命名管道优雅退出后台运行中的实例
PrismMonitor.App.exe --quit
```

### 快捷键一览
| 快捷键 | 作用域 | 功能 |
| :--- | :--- | :--- |
| **`Alt + F12`** | 全局 | 一键显示/隐藏游戏内点击穿透 FPS HUD |
| **`Ctrl + 1` .. `Ctrl + 4`** | 详情仪表盘 | 快速切换总览、网络、算力、设置四个标签页 |
| **`Ctrl + F`** | 详情仪表盘 | 快速聚焦当前页进程搜索框 |
| **`Ctrl + P`** | 详情仪表盘 | 切换窗口「置顶常驻 / 点击外部自动收起」 |
| **`Esc`** | 仪表盘 / 托盘弹窗 | 收起当前浮窗 |

### 权限说明与无弹窗开机自启
- **普通用户权限**：已完整支持 NVIDIA 显卡负载/显存/功耗/频率（`NVML`）、全进程 CPU/内存/GPU/显存/磁盘 I/O、16 核单核实时条、笔记本电量/健康度、Clash Verge 梯子流量分流与断开连接，以及 Windows 11 帧率监测。
- **管理员权限**：额外解锁内核级 ETW 网络监听（`NetworkTCPIP`），可捕获未走代理的纯直连底层流量明细。
- **无 UAC 弹窗开机自启**：在设置页内置计划任务（`schtasks`）一键配置，开机自动静默提权常驻。

---

## ❓ 常见问题

<details>
<summary><b>1. 为什么极简版只有 0.72 MB，而便携版有 65 MB？</b></summary>
<br />
极简版复用 Windows 本机的 <code>.NET 8 Desktop Runtime</code> 共享运行时；由于我们在 <code>v2.0.0</code> 中移除了 WinForms 与约 5 MB 的 <code>TraceEvent</code> 依赖，整个程序和矢量图标资产打包后只有 <code>756,395</code> 字节。如果需要在未安装 .NET 8 桌面运行时的全新电脑运行，使用 <code>-SelfContained</code> 编译即可。
</details>

<details>
<summary><b>2. 游戏内 FPS / 帧时间监测会被反作弊误判吗？</b></summary>
<br />
不会。<code>EtwFpsCollector</code> 直接通过 Windows 原生 <code>advapi32.dll</code> 消费进程外部的 <code>DXGI</code> / <code>D3D9</code> Present ETW 系统事件，<b>零 DLL 注入、零内存读写、零内核驱动</b>。
</details>

<details>
<summary><b>3. 为什么刻意移除温度传感器板块？</b></summary>
<br />
读取主板硬件温度通常需要加载 <code>WinRing0</code> 或 <code>PawnIO</code> 等内核驱动，既增加磁盘体积与常驻内存，也极易触发游戏反作弊或 Windows 安全拦截。PrismMonitor 坚持<b>纯粹零驱动安全架构</b>。
</details>

<details>
<summary><b>4. 开启 Clash TUN 模式后，网速会被“代理内核 + 真实应用”重复翻倍统计吗？</b></summary>
<br />
不会。<code>EtwNetworkCollector</code> 自动过滤回环、链路本地及 Mihomo Fake-IP（<code>198.18.0.0/15</code>）流量，<code>TrafficFusionEngine</code> 会将物理网卡实际速率作为上限校准，并对代理核心进程做独立隔离标记。
</details>

---

## 🗺 迭代路线

- [x] **v1.2–v1.4**：Windows 11 任务栏零抖动嵌入、零 PDH 单核条、进程磁盘 I/O、Mihomo 连接踢断与 7 日流量图
- [x] **v1.5–v1.7**：5 套主题皮肤、Pro Game HUD v2（`0.1% Low` + 帧时间曲线）、智能防抖告警、移除温控驱动极致瘦身
- [x] **v1.8–v1.9**：去 WinForms 原生 Win32 托盘、定制 Fluent 托盘卡片、3 套任务栏视觉风格与截图级排版走查修复
- [x] **v2.0**：彻底移除外部 NuGet（纯 Win32 `NativeEtwSession`）、`0.72 MB` 超轻单文件、全窗体懒加载与 `SoftwareOnly` 内存大幅减半
- [ ] **规划中**：中英文 UI 一键切换、自定义任务栏指标模板、GitHub Tag 自动构建发布正式签名 Release 包

---

## 🤝 参与贡献

欢迎提交 Issue 或 Pull Request！提交前请先阅读 [贡献指南 (CONTRIBUTING.md)](CONTRIBUTING.md)、[安全策略 (SECURITY.md)](SECURITY.md) 与 [行为准则 (CODE_OF_CONDUCT.md)](CODE_OF_CONDUCT.md)。

## 📈 Star 增长趋势

<div align="center">
  <a href="https://www.star-history.com/#RolandHuang17/PrismMonitor&Date">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=RolandHuang17/PrismMonitor&type=Date&theme=dark" />
      <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/svg?repos=RolandHuang17/PrismMonitor&type=Date" />
      <img alt="Star History Chart" src="https://api.star-history.com/svg?repos=RolandHuang17/PrismMonitor&type=Date" width="760" />
    </picture>
  </a>
</div>

## 📄 开源协议

基于 **MIT License** 开源，详情请查看 [LICENSE](LICENSE)。
