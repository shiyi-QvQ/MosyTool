# MosyTool

> 一站式 Android 刷机与设备维护工具箱，Windows 桌面端，单文件发布，双击即用。

[![.NET](https://img.shields.io/badge/.NET-10%20WPF-512BD4)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/Windows-10%201809%2B%20%2F%2011%20x64-0078D4)](#系统要求)
[![License](https://img.shields.io/badge/License-AGPL--3.0--or--later-blue)](LICENSE)

MosyTool 把 Fastboot 刷写、MTK（联发科）免授权深刷、高通 EDL、super 分区处理、boot 脱机修补、ADB 投屏与文件推送等常用能力整合进一个界面统一、深浅色自适应的 WPF 客户端。所有外部工具（adb / fastboot / magiskboot / kptools 等）随程序内嵌，首次运行时自动释放，除设备所需的 USB 驱动外无需额外安装组件。

- 当前版本：`1.1.0.2`
- 仓库地址：<https://github.com/shiyi-QvQ/MosyTool>

## 功能特性

| 模块 | 能力 |
| --- | --- |
| 首页 | 设备概览：型号 / 代号 / SN / Android 版本 / 硬件平台 / 内存 / 芯片平台，电池电量环与公告速览 |
| 公告 | 官方更新说明与重要提醒，正文按 Markdown 排版 |
| Fastboot 工具 | 检测设备、查看当前槽位与分区方案、读取并导出分区表、刷入指定分区镜像 |
| 小米官方线刷 | 解析小米 fastboot 包中的 `flash_all` 脚本，展开变量后逐条执行（只读取命令，不执行脚本本身），支持导出步骤清单与中止 |
| ADB 工具 | 文件推送/拉取；scrcpy 投屏（按需自动下载安装） |
| 安卓通用 | 双清、擦除谷歌锁（FRP）、A/B 槽位切换；ADB 环境修复、DDR 识别、基带调试端口、USB 模式切换、强开小米 USB 安全设置，带 root 的操作自动检测权限 |
| MTK 工具 | 基于 Penumbra 原生层的联发科 BROM 免授权深刷、分区读写与存储信息查看，支持内置 DA / Auth 选择 |
| 高通 EDL 工具 | Sahara + Firehose 协议刷写，读取 GPT 分区表、分区读写与 EDL 设备控制 |
| super 工具 | super.img 合包（多分区 → super.img）、解析提取、super 内分区刷入指定分区、关闭 AVB 校验 |
| 更多工具 | Payload 解包、OFP 解包、脱机修补（Magisk / KernelSU / SukiSU / ReSukiSU / LKM，含 GKI AnyKernel3 制作）、设备解锁（OPPO K10 ocdt）、电池健康、官方 ROM 包检索、端口驱动转换 |
| 关于 | 版本信息、检查更新、开源致谢 |

界面使用 WPF-UI 构建自绘窗口，支持浅色 / 深色主题实时切换，所有按钮与卡片走统一的主题令牌，不依赖系统主题色。

## 系统要求

**运行发布版**

- Windows 10 1809+ 或 Windows 11，x64
- .NET 10 桌面运行时（Windows Desktop Runtime x64）。发布包为框架依赖 + 严格单文件，托管代码全部打进 `Mosytool.exe`，但没有携带运行时；打不开时请按 `dist-extra\打不开请安装这个.txt` 的提示安装

**从源码构建**

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- 可选：Rust `nightly-x86_64-pc-windows-gnu` + mingw-w64 —— 只有在 `native\penumbra-ffi`、`native\qualcomm-ffi` 源码存在时才用于重新编译原生加速层；缺少时构建自动跳过并给出提示，不影响其他功能编译

## 快速开始

```powershell
# 还原依赖并编译
dotnet build Mosytool.csproj

# 直接运行（调试）
dotnet run --project Mosytool.csproj
```

编译产物在 `bin\Debug\net10.0-windows\`，调试目录下 `tools\` 是真实目录，方便直接替换 adb 等工具版本。

### 打包发布

```powershell
# 双击或命令行执行
.\publish.bat
```

`publish.bat` 是 `publish.ps1` 的入口，可用参数：

| 参数 | 作用 |
| --- | --- |
| `-NoPause` | 结束后不等待按键（适合脚本调用） |
| `-SkipNative` | 跳过 `penumbra_ffi.dll` / `qualcomm_ffi.dll` 的编译与内嵌 |
| `-KeepDist` | 保留现有 `dist\`，不清空 |
| `-WithScrcpy` | 额外把 `tools\scrcpy`（约 25 MB）放到 exe 同级，做离线完整包 |

最终产物为 `dist\Mosytool.exe` 单个文件，外加 `dist-extra\` 里随包的说明文件。

## 目录结构

```
Mosytool/
├─ App.xaml / App.xaml.cs        应用入口、全局主题与资源
├─ AppInfo.cs                    版本号与运行平台信息
├─ MainWindow.xaml(.cs)          应用外壳与侧边导航
├─ Assets/                       应用图标（多尺寸 ico）
├─ Controls/                     自绘控件：MtWindow、SquircleBorder、AppDialog、
│                                MarkdownRenderer、LogView、PressMotion 等
├─ Views/                        各功能页面（首页、公告、Fastboot、MTK、EDL…）
├─ Models/                       设备信息、分区表、刷机选项与 API DTO
├─ Services/                     设备通信（ADB/Fastboot/MTK/Qualcomm）、镜像处理、
│                                主题与设置、后端 API 客户端
├─ native/                       Penumbra 源码与 FFI 构建脚本
├─ tools/                        随包二进制：adb、fastboot、magiskboot、kptools、
│                                LKM 模块、scrcpy、内置 DA/Auth、解锁资源
├─ dist-extra/                   发布时随 exe 一起分发的说明文件
├─ publish.ps1 / publish.bat     打包脚本
└─ Mosytool.csproj               唯一项目入口与构建配置
```

## 实现要点

### 内嵌工具与运行时释放

`adb.exe`、`fastboot.exe`、`magiskboot.exe`、`kptools`、LKM 模块等以 `EmbeddedResource` 编进 exe，首次运行时由 `ToolPaths` 解压到：

```
%LOCALAPPDATA%\Mosytool\tools
```

这样发布产物只有一个 exe；adb / fastboot 需要以独立进程启动、原生层需要 P/Invoke 从磁盘加载，因此必须以真实文件落盘。调试构建时优先使用 `bin\...\tools\` 下的真实目录，不会重复解压。

### 内置 DA / Auth

把联发科容器格式（`MTK_DOWNLOAD_AGENT`）的 DA 放进 `tools\da\*.bin`，授权文件放进 `tools\auth\*.auth`：

- 编译期自动内嵌进 exe，首次运行解压到 `%LOCALAPPDATA%\Mosytool\tools\da`、`tools\auth`
- 设置中的「内置 DA / 内置 Auth」下拉框会扫描目录，按 DA 内声明的芯片号列出
- 分体 DA（DA1/DA2 分开的 `.bin`）需要先打包成容器格式才能放入

### 原生加速层

- `penumbra_ffi.dll`：基于 [Penumbra](https://github.com/bkerler/penumbra) 的联发科 BROM 协议实现，供 MTK 免授权深刷使用
- `qualcomm_ffi.dll`：高通 Sahara + Firehose 协议实现，供 EDL 刷写使用

两个 DLL 由 `native\` 下的 Rust crate 编译，`Mosytool.csproj` 中的 `BuildPenumbraFfi` / `BuildQualcommFfi` 目标会在构建前调用 `native\build-penumbra-ffi.cmd`。cargo 的 target 目录强制落在纯 ASCII 路径（`%LOCALAPPDATA%\Mosytool`），避免 mingw 在中文路径下链接失败。原生层缺失时界面会如实提示，不会静默降级。

### 后端接口

公告、版本更新、ROM 库与贡献者名单来自后端：

- 默认地址：`http://tool.shi-yi.cn`
- 可用环境变量 `MOSYTOOL_API_BASE` 指向自建/测试环境

## 第三方与致谢

本项目大量依赖并致敬以下开源项目与工具：

- [Penumbra](https://github.com/bkerler/penumbra) — MTK BROM 协议参考实现
- [mtkclient](https://github.com/bkerler/mtkclient)、[edl](https://github.com/bkerler/edl) — MTK / 高通底层协议参考
- [mtkclient（DA / Auth 文件库）](https://github.com/Xyzstk/mtkclient) — 大量 MTK 机型 DA / Auth 文件
- [UotanToolBox](https://github.com/Uotan-Dev/UotanToolBox) — 交互设计与功能规划的参考
- [Magisk](https://github.com/topjohnwu/Magisk)（`magiskboot`，GPL-3.0）、[KernelPatch](https://github.com/bmax121/KernelPatch)（`kptools`）
- KernelSU / SukiSU Ultra / ReSukiSU — LKM 模式内核模块
- [scrcpy](https://github.com/Genymobile/scrcpy) — 投屏
- [WPF-UI](https://github.com/lepoco/wpfui)、[Markdig](https://github.com/xoofx/markdig)、[SharpCompress](https://github.com/adamhathcock/sharpcompress)

## 许可证

本项目以 **AGPL-3.0-or-later** 发布，全文见 [LICENSE](LICENSE)。随包第三方组件遵循其各自许可证（见 `tools\LICENSE-Magisk.txt`、`tools\LICENSE-Penumbra.txt` 等）。

## 免责声明

刷机、解锁与分区操作存在设备变砖、数据丢失的风险，请仅在**自有设备**上使用，并在操作前完成数据备份。使用本工具造成的任何后果由使用者自行承担。
