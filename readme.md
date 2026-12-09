# 1Remote（个人定制增强版）

> 本仓库基于开源项目 [1Remote/1Remote](https://github.com/1Remote/1Remote) 深度定制，核心目标是：**在 Windows 上用原生 `mstsc.exe` 的极致清晰度与多进程稳定性，同时获得像浏览器一样的全屏多远程桌面丝滑切换体验**；并同步全面增强了内置标签窗的真全屏悬浮栏与画质表现。

---

## 🎯 为什么要这样改？解决了哪些核心痛点？

如果你经常需要同时全屏连接多台 Windows 远程桌面（运维、开发、多机办公），原版远程管理器和系统自带远程桌面通常各自存在明显短板：

| 常见痛点 | 原版 / 传统方案的问题 | 本定制版的解决方案 |
| --- | --- | --- |
| **画质发虚与性能瓶颈** | 嵌入式 ActiveX RDP 控件（`AxMSTSCLib`）在字体清晰度、硬件视频解码、复杂网络自适应上不如原生 `mstsc.exe`；且全屏标签窗易因边框外溢少 `2px`（`1918×1078`）导致缩放发虚或出滚动条。 | 默认启用 **原生多进程 `mstsc.exe` 全屏模式**，自动开启 32 位色深、ClearType 字体平滑、桌面组合、动态分辨率与视频优化；内置模式同步启用 `PerMonitorV2` DPI 与像素级真全屏对齐。 |
| **原生 `mstsc` 多开难切换、顶部蓝条碍眼** | 原生 `mstsc.exe` 默认自带顶部连接条经常遮挡远程浏览器/IDE 标签页；多台全屏远程桌面之间来回切换只能靠 `Alt+Tab` 或先退回本地桌面，切屏闪屏且混乱。 | 启动原生 `mstsc.exe` 时自动隐藏原生连接条（`displayconnectionbar:i:0`），改由 **全局独立悬浮标签栏** 统一接管所有全屏会话；切屏直接置前目标窗口、不最小化旧会话，**切换不闪本地桌面**。 |
| **全屏远程内热键被吞、浮层被盖住** | 焦点进入全屏 `mstsc.exe` 后，普通全局快捷键往往被远程桌面直接截获，悬浮条也容易被全屏 RDP 窗口压到后面。 | 结合 Win32 `SetWinEventHook` 与自动 LIFO 置顶的 `WH_KEYBOARD_LL` 低级键盘钩子，全屏远程内部依然稳定响应 **`Ctrl+Alt+H`** 与 **`Ctrl+Alt+1~8`**；看门狗自动维持悬浮栏置顶不丢失。 |
| **主程序重启导致全部远程断线** | 单进程嵌入模式下，管理端一重启或崩溃，所有已打开的远程会话一起断开；外部手动开的 `mstsc.exe` 也无法统一管理。 | 每个原生 `mstsc.exe` 运行在独立系统进程中，**1Remote 退出或重启不会中断任何正在进行的远程桌面**，重启后自动重新接管已有会话，并支持将外部手动打开的 `mstsc.exe` 全屏窗口一并纳入切换栏。 |
| **传统自动隐藏标签栏挤占画面、重置分辨率** | 普通窗内隐藏/展开标题栏会改变客户区高度，反复触发远程桌面重算分辨率、卡顿重绘。 | 悬浮标签栏采用与后端解耦的独立顶层窗口（`IOverlayTabBarAdapter`），覆盖绘制在远程画面之上，呼出/收起**绝不推挤底层窗口或触发 RDP 分辨率重算**。 |
| **高密度标签丢失、误点关闭与回桌面麻烦** | 会话一多标签被挤掉；手滑点错直接断连；开着 3~4 个全屏远程想回本地桌面要点好几次最小化。 | 支持 Chrome 样式自适应压缩与 `▾` 全部标签菜单；单关/全关均带确认弹窗防误关；最小化按钮支持 **左键一键最小化全部全屏会话回本地、右键仅最小化当前会话**。 |

---

## ✨ 本定制版能做什么（主要功能）

1. **原生多进程 `mstsc.exe` 全屏 + 全局悬浮切换栏（默认开启）**
   - RDP 全屏连接默认以独立原生 `mstsc.exe` 进程启动，自动隐藏原生顶部蓝条并强制开启高清显示与字体平滑，同时享有原生 RDP 性能、多进程故障隔离与 1Remote 重启不断连（重启自动重新纳管）。
   - 支持 **无闪屏切屏**、**键盘快捷键直切（`Ctrl + Alt + 1~8`）**、**一键最小化全部全屏会话回本地**，并可选择自动纳入外部手动打开的 `mstsc.exe` 全屏窗口。
   - 如需回到经典单窗口内嵌多标签模式，可在 **设置 → 通用** 中随时取消勾选切换，两套后端共用同一套悬浮标签栏体验。
2. **四向可停靠、可缩放、支持竖排的悬浮标签栏**
   - 鼠标移至停靠边缘自动呼出、移出约 **1.8~2.0 秒** 延迟自动隐藏，或通过 **`Ctrl + Alt + H`** 随时手动显隐，点击图钉（📌）可常驻固定。
   - **四向布局与竖排支持**：拖动至屏幕 **顶部 / 左侧 / 右侧** 自动吸附停靠，拖至屏幕中间 **自由悬浮**；左右停靠自动转为竖条（中文直立竖排、英文/数字/IP 顺时针旋转 `90°` 竖排），高亮指示条自动移至内侧并消除贴屏外缘点击死区。
   - **长度与粗细自由调节**：拖动边缘或角点手柄即可调整长度与高度/宽度（横排高度 `18~64 DIP`，竖排宽度 `20~64 DIP`），标签字号、图标与功能按钮同步平滑缩放并跨重启持久保存。
   - **长列表不丢失 + 右键操作**：标签较多时按 Chrome 样式自适应压缩，配合 `▾` 下拉菜单一键切换任意会话；右键标签支持 **重新连接**、**发送 `Ctrl + Alt + Del`**（原生 `mstsc` 自动转发 `Ctrl + Alt + End`）、**仅最小化当前会话**（原生模式）、**适配窗口分辨率**（内置模式）及带确认弹窗的 **关闭**。
3. **快捷打开已保存连接 + 拖拽排序实时同步**
   - 悬浮栏与窗口标题栏均提供快捷连接按钮（`+`），下拉列出主界面保存的全部连接；未打开的连接一键新建会话，已打开的直接激活切换过去。
   - 支持按住左键直接拖动标签实时重新排序，且顺序与 `▾` 菜单及 `Ctrl + Alt + 1~8` / `Ctrl + 1~9` 快捷键实时联动，不中断当前会话。
4. **内置标签窗真全屏对齐、RDP 清晰度与高 DPI 优化**
   - 动态计算 Win32 最大化外溢边距并隐藏全屏色条边框，修复内置模式真全屏丢失 `2px`（`1918×1078`）导致的文字发虚与滚动条问题。
   - 声明 `PerMonitorV2` 高 DPI 感知，统一将 RDP 默认配置与 `Auto` / `High` 性能档调整为 32 位色深并默认启用 ClearType 字体平滑与桌面组合。
   - 内置标签窗下 **右键点击“最大化/还原”按钮直接进入覆盖任务栏的真全屏**。
5. **防误关保护与界面细节**
   - 关闭单个会话或关闭全部会话前均在全屏置顶弹出二次确认，避免手误断连。
   - 替换定制化程序主图标与托盘图标。

---

## 📖 核心功能操作指南

| 操作 | 方法 |
| --- | --- |
| **切换原生 `mstsc` / 内置模式** | 进入 **设置 → 通用**，勾选或取消 **“RDP 全屏使用原生多进程 mstsc.exe 并启用全局悬浮切换栏”**（默认开启）；下方可同步勾选是否纳入外部手动打开的 `mstsc.exe` 全屏窗口。 |
| **呼出 / 隐藏悬浮栏** | 鼠标移至悬浮栏停靠的屏幕边缘（默认顶部，或左侧/右侧）自动呼出，移开约 `1.8s` 自动收起；也可按 **`Ctrl + Alt + H`** 手动显隐（焦点在远程桌面内同样有效）。 |
| **快捷键直切会话** | 原生 `mstsc` 全屏模式下按 **`Ctrl + Alt + 1` ~ `Ctrl + Alt + 8`**（支持小键盘）直接无闪屏切换对应远程桌面；内置标签窗支持 **`Ctrl + 1` ~ `Ctrl + 9`**。 |
| **一键回本地桌面 / 单最小化** | 原生 `mstsc` 模式下，**左键**点击悬浮栏最小化按钮一键最小化当前屏幕全部全屏远程桌面回到本地；**右键**点击最小化按钮仅最小化当前会话。 |
| **停靠与自由悬浮** | 按住悬浮栏前端的 **拖拽手柄（或空白区域）** 拖动：靠近顶部/左/右边缘松手自动吸附，拖到屏幕中间松手保持自由悬浮。 |
| **调整长度、高度与粗细** | 拖动悬浮栏的 **右边缘 / 底边缘 / 角点** 调节长度与粗细，字号和图标会自适应缩放并自动持久化。 |
| **固定悬浮栏永远显示** | 点击悬浮栏或标题栏上的 **图钉图标（📌）**，取消自动隐藏让标签栏常驻显示（不改变远程分辨率）。 |
| **快捷打开主界面连接** | 点击标签栏上的 **快捷连接按钮（`+`）**，从下拉列表直接打开任意已保存连接；若已打开则直接切换过去。 |
| **拖动调整标签顺序** | 按住任意标签左右（竖排时上下）拖动即可实时重排，快捷键序号同步生效。 |
| **标签右键快捷操作** | 在悬浮栏中 **右键点击任意标签**，可执行 **重新连接**、**`Ctrl + Alt + Del`**、**仅最小化当前会话**（原生模式）、**让远程分辨率适应窗口**（内置模式）或 **关闭**。 |
| **内置标签窗真全屏** | 使用内置标签窗时，**右键点击“最大化/还原”按钮** 或按 **`F11`** 直接进入覆盖任务栏的真全屏（左键点击仍为普通最大化/还原）。 |
---

# 1Remote (Upstream Documentation)

English | [中文](https://github.com/1Remote/1Remote/wiki/Intro%E2%80%90ZhCn)

[![version](https://img.shields.io/github/v/release/1Remote/1Remote?color=Green&include_prereleases)](https://github.com/1Remote/1Remote/releases)
[![issues](https://img.shields.io/github/issues/1Remote/1Remote)](https://github.com/1Remote/1Remote/issues)
[![license](https://img.shields.io/github/license/1Remote/1Remote?color=blue)](https://github.com/1Remote/1Remote/blob/main/LICENSE)
![](https://github.com/1Remote/1Remote/actions/workflows/build-on-dev-push.yml/badge.svg)

1Remote is a modern personal remote session manager and launcher. It is a single place to manage all your remote sessions supporting number of different protocols.

## Features

- Supports RDP, SSH, VNC, Telnet, (S)FTP, [RemoteApp](https://1remote.github.io/usage/protocol/especial/remoteapp/), [NoMachine and other app](https://1remote.github.io/usage/protocol/especial/app/)
- Quick and convenient remote session launcher (Alt + M)
- Multi-screen and HiDPI RDP connection (Test on **Win10 + 4k monitor *2** RDP TO **Win2016**)
- Detailed connection configuration: tags, icons, colors, connection scripts etc.
- Multiple languages, themes and tabbed interface (tabs can be dragged out into separate windows and docked back)
- [Import connections from mRemoteNG](https://1remote.github.io/usage/overview/#importing-from-mremoteng)
- Customizable runners, in SFTP \ FTP \ VNC \ etc. protocols, you can replace the internal runner with your favourite tools.[wiki](https://1remote.github.io/usage/protocol/runner/)
- Portable - just unpack and run

## 🚩Installation

Latest Version: 1.3

### 🗺[Quick start](https://1remote.github.io/usage/quick-start/)

### 🔻[Download](https://1remote.github.io/download/)

## 👓Overview

<img src="https://1remote.github.io/img/home_override/hero1.png" width="800" />

<p align="center">
    <img src="https://1remote.github.io/img/home_override/protocols.png" width="400" />
</p>
<p align="center">
    <img src="https://1remote.github.io/img/home_override/hero2.gif" width="400"/>
</p>

<p align="center">
    ↑ Launcher(Alt + M) open RDP connection & resizing
</p>

<p align="center">
    <img src="https://raw.githubusercontent.com/1Remote/PRemoteM/Doc/DocPic/multi-screen.jpg" width="500"/>
</p>

<p align="center">
    ↑ RDP with Multi-monitors
</p>

<p align="center">
    <img src="https://raw.githubusercontent.com/1Remote/PRemoteM/Doc/DocPic/RemoteApp/demo.jpg" width="800"/>
</p>

<p align="center">
    ↑ RemoteApp via RDP
</p>

<p align="center">
    <img src="https://raw.githubusercontent.com/1Remote/PRemoteM/Doc/DocPic/Runner/vnc_runners.jpg" width="800"/>
</p>

<p align="center">
    ↑ Customizable runners
</p>

## Make 1Remote Stronger

If you like **1Remote**, help us make it stronger by doing any of the following:

1. Simply star this repository
2. [Help translation](https://1remote.github.io/usage/misc/help-translation/)
3. [Buy a coffee](https://ko-fi.com/VShawn)
4. [Join DEV](DEVELOP.md)

## Special thanks

<a href="http://www.jetbrains.com/resharper/"><img src="http://www.tom-englert.de/Images/icon_ReSharper.png" alt="ReSharper" width="64" height="64" /></a>
