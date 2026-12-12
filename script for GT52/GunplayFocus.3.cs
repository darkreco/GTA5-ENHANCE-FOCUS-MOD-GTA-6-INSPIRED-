// Gunplay Focus for GTA V Enhanced - prototype v0.2.6
// Requires Script Hook V + ScriptHookVDotNet Enhanced (API v3).
// Install as scripts\GunplayFocus.3.cs. Story Mode only.
// No external processes, network calls, game-archive edits, or memory patches.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;

public sealed class GunplayFocus : Script
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly List<Ped> targets = new List<Ped>();
    private readonly HashSet<Keys> heldKeys = new HashSet<Keys>();
    private bool nearbyAwareness;
    private bool limbEffects, dropOnArmHit, stumbleOnLegHit;
    private bool eroMode, allowDisarmWithERO;
    // Local bookkeeping only: never clear another mod's damage evidence in ERO mode.
    private readonly HashSet<int> eroDisarmedTargets = new HashSet<int>();
    private const int MaxERODisarmTargets = 256;
    private bool pendingLimbHit;
    private int pendingTargetHandle;
    private double pendingHitUntil;
    private ScriptSettings config;
    private double lastTime, nextScan, nextResolution;
    private bool enabled, announced, canAim, wantsFocus, ownsTimeScale;
    private bool dynamicReticle, showVitals, hostileOnly, controllerFocus;
    private bool preferNearCamera, blockCombatRoll, cameraOwned;
    private int previousCamera, previousPed, previousAmmo = -1;
    private uint previousWeapon;
    private int screenWidth = 1920, screenHeight = 1080;
    private float meter = 1f, savedTimeScale = 1f, appliedTimeScale = 1f;
    private float focusScale, focusDuration, rechargeDuration, minFocus;
    private float scanRange, reticleGap, movementGap;
    private int maxTargets;
    private Keys focusKey, toggleKey, reloadKey;
    private const uint Pistol = 0x18D5FA97;
    private const uint Smg = 0xC6E9A5C5;
    private const uint Rifle = 0x39D5C192;
    private const uint Mg = 0x451B04BC;
    private const uint Shotgun = 0x33431399;
    private const uint Sniper = 0xB7BBD827;

    public GunplayFocus()
    {
        Interval = 0;
        LoadConfiguration();
        Tick += OnTick;
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        Aborted += OnAborted;
        lastTime = clock.Elapsed.TotalSeconds;
    }

    private static float Clamp(float value, float low, float high)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return low;
        return Math.Max(low, Math.Min(high, value));
    }

    private Keys ReadKey(string name, Keys fallback)
    {
        Keys value;
        return Enum.TryParse<Keys>(config.GetValue<string>("Keys", name,
            fallback.ToString()), true, out value) ? value : fallback;
    }

    private float ReadFloat(string section, string name, float fallback,
        float low, float high)
    {
        return Clamp(config.GetValue<float>(section, name, fallback), low, high);
    }

    private void LoadConfiguration()
    {
        config = ScriptSettings.Load("scripts\\GunplayFocus.ini");
        enabled = config.GetValue<bool>("General", "Enabled", true);
        dynamicReticle = config.GetValue<bool>("General", "DynamicReticle", true);
        preferNearCamera = config.GetValue<bool>("General", "PreferNearThirdPerson", false);
        blockCombatRoll = config.GetValue<bool>("General", "BlockCombatRoll", false);
        focusKey = ReadKey("Focus", Keys.CapsLock);
        toggleKey = ReadKey("ToggleMod", Keys.F10);
        reloadKey = ReadKey("ReloadSettings", Keys.F9);
        controllerFocus = config.GetValue<bool>("Focus", "ControllerRightStick", true);
        focusScale = ReadFloat("Focus", "TimeScale", 0.40f, 0.15f, 0.90f);
        focusDuration = ReadFloat("Focus", "DurationSeconds", 6f, 1f, 30f);
        rechargeDuration = ReadFloat("Focus", "RechargeSeconds", 12f, 1f, 60f);
        minFocus = ReadFloat("Focus", "MinimumCharge", 0.15f, 0.05f, 0.90f);
        showVitals = config.GetValue<bool>("Vitals", "Enabled", true);
        hostileOnly = config.GetValue<bool>("Vitals", "HostileOnly", true);
        nearbyAwareness = config.GetValue<bool>("Awareness", "Enabled", false);
        limbEffects = config.GetValue<bool>("LimbEffects", "Enabled", true);
        dropOnArmHit = config.GetValue<bool>("LimbEffects", "DisarmOnArmHit", true);
        stumbleOnLegHit = config.GetValue<bool>("LimbEffects", "StumbleOnLegHit", false);
        eroMode = config.GetValue<bool>("Compatibility", "EROMode", true);
        allowDisarmWithERO = config.GetValue<bool>("Compatibility", "AllowDisarmWithERO", false);
        // Conservative/manual compatibility mode, not automatic E.R.O. detection.
        // EROMode blocks scripted stumbles even if the INI requests them.
        if (eroMode) stumbleOnLegHit = false;
        pendingLimbHit = false;
        eroDisarmedTargets.Clear();
        scanRange = ReadFloat("Vitals", "RangeMeters", 45f, 5f, 100f);
        maxTargets = Math.Max(1, Math.Min(12,
            config.GetValue<int>("Vitals", "MaxTargets", 8)));
        reticleGap = ReadFloat("Reticle", "BaseGapPixels", 5f, 1f, 20f);
        movementGap = ReadFloat("Reticle", "MovementGapPixels", 4f, 0f, 20f);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (!heldKeys.Add(e.KeyCode)) return; // Ignore Windows key repeat.
        if (e.KeyCode == toggleKey)
        {
            enabled = !enabled;
            Cleanup();
            Notify("Gunplay Focus: " + (enabled ? "ON" : "OFF"));
        }
        else if (e.KeyCode == reloadKey)
        {
            Cleanup();
            LoadConfiguration();
            Notify("Gunplay Focus: settings reloaded");
        }
        else if (e.KeyCode == focusKey && enabled && canAim)
        {
            ToggleFocus();
        }
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        heldKeys.Remove(e.KeyCode);
    }

    private void ToggleFocus()
    {
        if (wantsFocus) wantsFocus = false;
        else if (meter >= minFocus) wantsFocus = true;
        else Notify("Focus is recharging.");
    }

    private void OnTick(object sender, EventArgs e)
    {
        double now = clock.Elapsed.TotalSeconds;
        float dt = Clamp((float)(now - lastTime), 0f, 0.10f);
        lastTime = now;
        try
        {
            // Fail closed in network sessions. This is NOT an Online safety guarantee:
            // remove all mod loaders before launching GTA Online.
            if (Function.Call<bool>(Hash.NETWORK_IS_SESSION_STARTED))
            {
                enabled = false;
                Cleanup();
                return;
            }
            if (!announced)
            {
                announced = true;
                Notify("Gunplay Focus v0.2.6 | " + focusKey + " Focus | " +
                    toggleKey + " on/off");
            }
            Ped player = Game.Player.Character;
            bool ready = enabled && player != null && player.Exists() &&
                !Function.Call<bool>(Hash.IS_ENTITY_DEAD, player.Handle, false) &&
                !Function.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, player.Handle, false) &&
                !Function.Call<bool>(Hash.IS_PED_RAGDOLL, player.Handle) &&
                !Function.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE) &&
                !Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) &&
                Function.Call<bool>(Hash.IS_GAMEPLAY_CAM_RENDERING) &&
                Function.Call<bool>(Hash.IS_PLAYER_CONTROL_ON, Game.Player.Handle) &&
                !Function.Call<bool>(Hash.IS_SPECIAL_ABILITY_ACTIVE, Game.Player.Handle);
            if (!ready)
            {
                Cleanup();
                return;
            }
            // Leave GTA V targeting settings unchanged; no mod-based aim assistance.
            uint weapon = Function.Call<uint>(Hash.GET_SELECTED_PED_WEAPON, player.Handle);
            uint group = Function.Call<uint>(Hash.GET_WEAPONTYPE_GROUP, weapon);
            canAim =
                (Function.Call<bool>(Hash.IS_AIM_CAM_ACTIVE) ||
                 Function.Call<bool>(Hash.IS_PLAYER_FREE_AIMING, Game.Player.Handle)) &&
                !Function.Call<bool>(Hash.IS_CONTROL_PRESSED, 0, 37);

            if (canAim && controllerFocus)
            {
                // INPUT_LOOK_BEHIND: right-stick click while aiming.
                Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 26, true);
                if (Function.Call<bool>(Hash.IS_DISABLED_CONTROL_JUST_PRESSED, 0, 26))
                    ToggleFocus();
            }
            if (!canAim) wantsFocus = false;
            StepFocus(dt);
            ResolvePendingLimbEffect(now);
            StepNearCamera(canAim);
            if (canAim && blockCombatRoll)
                Function.Call(Hash.DISABLE_CONTROL_ACTION, 0, 22, true);

            bool firstPerson = Function.Call<int>(Hash.GET_FOLLOW_PED_CAM_VIEW_MODE) == 4;
            bool scope = group == Sniper ||
                (!firstPerson && Function.Call<bool>(Hash.IS_FIRST_PERSON_AIM_CAM_ACTIVE));
            TrackShots(player, weapon);

            if (now >= nextResolution)
            {
                nextResolution = now + 1.0;
                OutputArgument x = new OutputArgument();
                OutputArgument y = new OutputArgument();
                Function.Call(Hash._GET_SCREEN_ACTIVE_RESOLUTION, x, y);
                screenWidth = Math.Max(640, x.GetResult<int>());
                screenHeight = Math.Max(480, y.GetResult<int>());
            }
            DrawFocusMeter();
            if (canAim && dynamicReticle && !scope && !firstPerson)
                DrawReticle(Function.Call<float>(Hash.GET_ENTITY_SPEED, player.Handle));
            bool drawAwareness = showVitals &&
                (nearbyAwareness || (ownsTimeScale && canAim));
            if (drawAwareness)
            {
                if (now >= nextScan)
                {
                    nextScan = now + 0.35;
                    ScanTargets(player);
                }
                DrawVitals(player);
            }
            else if (!ownsTimeScale) targets.Clear();
        }
        catch (Exception ex)
        {
            enabled = false;
            try { Cleanup(); } catch { }
            try
            {
                File.AppendAllText("scripts\\GunplayFocus.log",
                    DateTime.UtcNow.ToString("u") + " " + ex.ToString() + Environment.NewLine);
            }
            catch { }
            try { Notify("Gunplay Focus stopped. Check scripts/GunplayFocus.log."); } catch { }
        }
    }

    private void StepFocus(float dt)
    {
        if (wantsFocus && !ownsTimeScale)
        {
            float current = Game.TimeScale;
            // Do not fight Michael's ability, the weapon wheel or another slow-mo mod.
            if (float.IsNaN(current) || float.IsInfinity(current) ||
                current < 0.98f || current > 1.02f)
            {
                wantsFocus = false;
                Notify("Focus unavailable: another time effect or incompatible runtime.");
            }
            else
            {
                savedTimeScale = current;
                appliedTimeScale = current;
                ownsTimeScale = true;
            }
        }
        if (ownsTimeScale && wantsFocus)
        {
            float actual = Game.TimeScale;
            if (Math.Abs(actual - appliedTimeScale) > 0.06f)
            {
                // Someone else changed time. Do not overwrite their new value.
                ownsTimeScale = false;
                wantsFocus = false;
                targets.Clear();
                return;
            }
            meter = Math.Max(0f, meter - dt / focusDuration);
            appliedTimeScale += (focusScale - appliedTimeScale) *
                (1f - (float)Math.Exp(-12f * dt));
            Function.Call(Hash.SET_TIME_SCALE, appliedTimeScale);
            if (meter <= 0f) wantsFocus = false;
        }
        if (!wantsFocus)
        {
            RestoreTimeScale();
            meter = Math.Min(1f, meter + dt / rechargeDuration);
            targets.Clear();
        }
    }

    private void RestoreTimeScale()
    {
        if (!ownsTimeScale) return;
        ownsTimeScale = false;
        float actual = Game.TimeScale;
        // Restore only if the value still appears to be ours.
        if (!float.IsNaN(actual) && Math.Abs(actual - appliedTimeScale) <= 0.06f)
            Function.Call(Hash.SET_TIME_SCALE, savedTimeScale);
    }

    private void StepNearCamera(bool aiming)
    {
        int mode = Function.Call<int>(Hash.GET_FOLLOW_PED_CAM_VIEW_MODE);
        if (aiming && preferNearCamera && !cameraOwned && (mode == 1 || mode == 2))
        {
            previousCamera = mode;
            cameraOwned = true;
            Function.Call(Hash.SET_FOLLOW_PED_CAM_VIEW_MODE, 0);
        }
        if (!aiming) RestoreCamera();
    }

    private void RestoreCamera()
    {
        if (!cameraOwned) return;
        cameraOwned = false;
        if (Function.Call<int>(Hash.GET_FOLLOW_PED_CAM_VIEW_MODE) == 0)
            Function.Call(Hash.SET_FOLLOW_PED_CAM_VIEW_MODE, previousCamera);
    }

    private void TrackShots(Ped player, uint weapon)
    {
        OutputArgument ammoOut = new OutputArgument();
        bool valid = Function.Call<bool>(Hash.GET_AMMO_IN_CLIP,
            player.Handle, weapon, ammoOut);
        if (!valid) { previousAmmo = -1; return; }
        int ammo = ammoOut.GetResult<int>();
        bool same = player.Handle == previousPed && weapon == previousWeapon;
        bool reloading = Function.Call<bool>(Hash.IS_PED_RELOADING, player.Handle);
        int spent = same && previousAmmo >= 0 ? previousAmmo - ammo : 0;
        // A large delta is treated as an inventory/script edit, not a burst.
        if (spent > 0 && spent <= 8 && !reloading)
            QueueLimbEffect();
        previousAmmo = ammo;
        previousWeapon = weapon;
        previousPed = player.Handle;
    }

    private int GetAimedEntityHandle()
    {
        OutputArgument target = new OutputArgument();
        bool found = Function.Call<bool>((Hash)0x2975C866E6713290UL,
            Game.Player.Handle, target);
        return found ? target.GetResult<int>() : 0;
    }

    private bool CanApplyScriptedLimbEffects()
    {
        bool disarmAllowed = dropOnArmHit && (!eroMode || allowDisarmWithERO);
        bool stumbleAllowed = stumbleOnLegHit && !eroMode;
        return limbEffects && (disarmAllowed || stumbleAllowed);
    }

    private void QueueLimbEffect()
    {
        if (!CanApplyScriptedLimbEffects())
        {
            pendingLimbHit = false;
            return;
        }
        int target = GetAimedEntityHandle();
        if (target == 0 || Function.Call<int>((Hash)0x8ACD366038D14505UL, target) != 1) return;
        // Optional ERO disarm is at most one attempt per retained target handle.
        // Fail closed at the bounded cache limit; F9/restarting resets the cache.
        if (eroMode && (eroDisarmedTargets.Contains(target) ||
            eroDisarmedTargets.Count >= MaxERODisarmTargets))
        {
            pendingLimbHit = false;
            return;
        }
        pendingTargetHandle = target;
        pendingHitUntil = clock.Elapsed.TotalSeconds + 0.75;
        pendingLimbHit = true;
    }

    private void ResolvePendingLimbEffect(double now)
    {
        if (!pendingLimbHit) return;
        if (now > pendingHitUntil || !CanApplyScriptedLimbEffects())
        {
            pendingLimbHit = false;
            return;
        }
        int target = pendingTargetHandle;
        if (target == 0 || !Function.Call<bool>((Hash)0x7239B21A38F536BAUL, target))
        {
            pendingLimbHit = false;
            return;
        }
        if (Function.Call<bool>(Hash.IS_ENTITY_DEAD, target, false) ||
            !Function.Call<bool>(Hash.IS_PED_HUMAN, target))
        {
            pendingLimbHit = false;
            return;
        }
        // Do not attempt optional inventory changes on already-ragdolling NPCs.
        if (eroMode && (Function.Call<bool>(Hash.IS_PED_RAGDOLL, target) ||
            Function.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, target, false) ||
            eroDisarmedTargets.Contains(target) ||
            eroDisarmedTargets.Count >= MaxERODisarmTargets))
        {
            pendingLimbHit = false;
            return;
        }
        if (!Function.Call<bool>((Hash)0xC86D67D52A707CF8UL, target,
            Game.Player.Character.Handle, false)) return;
        bool hostile = Function.Call<bool>(Hash.IS_PED_IN_COMBAT, target, Game.Player.Character.Handle) ||
            Function.Call<int>(Hash.GET_RELATIONSHIP_BETWEEN_PEDS, target, Game.Player.Character.Handle) >= 4;
        if (!hostile) { pendingLimbHit = false; return; }
        OutputArgument boneOut = new OutputArgument();
        if (!Function.Call<bool>((Hash)0xD75960F6BD9EA49CUL, target, boneOut)) return;
        int bone = boneOut.GetResult<int>();
        bool arm = bone == 61163 || bone == 28252 || bone == 45509 || bone == 18905;
        bool leg = bone == 63931 || bone == 36864 || bone == 58271 || bone == 52301;
        if (arm && dropOnArmHit && (!eroMode || allowDisarmWithERO))
            Function.Call((Hash)0x6B7513D9966FBEC0UL, target);
        else if (leg && stumbleOnLegHit && !eroMode)
            Function.Call((Hash)0xAE99FB955581844AUL, target, 450, 600, 0, false, false, false);
        else
            return;
        if (eroMode)
        {
            // No ragdoll/task/animation calls and no shared damage-state clearing.
            // A weapon drop can still alter E.R.O.'s armed reactions: opt-in only.
            eroDisarmedTargets.Add(target);
        }
        else
        {
            // Legacy standalone behavior, never executed in EROMode.
            Function.Call((Hash)0xA72CD9CA74A5ECBAUL, target);
            Function.Call((Hash)0x8EF6B7AC68E2F01BUL, target);
        }
        pendingLimbHit = false;
    }

    private void Rect(float x, float y, float w, float h, int r, int g, int b, int a)
    {
        Function.Call(Hash.DRAW_RECT, x, y, w, h, r, g, b, a, false);
    }

    private void PixelRect(float x, float y, float w, float h,
        int r, int g, int b, int a)
    {
        Rect(x / screenWidth, y / screenHeight, w / screenWidth,
            h / screenHeight, r, g, b, a);
    }

    private void DrawReticle(float speed)
    {
        Function.Call(Hash.HIDE_HUD_COMPONENT_THIS_FRAME, 14);
        float x = screenWidth * 0.5f, y = screenHeight * 0.5f;
        float gap = reticleGap + Math.Min(speed, 3f) * movementGap;
        int r = ownsTimeScale ? 82 : 245;
        int g = ownsTimeScale ? 230 : 245;
        int b = ownsTimeScale ? 211 : 245;
        PixelRect(x, y, 2f, 2f, r, g, b, 240);
        PixelRect(x - gap - 3f, y, 6f, 2f, r, g, b, 235);
        PixelRect(x + gap + 3f, y, 6f, 2f, r, g, b, 235);
        PixelRect(x, y - gap - 3f, 2f, 6f, r, g, b, 235);
        PixelRect(x, y + gap + 3f, 2f, 6f, r, g, b, 235);
    }

    private void DrawFocusMeter()
    {
        float safeZone = Clamp(Function.Call<float>(Hash.GET_SAFE_ZONE_SIZE), 0.80f, 1f);
        float left = (1f - safeZone) * 0.5f + 0.025f;
        float top = 1f - (1f - safeZone) * 0.5f - 0.14f;
        Rect(left + 0.075f, top, 0.15f, 0.007f, 15, 20, 25, 210);
        Rect(left + 0.075f * meter, top, 0.15f * meter,
            0.005f, ownsTimeScale ? 82 : 210, 230, 211, 240);
        Function.Call((Hash)0x66E0276CC5F6B9DAUL, 0);
        Function.Call((Hash)0x07C837F9A01C34C9UL, 0f, 0.28f);
        Function.Call((Hash)0xBE6B23FFA53FB442UL, 235, 240, 240, 230);
        Function.Call((Hash)0x2513DFB0FB8400FEUL);
        Function.Call((Hash)0x25FBB336DF1804CBUL, "STRING");
        Function.Call((Hash)0x6C188BE134E074AAUL,
            (ownsTimeScale ? "FOCUS ACTIVE" : "FOCUS") + "  " +
            ((int)(meter * 100f)).ToString() + "%");
        Function.Call((Hash)0xCD015E5BB0D96A57UL, left, top - 0.028f, 0);
    }

    private void ScanTargets(Ped player)
    {
        targets.Clear();
        Ped[] nearby = World.GetNearbyPeds(player, scanRange);
        Vector3 origin = player.Position;
        Array.Sort(nearby, delegate(Ped a, Ped b)
        {
            bool aValid = a != null && a.Exists();
            bool bValid = b != null && b.Exists();
            if (!aValid && !bValid) return 0;
            if (!aValid) return 1;
            if (!bValid) return -1;
            return a.Position.DistanceTo(origin).CompareTo(b.Position.DistanceTo(origin));
        });
        foreach (Ped ped in nearby)
        {
            if (ped == null || !ped.Exists() || ped.Handle == player.Handle ||
                Function.Call<bool>(Hash.IS_ENTITY_DEAD, ped.Handle, false) ||
                !Function.Call<bool>(Hash.IS_PED_HUMAN, ped.Handle)) continue;
            bool hostile = Function.Call<bool>(Hash.IS_PED_IN_COMBAT, ped.Handle, player.Handle) ||
                Function.Call<int>(Hash.GET_RELATIONSHIP_BETWEEN_PEDS, ped.Handle, player.Handle) >= 4;
            if (hostileOnly && !hostile) continue;
            if (!Function.Call<bool>(Hash.IS_ENTITY_ON_SCREEN, ped.Handle)) continue;
            targets.Add(ped);
            if (targets.Count >= maxTargets) break;
        }
    }

    private void DrawVitals(Ped player)
    {
        foreach (Ped target in targets)
        {
            if (!target.Exists() || Function.Call<bool>(Hash.IS_ENTITY_DEAD, target.Handle, false))
                continue;
            // Coarse visibility gate: avoids deliberately drawing through walls.
            // Individual limbs can still be occluded by partial cover.
            if (!Function.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY,
                player.Handle, target.Handle, 17)) continue;
            DrawBone(target, 31086, true, 0f, -10f);   // head
            DrawBone(target, 24818, true, 0f, 12f);    // upper chest
            DrawBone(target, 61163, false, -10f, 0f);  // left forearm
            DrawBone(target, 28252, false, 10f, 0f);   // right forearm
            DrawBone(target, 63931, false, -8f, 8f);   // left calf
            DrawBone(target, 36864, false, 8f, 8f);    // right calf
        }
    }

    private void DrawBone(Ped ped, int boneId, bool vital, float xOffset, float yOffset)
    {
        Vector3 position = Function.Call<Vector3>(Hash.GET_PED_BONE_COORDS,
            ped.Handle, boneId, 0f, 0f, 0f);
        OutputArgument x = new OutputArgument(), y = new OutputArgument();
        if (!Function.Call<bool>((Hash)0x34E82F05DF2974F5UL,
            position.X, position.Y, position.Z, x, y)) return;
        float px = x.GetResult<float>() * screenWidth + xOffset;
        float py = y.GetResult<float>() * screenHeight + yOffset;
        if (vital)
        {
            int r = 255, g = 126, b = 92;
            float half = 9f;
            float arm = 5f;

            // Compact diamond brackets: a modern, high-contrast vital marker.
            PixelRect(px - half, py - half, arm, 1.5f, r, g, b, 220);
            PixelRect(px - half, py - half, 1.5f, arm, r, g, b, 220);
            PixelRect(px + half - arm, py - half, arm, 1.5f, r, g, b, 220);
            PixelRect(px + half - 1.5f, py - half, 1.5f, arm, r, g, b, 220);
            PixelRect(px - half, py + half - 1.5f, arm, 1.5f, r, g, b, 220);
            PixelRect(px - half, py + half - arm, 1.5f, arm, r, g, b, 220);
            PixelRect(px + half - arm, py + half - 1.5f, arm, 1.5f, r, g, b, 220);
            PixelRect(px + half - 1.5f, py + half - arm, 1.5f, arm, r, g, b, 220);
            PixelRect(px - 1.5f, py - 1.5f, 3f, 3f, 255, 241, 210, 235);
        }
        else
        {
            // Quiet diagonal-bracket treatment keeps limbs readable without clutter.
            int r = 118, g = 214, b = 205;
            float size = 6f;
            PixelRect(px - size, py - size, 4f, 1.5f, r, g, b, 170);
            PixelRect(px - size, py - size, 1.5f, 4f, r, g, b, 170);
            PixelRect(px + size - 4f, py - size, 4f, 1.5f, r, g, b, 170);
            PixelRect(px + size - 1.5f, py - size, 1.5f, 4f, r, g, b, 170);
        }
    }

    private void Notify(string text)
    {
        Function.Call((Hash)0x202709F4C58A0424UL, "STRING");
        Function.Call((Hash)0x6C188BE134E074AAUL, text);
        Function.Call<int>((Hash)0x2ED7843F8F801023UL, false, false);
    }

    private void Cleanup()
    {
        canAim = false;
        wantsFocus = false;
        RestoreTimeScale();
        RestoreCamera();
        targets.Clear();
        previousAmmo = -1;
        previousPed = 0;
        previousWeapon = 0;
        pendingLimbHit = false;
        pendingTargetHandle = 0;
    }

    private void OnAborted(object sender, EventArgs e)
    {
        try { Cleanup(); } catch { }
    }
}
