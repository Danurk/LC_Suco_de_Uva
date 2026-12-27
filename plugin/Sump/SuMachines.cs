using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.Halcyon;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Sump
{
    /// <summary>
    /// What still turns down here. The fan: its lever sets five blades as high as a house going, and for a while nothing gets through the
    /// tunnel in one piece, whoever is after you included. The drowned screw: its lever pumps the hall dry, so that one can fetch what lies
    /// at the bottom, right beside the blades that do the pumping, and after a while the water comes back. The cogs and the impeller never
    /// stopped. When the main pump loses its apparatus, all the black water rises to just under the walkways.
    /// The host decides when, everybody runs the same clockwork. Everything turns slowly: a blade passes little more than once a second.
    /// </summary>
    internal class SuMachines : MonoBehaviour
    {
        private const byte Fan = 1, Dry = 2, Rise = 3, AskFan = 11, AskDry = 12;
        private const float FanUp = 5f, FanDown = 7f, LowerFor = 14f, RiseFor = 10f, HornBefore = 7f, DryLeft = 0.35f, HighWater = -0.10f, FloodFor = 70f;

        private static SuMachines instance;

        /// <summary>A wheel of blades as Unity's Screw() builds it: the same sums tell where a blade is at any distance from the hub.</summary>
        private class Blades
        {
            public Transform at;
            public Quaternion rest;
            public int count;
            public float radius, wide, pitch, full, speed, angle;

            public void Turn(float share)
            {
                speed = share;
                if (share <= 0f)
                {
                    return;
                }
                angle = Mathf.Repeat(angle + full * share * Time.deltaTime, 360f);
                at.localRotation = rest * Quaternion.Euler(0f, 0f, angle);
            }

            /// <summary>Does a blade stand where this point is?</summary>
            public bool Touches(Vector3 world, float thick)
            {
                var v = at.InverseTransformPoint(world);
                float r = Mathf.Sqrt(v.x * v.x + v.y * v.y), t = r / radius;
                if (t > 1.02f || Mathf.Abs(v.z) > radius * 0.45f)
                {
                    return false;
                }
                if (t < 0.2f)
                {
                    return Mathf.Abs(v.z) < 0.8f;
                }
                float step = Mathf.PI * 2f / count, w = radius * wide * (0.34f + 0.95f * Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.80f) * 0.90f + 0.12f)) * 0.62f;
                float tilt = Mathf.Lerp(pitch + 26f, pitch - 12f, t) * Mathf.Deg2Rad, off = Mathf.Repeat(Mathf.Atan2(v.y, v.x) - t * t * 0.34f + step * 0.5f, step) - step * 0.5f;
                float across = off * r / Mathf.Cos(tilt);
                return Mathf.Abs(across) < w * 0.5f + thick && Mathf.Abs(v.z - across * Mathf.Sin(tilt)) < thick;
            }
        }

        /// <summary>One pool of black water: what one sees and what one drowns in.</summary>
        private class Pool
        {
            public Tile tile;
            public Transform top;
            public BoxCollider box;
            public float rest, floor, level;

            public void Set(float y)
            {
                if (Mathf.Abs(y - level) < 0.0005f)
                {
                    return;
                }
                level = y;
                var p = top.localPosition;
                top.localPosition = new Vector3(p.x, y, p.z);
                if (box != null)
                {
                    // never switched off: whoever stands in it has to be let out by the physics
                    float high = Mathf.Max(y - 0.05f, floor + 0.05f);
                    box.center = new Vector3(box.center.x, (floor + high) * 0.5f - box.transform.localPosition.y, box.center.z);
                    box.size = new Vector3(box.size.x, high - floor, box.size.z);
                }
            }
        }

        private SuPipes owner;
        private Transform fanArm, screwArm;
        private InteractTrigger fanLever, screwLever;
        private Blades fan, screw, impeller;
        private Pool hall;
        private readonly List<Pool> pools = new List<Pool>();
        private readonly List<(Transform at, float radius, float speed, Quaternion rest)> cogs = new List<(Transform, float, float, Quaternion)>();
        private AudioSource fanSound, screwSound, cogSound;
        private float fanAt = -1000f, fanFor, dryAt = -1000f, dryFor, riseAt = -1000f, cogAngle, hurt, hostFan, hostDry, hostHit;
        private bool fanStopped = true, horned = true, flooded = true, docked;
        private LungProp lung;
        private float lungCheck;

        public static void RegisterMessages()
        {
            Net.On("SuAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                if (Net.IsHost && instance != null)
                {
                    instance.HostAsk(what);
                }
            });
            Net.On("SuDo", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out float seconds);
                instance?.Apply(what, seconds);
            });
        }

        public void Setup(SuPipes pipes, Transform[] all)
        {
            instance = this;
            owner = pipes;
            foreach (var t in all.Where(t => t.name == "CR_Water"))
            {
                var tile = t.GetComponentInParent<Tile>();
                if (tile == null || !(tile.name.StartsWith("Sunk") || tile.name.StartsWith("Gears") || tile.name.StartsWith("Drain") || tile.name.StartsWith("Heart")))
                {
                    continue;
                }
                var box = t.parent.Find("WaterTrigger")?.GetComponent<BoxCollider>();
                var pool = new Pool { tile = tile, top = t, box = box, rest = t.localPosition.y, level = t.localPosition.y };
                pool.floor = box != null ? box.transform.localPosition.y + box.center.y - box.size.y * 0.5f : pool.rest - 5f;
                pools.Add(pool);
            }
            var f = all.FirstOrDefault(t => t.name == "CR_Fan");
            if (f != null)
            {
                fan = new Blades { at = f, rest = f.localRotation, count = 5, radius = 6.95f, wide = 0.92f, pitch = 30f, full = 90f };
                fanLever = Lever(all.First(t => t.name == "CR_Lever_Fan"), out fanArm, AskFan, "Start the fan : [LMB]");
                fanSound = Around("su_fan_loop", f.position, 7f, 52f);
            }
            var s = all.FirstOrDefault(t => t.name == "CR_Screw");
            if (s != null)
            {
                screw = new Blades { at = s, rest = s.localRotation, count = 4, radius = 4.1f, wide = 1.0f, pitch = 34f, full = 70f };
                screwLever = Lever(all.First(t => t.name == "CR_Lever_Screw"), out screwArm, AskDry, "Start the pump : [LMB]");
                screwSound = Around("su_screw_loop", s.position, 6f, 48f);
                hall = pools.FirstOrDefault(p => p.tile == s.GetComponentInParent<Tile>());
            }
            var i = all.FirstOrDefault(t => t.name == "CR_Impeller");
            if (i != null)
            {
                impeller = new Blades { at = i, rest = i.localRotation, count = 5, radius = 2.6f, wide = 0.9f, pitch = 30f, full = 34f };
            }
            // 26, 16 and 12 teeth: each turns its neighbour the other way round
            foreach (var (name, radius, speed) in new[] { ("CR_CogA", 4.6f, 9f), ("CR_CogB", 2.9f, -9f * 26f / 16f), ("CR_CogC", 2.2f, 9f * 26f / 12f) })
            {
                var c = all.FirstOrDefault(t => t.name == name);
                if (c != null)
                {
                    cogs.Add((c, radius, speed, c.localRotation));
                }
            }
            if (cogs.Count > 0)
            {
                cogSound = Around("su_cogs", cogs[0].at.position, 5f, 36f);
            }
        }

        private AudioSource Around(string clip, Vector3 at, float min, float max)
        {
            var s = owner.Loop(clip, 1f);
            s.transform.position = at;
            s.minDistance = min;
            s.maxDistance = max;
            return s;
        }

        private static InteractTrigger Lever(Transform post, out Transform arm, byte ask, string tip)
        {
            arm = post.Find("Arm");
            var t = DrillFx.Trigger(post, "CR_Use", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 1f, 0.8f), 0.8f, p => Net.ToHost("SuAsk", w => w.WriteValueSafe(ask)));
            t.hoverTip = tip;
            t.disabledHoverTip = "[It will not move]";
            t.interactable = true;
            return t;
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        // ------------------------------------------------------------------ host

        private void HostAsk(byte what)
        {
            if (what == AskFan && fan != null && Time.time > hostFan)
            {
                float seconds = Mathf.Clamp(ModConfig.SumpFanSeconds.Value, 5f, 90f);
                hostFan = Time.time + FanUp + seconds + FanDown + 1f;
                Tell(Fan, seconds);
            }
            else if (what == AskDry && hall != null && ModConfig.SumpDrownedMachines.Value && Time.time > hostDry)
            {
                float seconds = Mathf.Clamp(ModConfig.SumpDrySeconds.Value, 10f, 120f);
                hostDry = Time.time + LowerFor + seconds + RiseFor + 3f;
                Tell(Dry, seconds);
            }
        }

        private static void Tell(byte what, float seconds) => Net.ToAll("SuDo", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(seconds);
        });

        // ------------------------------------------------------------------ everybody

        private void Apply(byte what, float seconds)
        {
            switch (what)
            {
                case Fan when fan != null:
                    fanAt = Time.time;
                    fanFor = seconds;
                    fanStopped = false;
                    owner.PlayAt("su_lever", fanArm.position, 3f, 30f, 0.9f);
                    owner.PlayAt("su_fan_start", fan.at.position, 8f, 70f, 1f);
                    RoundManager.Instance.PlayAudibleNoise(fan.at.position, 40f, 0.9f, 0, false, 14641);
                    Plugin.Log.LogInfo($"Sump: the fan was started for {seconds:0} s.");
                    break;
                case Dry when hall != null:
                    dryAt = Time.time;
                    dryFor = seconds;
                    horned = flooded = false;
                    owner.PlayAt("su_lever", screwArm.position, 3f, 30f, 0.9f);
                    owner.PlayAt("su_screw_start", screw.at.position, 8f, 60f, 1f);
                    owner.PlayAt("su_drain", screw.at.position + Vector3.up * 6f, 8f, 55f, 0.9f);
                    RoundManager.Instance.PlayAudibleNoise(screw.at.position, 34f, 0.8f, 0, false, 14642);
                    Plugin.Log.LogInfo($"Sump: the drowned hall is pumped out, dry for {seconds:0} s.");
                    break;
                case Rise:
                    riseAt = Time.time;
                    owner.PlayAt("su_stop", lung != null ? lung.transform.position : transform.position, 14f, 140f, 1f);
                    Plugin.Log.LogInfo("Sump: the main pump has stopped, the water rises.");
                    break;
            }
        }

        private static float Arm(float since, float back) => Mathf.Lerp(-35f, 38f, Mathf.Clamp01(since / 0.28f) * (1f - Mathf.SmoothStep(0f, 1f, (since - back) / 1.8f)));

        private void Update()
        {
            bool drowned = ModConfig.SumpDrownedMachines.Value;
            hurt -= Time.deltaTime;
            if (fan != null)
            {
                UpdateFan();
            }
            if (hall != null)
            {
                UpdateHall(drowned);
            }
            UpdateWater();
            if (drowned && impeller != null && owner.CameraNear(impeller.at.position, 40f))
            {
                impeller.Turn(1f);
            }
            if (cogs.Count > 0)
            {
                UpdateCogs(drowned);
            }
            if (Net.IsHost)
            {
                HostWatch();
            }
        }

        private void HostWatch()
        {
            lungCheck -= Time.deltaTime;
            if (lungCheck > 0f || riseAt > 0f || !StartOfRound.Instance.shipHasLanded)
            {
                return;
            }
            lungCheck = 0.5f;
            if (lung == null)
            {
                lung = FindObjectsOfType<LungProp>().FirstOrDefault(l => l.isLungDocked && l.isInFactory);
                docked = lung != null;
            }
            else if (docked && !lung.isLungDocked)
            {
                docked = false;
                Tell(Rise, 0f);
            }
        }

        // ------------------------------------------------------------------ the fan

        private void UpdateFan()
        {
            float t = Time.time - fanAt, end = FanUp + fanFor;
            float share = t < end ? Mathf.SmoothStep(0f, 1f, t / FanUp) : 1f - Mathf.SmoothStep(0f, 1f, (t - end) / FanDown);
            fan.Turn(share);
            fanLever.interactable = t > end + FanDown;
            fanArm.localRotation = Quaternion.Euler(Arm(t, end), 0f, 0f);
            HcDeep.Fade(fanSound, share * SuPipes.Loudness * 0.9f, 1f);
            fanSound.pitch = 0.45f + 0.55f * share;
            if (!fanStopped && t > end)
            {
                fanStopped = true;
                owner.PlayAt("su_fan_stop", fan.at.position, 8f, 60f, 0.8f);
            }
            if (share < 0.2f)
            {
                return;
            }
            Cut(fan, 0.42f);
            // the draught goes one way: it pulls on this side and pushes on the other
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && p.isInsideFactory)
            {
                var v = Quaternion.Inverse(fan.at.parent.rotation) * (p.transform.position - fan.at.position);
                if (Mathf.Abs(v.x) < 7f && v.y > -8f && v.y < 6f && Mathf.Abs(v.z) < 12f)
                {
                    p.externalForces += fan.at.forward * (share * 2.3f * (1f - Mathf.Abs(v.z) / 12f));
                }
            }
        }

        /// <summary>Whoever stands where a blade passes. The local player answers for himself, the host for the monsters.</summary>
        private void Cut(Blades b, float thick)
        {
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && p.isPlayerControlled && p.isInsideFactory && hurt <= 0f && (p.transform.position - b.at.position).sqrMagnitude < 100f)
            {
                float high = p.isCrouching ? 1.2f : 2.1f;
                for (float y = 0.3f; y <= high; y += 0.45f)
                {
                    if (b.Touches(p.transform.position + Vector3.up * y, thick))
                    {
                        hurt = 1f;
                        owner.PlayAt("su_hit", p.transform.position, 5f, 45f, 1f);
                        Plugin.Log.LogInfo($"Sump: the blades took the player at {p.transform.position}.");
                        p.KillPlayer(Vector3.Cross(b.at.forward, p.transform.position - b.at.position).normalized * 12f, true, CauseOfDeath.Fan);
                        break;
                    }
                }
            }
            if (!Net.IsHost || Time.time < hostHit)
            {
                return;
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToList())
            {
                if (e != null && !e.isEnemyDead && e.enemyType.canDie && (e.transform.position - b.at.position).sqrMagnitude < 100f && (b.Touches(e.transform.position + Vector3.up * 0.8f, thick + 0.2f) || b.Touches(e.transform.position + Vector3.up * 1.8f, thick + 0.2f)))
                {
                    hostHit = Time.time + 0.4f;
                    e.HitEnemyOnLocalClient(3, Vector3.up, null, true);
                }
            }
        }

        // ------------------------------------------------------------------ the drowned hall

        private void UpdateHall(bool drowned)
        {
            float t = Time.time - dryAt, back = LowerFor + dryFor;
            bool busy = t < back + RiseFor + 1f;
            screwLever.interactable = drowned && !busy;
            screwArm.localRotation = Quaternion.Euler(Arm(t, back), 0f, 0f);
            // it runs as long as it has to hold the water down
            float share = busy ? Mathf.SmoothStep(0f, 1f, t / 5f) * (1f - Mathf.SmoothStep(0f, 1f, (t - back) / 5f)) : 0f;
            screw.Turn(share);
            HcDeep.Fade(screwSound, share * SuPipes.Loudness * 0.95f, 1f);
            if (!busy)
            {
                return;
            }
            if (!horned && t > back - HornBefore)
            {
                horned = true;
                owner.PlayAt("su_horn", screwArm.position + Vector3.up * 2f, 10f, 70f, 1f);
            }
            if (!flooded && t > back)
            {
                flooded = true;
                owner.PlayAt("su_flood", screw.at.position, 9f, 60f, 1f);
                var p = PlayerWarp.Local;
                if (p != null && !p.isPlayerDead && (p.transform.position - screw.at.position).sqrMagnitude < 18f * 18f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
            if (share < 0.2f)
            {
                return;
            }
            Cut(screw, 0.40f);
            // as long as there is water round it, it drinks
            var me = PlayerWarp.Local;
            if (me != null && !me.isPlayerDead && me.isUnderwater && t < LowerFor)
            {
                var to = screw.at.position - me.transform.position;
                if (to.sqrMagnitude < 11f * 11f)
                {
                    me.externalForces += to.normalized * (share * 1.9f * (1f - to.magnitude / 11f));
                }
            }
        }

        private void UpdateWater()
        {
            float since = Time.time - riseAt, t = Time.time - dryAt, back = LowerFor + dryFor;
            foreach (var p in pools)
            {
                float y = since < 1000f ? Mathf.Lerp(p.rest, HighWater, Mathf.SmoothStep(0f, 1f, since / FloodFor)) : p.rest;
                if (p == hall && t < back + RiseFor)
                {
                    float down = t < back ? Mathf.SmoothStep(0f, 1f, t / LowerFor) : 1f - Mathf.SmoothStep(0f, 1f, (t - back) / RiseFor);
                    y = Mathf.Lerp(y, p.floor + DryLeft, down);
                }
                p.Set(y);
            }
        }

        // ------------------------------------------------------------------ the cogs

        private void UpdateCogs(bool drowned)
        {
            bool near = owner.CameraNear(cogs[0].at.position, 45f);
            HcDeep.Fade(cogSound, drowned && near ? SuPipes.Loudness * 0.7f : 0f, 0.6f);
            if (!drowned)
            {
                return;
            }
            cogAngle = Mathf.Repeat(cogAngle + Time.deltaTime, 100000f);
            var p = PlayerWarp.Local;
            bool here = p != null && !p.isPlayerDead && p.isPlayerControlled && p.isInsideFactory && hurt <= 0f;
            foreach (var (at, radius, speed, rest) in cogs)
            {
                if (near)
                {
                    at.localRotation = rest * Quaternion.Euler(0f, 0f, Mathf.Repeat(speed * cogAngle, 360f));
                }
                if (here)
                {
                    var v = at.InverseTransformPoint(p.transform.position + Vector3.up * 1.1f);
                    if (Mathf.Abs(v.z) < 0.6f && v.x * v.x + v.y * v.y < radius * radius)
                    {
                        hurt = 1f;
                        here = false;
                        owner.PlayAt("su_hit", p.transform.position, 5f, 45f, 1f, 0.8f);
                        p.KillPlayer(Vector3.zero, true, CauseOfDeath.Crushing);
                    }
                }
            }
        }

        /// <summary>Test: as if the lever had been pulled (11 fan, 12 pump), or the apparatus taken (3).</summary>
        public static void DebugAsk(byte what)
        {
            if (what == Rise)
            {
                Tell(Rise, 0f);
            }
            else
            {
                Net.ToHost("SuAsk", w => w.WriteValueSafe(what));
            }
        }

        public string Debug() => $"fan {(fan != null ? $"{fan.speed:0.00} at {fan.at.position} lever {fanArm.position} fwd {fan.at.forward}" : "none")}; screw {(screw != null ? $"{screw.speed:0.00} at {screw.at.position} lever {screwArm.position}" : "none")}; hall {(hall != null ? $"level {hall.level:0.00} rest {hall.rest:0.00} floor {hall.floor:0.00}" : "none")}; pools {string.Join(" ", pools.Select(p => $"{p.tile.name.Replace("(Clone)", "")} {p.level:0.00}"))}; cogs {cogs.Count}; lung {(lung != null ? lung.isLungDocked.ToString() : "-")}";
    }
}
