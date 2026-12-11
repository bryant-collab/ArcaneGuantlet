# Arcane Gauntlet

**Arcane Gauntlet** is a 1–4 player dark-fantasy arcade dungeon crawler inspired by classic *Gauntlet*, built in **Godot 4.7 (.NET / C#)**.

Battle through 20 procedurally generated dungeon floors, handcrafted Treasure Rooms, and a Bone Dragon finale while your health constantly drains at 1 HP per second — solo, with NPC companions, or together over self-hosted online co-op.

## Download for Windows

Download the latest Windows installer (`ArcaneGauntlet-Setup-*-win64.exe`) from the **[GitHub Releases](https://github.com/bryant-collab/ArcaneGuantlet/releases/latest)** page.

### Installation

1. Download `ArcaneGauntlet-Setup-0.1.1-win64.exe` from the [latest release](https://github.com/bryant-collab/ArcaneGuantlet/releases/latest).
2. Run the installer and follow the setup wizard.
   - *Note:* Because this is an unsigned indie release, Windows SmartScreen may show a **"Windows protected your PC"** prompt. Click **More info → Run anyway** to proceed.
3. Launch **Arcane Gauntlet** from the Start Menu or Desktop shortcut.
4. To uninstall at any time, use **Windows Settings → Apps → Installed apps → Arcane Gauntlet** or the **Uninstall Arcane Gauntlet** shortcut in the Start Menu.

## System Requirements & Prerequisites

- **OS:** Windows 10 or Windows 11 (64-bit)
- **Graphics:** GPU with **Vulkan 1.0+** support and up-to-date drivers ([NVIDIA](https://www.nvidia.com/drivers), [AMD](https://www.amd.com/en/support), or [Intel](https://www.intel.com/content/www/us/en/download-center/home.html))
- **.NET Runtime:** **Included** (self-contained .NET 8 runtime is bundled — no separate download required)

The Windows installer automatically checks for the Vulkan graphics runtime (`vulkan-1.dll`) and provides direct driver links if an update is needed.

## Features

- **4 Distinct Heroes:**
  - **Grokk** (Troll Berserker) — Heavy melee, *Bloodrage* potion, *Troll Hide* passive
  - **Vesper** (Gargoyle) — High armor, *Petrify* potion, *Stone Form* passive
  - **Malachar** (Demonologist) — Strong magic & shots, *Summon Pit* Imp Turret, *Imp Fetch* passive
  - **Nyx** (Shadow Elf Assassin) — High speed, *Shadowstep* stealth potion, *Venom Blades* passive
- **Classic Gauntlet Gameplay:** Constant health drain, 3-tier enemies and destructible generators, shootable food and potions, locked doors, teleporters, secret walls, and endless dungeon loops.
- **Solo, NPC, & Online Co-op:** Host-authoritative ENet multiplayer with UPnP join codes and local high-score tracking.

## Building from Source

### Prerequisites
- [Godot 4.7.2 (.NET)](https://godotengine.org/) + 4.7.2 Mono Export Templates
- [.NET 8+ SDK](https://dotnet.microsoft.com/download)
- [Inno Setup 7.1.1](https://jrsoftware.org/isinfo.php) (for building the Windows installer)

### Build Windows Installer
```powershell
.\installer\build_windows_release.ps1 -Version 0.1.1
```
The compiled installer is output to `dist\ArcaneGauntlet-Setup-0.1.1-win64.exe`.
