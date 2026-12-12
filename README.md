# Gunplay Focus for GTA V Enhanced

A lightweight single-player script that adds a rechargeable focus ability, an on-screen focus meter, optional reticle and vital markers, and configurable camera/limb behaviors.

> **Compatibility:** This script is made for **GTA V Enhanced with Script Hook V and ScriptHookVDotNet Enhanced (API v3)**. It is not a RAGE Plugin Hook plugin and will not work by placing it in RAGE Plugin Hook's `Plugins` folder. Do not use it in GTA Online. Remove all mod loaders before launching GTA Online; the script's session check is not an Online safety guarantee.

## Features

- Toggle focus while aiming to slow game time; the charge drains while active and recharges when inactive.
- Persistent focus bar while the mod is enabled and gameplay is active.
- Optional dynamic reticle and nearby hostile vital markers.
- Optional near third-person camera preference and combat-roll blocking.
- Optional limb-hit reactions, with conservative E.R.O. compatibility settings.
- Settings reload without restarting the game.

## Requirements

- Grand Theft Auto V Enhanced (Story Mode)
- Script Hook V compatible with your game version
- ScriptHookVDotNet Enhanced, API v3

## Install

1. Install Script Hook V and ScriptHookVDotNet Enhanced according to their respective instructions.
2. Copy `GunplayFocus.3.cs` into the game's `scripts` folder (create it if needed). The script is designed to be loaded as a `.3.cs` source script by ScriptHookVDotNet Enhanced.
3. Launch Story Mode. The script creates/loads its settings at `scripts\GunplayFocus.ini`.

If you build the included Visual Studio project instead, it targets .NET Framework 4.8 and references `ScriptHookVDotNet2.dll` at `S:\Grand Theft Auto V Enhanced\ScriptHookVDotNet2.dll`. Update that reference path in the project if your DLL is installed elsewhere. Install the resulting assembly only through the ScriptHookVDotNet scripts loader, not RAGE Plugin Hook.

## Controls

| Control | Default | Action |
|---|---|---|
| Focus | Caps Lock | Toggle focus while aiming |
| Toggle mod | F10 | Turn the mod on or off |
| Reload settings | F9 | Reload the INI settings |
| Controller focus | Right-stick click while aiming | Toggle focus (when enabled) |

The focus meter is shown during active gameplay whenever the mod is enabled. Focus starts full; with defaults, it lasts up to 6 seconds and takes 12 seconds to recharge. Focus cannot start below the configured minimum charge.

## Configuration

Settings are read from `scripts\GunplayFocus.ini`. Missing entries use the defaults below. Use F9 after editing the file to reload it.

| Section | Setting | Default | Description |
|---|---|---:|---|
| `[General]` | `Enabled` | `true` | Start with the mod enabled |
| `[General]` | `DynamicReticle` | `true` | Draw the movement-responsive reticle in third person |
| `[General]` | `PreferNearThirdPerson` | `false` | Prefer the near third-person camera while aiming |
| `[General]` | `BlockCombatRoll` | `false` | Block combat roll while aiming |
| `[Focus]` | `ControllerRightStick` | `true` | Enable the controller focus toggle |
| `[Focus]` | `TimeScale` | `0.40` | Target game speed during focus (allowed range 0.15–0.90) |
| `[Focus]` | `DurationSeconds` | `6` | Full-charge focus duration (1–30 seconds) |
| `[Focus]` | `RechargeSeconds` | `12` | Full recharge time (1–60 seconds) |
| `[Focus]` | `MinimumCharge` | `0.15` | Minimum charge required to activate (0.05–0.90) |
| `[Vitals]` | `Enabled` | `true` | Enable vital markers |
| `[Vitals]` | `HostileOnly` | `true` | Restrict markers to hostile peds |
| `[Vitals]` | `RangeMeters` | `45` | Scan range (5–100) |
| `[Vitals]` | `MaxTargets` | `8` | Maximum tracked peds (1–12) |
| `[Awareness]` | `Enabled` | `false` | Show vital markers outside active focus |
| `[LimbEffects]` | `Enabled` | `true` | Enable scripted limb-hit effects |
| `[LimbEffects]` | `DisarmOnArmHit` | `true` | Permit disarm reactions when compatibility settings allow |
| `[LimbEffects]` | `StumbleOnLegHit` | `false` | Permit stumble reactions when compatibility settings allow |
| `[Compatibility]` | `EROMode` | `true` | Conservative/manual E.R.O. compatibility mode; disables stumble effects |
| `[Compatibility]` | `AllowDisarmWithERO` | `false` | Explicit opt-in to disarm reactions in E.R.O. mode |
| `[Reticle]` | `BaseGapPixels` | `5` | Base reticle gap (1–20) |
| `[Reticle]` | `MovementGapPixels` | `4` | Additional reticle gap from movement (0–20) |
| `[Keys]` | `Focus` | `CapsLock` | Keyboard focus key |
| `[Keys]` | `ToggleMod` | `F10` | Mod enable/disable key |
| `[Keys]` | `ReloadSettings` | `F9` | Settings reload key |

Vital markers are drawn during active focus by default; set `[Awareness] Enabled=true` to keep them visible outside focus. E.R.O. mode is a manual compatibility option, not automatic detection.

## Build

Open `script for GT52.slnx` in Visual Studio and build the project. The project requires the ScriptHookVDotNet assembly reference described in the install section.
