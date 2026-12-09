<div align="right">

[🇷🇺 Русский](README.md) | **🇬🇧 English**

</div>

# 🖥️ Classroom PC Manager (`v3.0.2`)

![Release](https://img.shields.io/github/v/release/V-LST/-Classroom-PC-manager-?color=blue&label=Version)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078d7)
![Tech](https://img.shields.io/badge/.NET-8.0%20WPF-512bd4)

Fast classroom monitoring & remote desktop management system (LAN / Wi-Fi / Internet) built with **C# (.NET 8 WPF)**. Instant startup, low CPU usage, and GPU-accelerated live screen walls.

---

## ✨ Features

* 🔍 **Zero-Internet LAN Auto-Discovery** — PCs in the same local network (router, Wi-Fi, or direct Ethernet cable) find and connect to each other automatically in 1–5 seconds.
* 📺 **Grid, List & Fullscreen Wall Mode** — smooth GPU rendering with dynamic stream quality.
* 🏫 **Class Profiles** — save different student names, visibility, and unlock passwords per class/shift.
* 🖱️ **Low-Latency Remote Control** — mouse, clicks, scroll, keyboard, Unicode text paste, visible cursor.
* 🔴 **Screen Broadcast (Demo Mode)** — stream teacher's screen with cursor to selected PCs.
* 🔒 **Temporary & Permanent Lock + Passwords** — teacher console password, global & per-PC offline unlock passwords, persistent lock across reboots.
* 🙋 **Student Quick Contact & Global Hotkeys** — sleek teacher message popups with instant Reply button, raise hand, quick status alerts, and chat.
* 📎 **Windows Explorer File Send** — right-click any file on student PC → *"Send to Teacher (CPC Manager)"*, plus remote file browser & HD screenshots.
* 🌐 **Internet Support** — Direct IP / VPN, embedded Relay Server, or standalone VPS `RelayServer`.
* 🎨 **Dark & Light Themes + `RU`/`EN` Localization** + built-in GitHub Releases updater with progress bar & release notes.

---

## 🚀 Quick Start

1. Download **`teacher_admin.exe`** and **`student_agent.exe`** from **[Releases](https://github.com/V-LST/-Classroom-PC-manager-/releases/latest)**.
2. Run `teacher_admin.exe` on the teacher PC and `student_agent.exe` on student PCs.
3. Click **Open Firewall Ports** on first launch.

---

## 🛠️ Build from Source

1. Install **.NET 8 SDK** (`winget install Microsoft.DotNet.SDK.8`).
2. Run `build.bat` — icons and both standalone `.exe` files will be built into `Release/`.