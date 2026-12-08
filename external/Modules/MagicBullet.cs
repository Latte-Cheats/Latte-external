using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;

namespace Latte.Modules;

// Magic bullet — pure external projectile teleport for Rivals weapons that spawn visible shots (RPG, grenade
// launcher, crossbow, any weapon with a travelling projectile). Hitscan weapons (AR, SMG) are not affected
// by this module; they are covered by SilentAim.
//
// Architecture
// ------------
// Rivals spawns a projectile as a BasePart under Workspace (confirmed by the 2026-12-07 fire-diff probe,
// which caught a new child pointer written into Workspace + 0x4C6..0x4C9 on the frame a shot was fired).
// Each tick we:
//   1. Walk Workspace children.
//   2. Diff against last tick's child set to find NEWLY-ADDED parts.
//   3. For each new part, filter: it must be a BasePart-ish class (Part / MeshPart / Union), have a
//      readable Primitive, and be inside a lenient range of the local player's camera (projectiles spawn
//      from the gun barrel, not from anywhere on the map).
//   4. Candidate → rewrite its Primitive CFrame position to the target point, rewrite Primitive velocity
//      to point from the barrel to the target at projectile speed. The engine's physics step carries it
//      forward along the new velocity, so even a slow projectile reaches the target in one tick-worth of
//      travel because we also moved its position directly. Targets further than the per-tick travel still
//      get hit because the position write puts the projectile on top of them AND the velocity carries it
//      through for the hit detection sweep.
//   5. Keep teleporting the same projectile for a short horizon (0.5 s) so the next physics step cannot
//      drift it off-target before the game's own hit detection runs.
//
// Pure external, no injection. Trades off: a projectile that already LEFT the barrel before this module
// saw the spawn will be yanked mid-air — visually obvious, but it still hits. Hitscan weapons never spawn
// a projectile child so this module has nothing to do on them (silent aim covers those).
internal sealed class MagicBullet
{
    const double RedirectHorizonSeconds = .5;
    const float SpawnMaxRange = 50f;           // Projectiles spawn from the barrel, within this many studs of the camera.
    const float ProjectileSpeed = 800f;        // Studs/second along the redirected velocity.
    const int FailureKillCount = 8;

    readonly HashSet<ulong> known = new();
    readonly Dictionary<ulong, (double Until, Vector3 Target)> tracking = new();
    int failCount;
    bool killed;
    bool primed;
    internal string Status { get; private set; } = "Magic bullet idle";

    internal void Reset()
    {
        known.Clear();
        tracking.Clear();
        primed = false;
    }

    void NoteFailure()
    {
        if (++failCount >= FailureKillCount)
        {
            killed = true;
            Status = "Magic bullet disabled for this session · too many memory failures (restart Latte to retry)";
        }
    }

    // Decide whether a newly-added workspace child is a plausible projectile.
    bool LooksLikeProjectile(ProcessMemory memory, ulong instance, Vector3 cameraPosition)
    {
        try
        {
            string cls = memory.Class(instance);
            if (cls is not ("Part" or "MeshPart" or "UnionOperation" or "BasePart")) return false;
            ulong primitive = memory.Pointer(instance + GameLayout.Primitive);
            if (!ProcessMemory.Valid(primitive)) return false;
            var position = memory.Read<Vector3>(primitive + GameLayout.Position);
            if (!GameState.Finite(position)) return false;
            // Projectile spawns from the gun barrel, so it appears near the camera. A random prop spawning
            // across the map is filtered out this way.
            float distance = Vector3.Distance(position, cameraPosition);
            if (distance > SpawnMaxRange) return false;
            return true;
        }
        catch (Win32Exception) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    internal void Tick(ProcessMemory memory, GameFrame frame, Vector3 targetPoint, bool wantRedirect, double now)
    {
        if (killed) return;

        HashSet<ulong> current;
        try
        {
            var children = memory.Children(frame.Workspace, 4096);
            current = new HashSet<ulong>(children.Length);
            foreach (var child in children) current.Add(child);
        }
        catch (Win32Exception) { NoteFailure(); return; }
        catch (InvalidOperationException) { NoteFailure(); return; }

        // Prime the known set on the first tick: everything already in workspace is NOT a fresh projectile.
        if (!primed)
        {
            known.Clear();
            foreach (var p in current) known.Add(p);
            primed = true;
            Status = wantRedirect ? "Magic bullet armed · waiting for a projectile shot" : "Magic bullet idle";
            return;
        }

        // Detect new children added since last tick.
        if (wantRedirect && GameState.Finite(targetPoint))
        {
            int newCandidates = 0;
            foreach (var child in current)
            {
                if (known.Contains(child)) continue;
                if (LooksLikeProjectile(memory, child, frame.CameraPosition))
                {
                    tracking[child] = (now + RedirectHorizonSeconds, targetPoint);
                    newCandidates++;
                }
            }
            if (newCandidates > 0) Status = $"Magic bullet redirecting · {newCandidates} projectile(s) this tick";
        }

        // Redirect every tracked projectile that still exists and whose horizon is still open.
        int redirecting = 0;
        if (tracking.Count > 0)
        {
            var expired = new List<ulong>();
            foreach (var (instance, entry) in tracking)
            {
                if (now > entry.Until || !current.Contains(instance)) { expired.Add(instance); continue; }
                try
                {
                    ulong primitive = memory.Pointer(instance + GameLayout.Primitive);
                    if (!ProcessMemory.Valid(primitive)) { expired.Add(instance); continue; }
                    var current_pos = memory.Read<Vector3>(primitive + GameLayout.Position);
                    if (!GameState.Finite(current_pos)) { expired.Add(instance); continue; }
                    var direction = entry.Target - current_pos;
                    float length = direction.Length();
                    Vector3 velocity;
                    if (length > .01f) velocity = Vector3.Normalize(direction) * ProjectileSpeed;
                    else velocity = Vector3.Zero;
                    // Teleport the projectile onto the target point AND push its velocity through the point
                    // so the next physics step still registers a sweep hit on the target's hitbox.
                    memory.Write(primitive + GameLayout.Position, new PrimitiveMotion
                    {
                        Position = entry.Target,
                        Velocity = velocity,
                    });
                    redirecting++;
                }
                catch (Win32Exception) { expired.Add(instance); NoteFailure(); }
                catch (InvalidOperationException) { expired.Add(instance); NoteFailure(); }
                catch (AccessViolationException) { expired.Add(instance); NoteFailure(); }
            }
            foreach (var e in expired) tracking.Remove(e);
        }

        if (redirecting > 0) Status = $"Magic bullet live · {redirecting} projectile(s) tracked";
        else if (wantRedirect) Status = "Magic bullet armed · waiting for a projectile shot";
        else Status = "Magic bullet idle";

        // Promote current to known for next-tick diff.
        known.Clear();
        foreach (var p in current) known.Add(p);
    }
}
