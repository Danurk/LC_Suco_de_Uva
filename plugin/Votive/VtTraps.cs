using System.Linq;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Votive
{
    /// <summary>
    /// The two machines of the city that still do what they were built for, as the paintings show them. The feeding floor: a whole
    /// passage laid with leaves of stone. Whoever walks on them has a few seconds, then pair after pair lets go, from the end they came in by; a
    /// lever at either end does it at once. The bell: the lever lets it fall;
    /// its rim crushes, whoever stands right in the middle is safe under it, and everything in the city has heard it.
    /// The host decides when, everybody runs the same clockwork.
    /// </summary>
    internal class VtTraps : MonoBehaviour
    {
        private const byte Creak = 1, Open = 2, Drop = 3, AskOpen = 11, AskDrop = 12, AskOpenFar = 13;
        private const float LeverWarn = 0.7f, SwingTime = 0.42f, OpenFor = 7f, ShutTime = 4f, LeafAngle = 84f, StepWalk = 0.34f, StepLever = 0.13f;
        private const float BellDelay = 0.3f, BellPull = 17f, BellDown = 14f, BellRaise = 7.5f, RimIn = 1.5f, RimOut = 2.75f;

        private static VtTraps instance;

        private VtCrypt crypt;
        private Transform floor, bell, bellArm, chain;
        private Pair[] pairs = new Pair[0];
        private readonly Transform[] floorArm = new Transform[2];
        private readonly InteractTrigger[] floorLever = new InteractTrigger[2];
        private InteractTrigger bellLever;
        private NavMeshObstacle bellBlock;
        private Vector2 half;
        private float bellTop, floorAt = -100f, warn, bellAt = -100f, hostFloor, hostBell, stood;
        private bool shutting = true, landed = true, raising, fromFar;
        private float step, bellPull = -100f;
        private readonly float[] floorPull = { -100f, -100f };

        /// <summary>Two leaves that meet in the middle of the passage, each hung on its wall.</summary>
        private class Pair
        {
            public Transform l, r;
            public Collider[] solid;
            public NavMeshObstacle gap;
            public bool open;
        }

        public static void RegisterMessages()
        {
            Net.On("VtTrapAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                if (Net.IsHost && instance != null)
                {
                    instance.HostAsk(what);
                }
            });
            Net.On("VtTrap", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out float seconds);
                r.ReadValueSafe(out bool far);
                if (sender == NetworkManager.ServerClientId)
                {
                    instance?.Apply(what, seconds, far);
                }
            });
        }

        public void Setup(VtCrypt owner, Transform[] all)
        {
            instance = this;
            crypt = owner;
            var left = all.Where(t => t.name.StartsWith("CR_LeafL")).OrderBy(t => t.name).ToArray();
            var right = all.Where(t => t.name.StartsWith("CR_LeafR")).OrderBy(t => t.name).ToArray();
            if (left.Length > 0 && left.Length == right.Length)
            {
                floor = left[0].parent;
                pairs = left.Select((l, i) => new Pair { l = l, r = right[i], solid = new[] { l, right[i] }.Select(x => x.GetComponentInChildren<Collider>(true)).ToArray() }).ToArray();
                var size = ((BoxCollider)pairs[0].solid[0]).size;
                half = new Vector2(size.x, size.z * 0.5f);
                foreach (var p in pairs)
                {
                    // while it hangs open nothing on legs walks over it
                    var g = new GameObject("CR_FeedGap");
                    g.transform.SetParent(floor, false);
                    g.transform.localPosition = new Vector3(0f, 1f, p.l.localPosition.z);
                    p.gap = g.AddComponent<NavMeshObstacle>();
                    p.gap.shape = NavMeshObstacleShape.Box;
                    p.gap.size = new Vector3(half.x * 2f, 3f, half.y * 2f);
                    p.gap.carving = true;
                    p.gap.enabled = false;
                }
                floorLever[0] = Lever(all.First(t => t.name == "CR_Lever_Feed"), out floorArm[0], AskOpen);
                floorLever[1] = Lever(all.First(t => t.name == "CR_Lever_Feed2"), out floorArm[1], AskOpenFar);
            }
            bell = all.FirstOrDefault(t => t.name == "CR_Bell");
            if (bell != null)
            {
                bellTop = bell.localPosition.y;
                chain = bell.Find("CR_BellChain");
                bellLever = Lever(all.First(t => t.name == "CR_Lever_Bell"), out bellArm, AskDrop);
                bellBlock = bell.gameObject.AddComponent<NavMeshObstacle>();
                bellBlock.shape = NavMeshObstacleShape.Capsule;
                bellBlock.radius = RimOut;
                bellBlock.height = 5f;
                bellBlock.center = new Vector3(0f, 2.4f, 0f);
                bellBlock.carving = true;
                bellBlock.enabled = false;
            }
        }

        private static InteractTrigger Lever(Transform post, out Transform arm, byte ask)
        {
            arm = post.Find("Arm");
            var t = DrillFx.Trigger(post, "CR_Use", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 1f, 0.8f), 0.6f, p => Net.ToHost("VtTrapAsk", w => w.WriteValueSafe(ask)));
            t.hoverTip = "Pull the lever : [LMB]";
            t.disabledHoverTip = "[It will not move yet]";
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
            // already giving way: the lever only makes it quicker
            if ((what == AskOpen || what == AskOpenFar) && floor != null && (Time.time > hostFloor || Time.time < floorAt + warn - LeverWarn))
            {
                Tell(Open, LeverWarn, what == AskOpenFar);
                hostFloor = Time.time + LeverWarn + Whole(StepLever) + 1.5f;
            }
            else if (what == AskDrop && bell != null && Time.time > hostBell)
            {
                Tell(Drop, 0f);
                hostBell = Time.time + BellDelay + 1f + BellDown + BellRaise + 2f;
            }
        }

        private static void Tell(byte what, float seconds, bool far = false) => Net.ToAll("VtTrap", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(seconds);
            w.WriteValueSafe(far);
        });

        /// <summary>From the first pair that goes until the last one is shut again.</summary>
        private float Whole(float each) => (pairs.Length - 1) * each + SwingTime + OpenFor + ShutTime;

        private void HostWatch()
        {
            if (floor == null || Time.time < hostFloor)
            {
                stood = 0f;
                return;
            }
            PlayerControllerB weight = null;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory && OnFloor(p.transform.position, 0.6f) >= 0)
                {
                    weight = p;
                    break;
                }
            }
            stood = weight != null ? stood + Time.deltaTime : 0f;
            if (stood > 0.12f)
            {
                stood = 0f;
                float s = Mathf.Clamp(ModConfig.VotiveFloorSeconds.Value, 1.5f, 15f);
                // it goes from the end they came in by: whoever keeps walking gets across, whoever stands still or turns back does not
                Tell(Creak, s, OnFloor(weight.transform.position, 0.6f) >= pairs.Length / 2);
                hostFloor = Time.time + s + Whole(StepWalk) + 1.5f;
            }
        }

        // ------------------------------------------------------------------ everybody

        private void Apply(byte what, float seconds, bool far)
        {
            switch (what)
            {
                case Creak:
                case Open:
                    if (floor == null)
                    {
                        return;
                    }
                    floorAt = Time.time;
                    warn = seconds;
                    shutting = false;
                    fromFar = far;
                    step = what == Open ? StepLever : StepWalk;
                    if (what == Open)
                    {
                        floorPull[far ? 1 : 0] = Time.time;
                        crypt.PlayAt("cr_lever", floorArm[far ? 1 : 0].position, 3f, 30f, 0.9f);
                    }
                    else
                    {
                        crypt.PlayAt("cr_creak", Middle(), 5f, 42f, 1f, Mathf.Clamp(4.3f / Mathf.Max(seconds, 1f), 0.7f, 1.6f));
                    }
                    Plugin.Log.LogInfo($"Votive interior: the feeding floor {(what == Open ? "was opened with the lever" : "gives way")} in {seconds:0.0} s, from the {(far ? "far" : "near")} end.");
                    break;
                case Drop:
                    if (bell == null)
                    {
                        return;
                    }
                    bellAt = Time.time;
                    bellPull = Time.time;
                    landed = raising = false;
                    crypt.PlayAt("cr_lever", bellArm.position, 3f, 30f, 0.9f);
                    crypt.PlayAt("cr_bell_fall", bell.position + Vector3.up * 5f, 6f, 45f, 1f);
                    break;
            }
        }

        private Vector3 Middle() => (Middle(pairs[0]) + Middle(pairs[pairs.Length - 1])) * 0.5f;

        private static Vector3 Middle(Pair p) => (p.l.position + p.r.position) * 0.5f;

        /// <summary>Which pair of leaves is this on (feet not higher than "up" above them)? -1: none.</summary>
        private int OnFloor(Vector3 at, float up)
        {
            var a = floor.InverseTransformPoint(at);
            float along = a.z - pairs[0].l.localPosition.z + half.y;
            int i = Mathf.FloorToInt(along / (half.y * 2f));
            return Mathf.Abs(a.x) < half.x && a.y > -0.7f && a.y < up && i >= 0 && i < pairs.Length ? i : -1;
        }

        /// <summary>For the traps of the day (DunHazards): a mine on a leaf would be left hanging in the air.</summary>
        public static bool OnLeaves(Vector3 at) =>
            Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var hit, 1.6f, 1 << 8, QueryTriggerInteraction.Ignore) && hit.transform.parent != null && hit.transform.parent.name.StartsWith("CR_Leaf");

        private void Update()
        {
            if (Net.IsHost)
            {
                HostWatch();
            }
            if (floor != null)
            {
                UpdateFloor();
            }
            if (bell != null)
            {
                UpdateBell();
            }
        }

        private static float Arm(float since) => Mathf.Lerp(-35f, 38f, Mathf.Clamp01(since / 0.28f) * (1f - Mathf.SmoothStep(0f, 1f, (since - 9f) / 2.5f)));

        private void UpdateFloor()
        {
            float t = Time.time - floorAt;
            bool busy = t < warn + Whole(step) + 1f;
            for (int i = 0; i < 2; i++)
            {
                floorLever[i].interactable = !busy || t < warn - LeverWarn;
                floorArm[i].localRotation = Quaternion.Euler(Arm(Time.time - floorPull[i]), 0f, 0f);
            }
            if (!busy && shutting)
            {
                return;
            }
            for (int i = 0; i < pairs.Length; i++)
            {
                var p = pairs[i];
                float down = t - warn - step * (fromFar ? pairs.Length - 1 - i : i), k, sag = 0f;
                if (down < 0f)
                {
                    // it settles a little at a time: one feels it before it goes
                    k = 0f;
                    sag = 0.085f * Mathf.Clamp01(t / 0.2f) * 0.5f + 0.085f * 0.5f * Mathf.Clamp01(t / Mathf.Max(warn, 0.1f));
                }
                else if (down < SwingTime + OpenFor)
                {
                    k = Mathf.Clamp01(down / SwingTime);
                    k *= k;
                    if (!p.open)
                    {
                        p.open = true;
                        LetGo(p, i);
                    }
                }
                else
                {
                    k = 1f - Mathf.SmoothStep(0f, 1f, (down - SwingTime - OpenFor) / ShutTime);
                    if (!shutting)
                    {
                        crypt.PlayAt("cr_shut", Middle(), 7f, 52f, 0.9f);
                        shutting = true;
                    }
                }
                bool solid = !p.open || k < 0.02f && down > SwingTime;
                if (p.open && solid)
                {
                    p.open = false;
                    p.gap.enabled = false;
                    foreach (var c in p.solid)
                    {
                        c.enabled = true;
                    }
                }
                p.l.localRotation = Quaternion.Euler(0f, 0f, -LeafAngle * k);
                p.r.localRotation = Quaternion.Euler(0f, 0f, LeafAngle * k);
                p.l.localPosition = new Vector3(p.l.localPosition.x, -sag, p.l.localPosition.z);
                p.r.localPosition = new Vector3(p.r.localPosition.x, -sag, p.r.localPosition.z);
            }
        }

        private void LetGo(Pair pair, int index)
        {
            var at = Middle(pair);
            int order = fromFar ? pairs.Length - 1 - index : index;
            crypt.PlayAt("cr_open", at, 7f, 70f, order == 0 ? 1f : 0.7f, 1f - 0.03f * order);
            if (order == 0)
            {
                RoundManager.Instance.PlayAudibleNoise(Middle(), 32f, 0.9f, 0, false, 14621);
            }
            foreach (var c in pair.solid)
            {
                c.enabled = false;
            }
            pair.gap.enabled = true;
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && (p.transform.position - at).sqrMagnitude < 9f * 9f)
            {
                HUDManager.Instance.ShakeCamera(order == 0 ? ScreenShakeType.Big : ScreenShakeType.Small);
            }
            // what lay on it goes down with it
            foreach (var hit in Physics.OverlapBox(at + floor.up * 0.5f, new Vector3(half.x, 0.8f, half.y), floor.rotation, 1 << 6, QueryTriggerInteraction.Collide))
            {
                var g = hit.GetComponentInParent<GrabbableObject>();
                if (g != null && !g.isHeld && !g.isHeldByEnemy && g.parentObject == null && g.grabbable && OnFloor(g.transform.position, 1.2f) == index)
                {
                    g.FallToGround();
                }
            }
            if (!Net.IsHost)
            {
                return;
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToList())
            {
                if (e != null && !e.isEnemyDead && e.enemyType.canDie && OnFloor(e.transform.position, 0.6f) == index)
                {
                    Plugin.Log.LogInfo($"Votive interior: the floor took {e.enemyType.enemyName}.");
                    e.KillEnemyOnOwnerClient(true);
                }
            }
        }

        private void UpdateBell()
        {
            float t = Time.time - bellAt - BellDelay, fall = Mathf.Sqrt(2f * bellTop / BellPull);
            bool busy = t < fall + BellDown + BellRaise + 1.5f;
            bellLever.interactable = !busy;
            bellArm.localRotation = Quaternion.Euler(Arm(Time.time - bellPull), 0f, 0f);
            float y = bellTop;
            if (busy && t > 0f)
            {
                y = t < fall ? bellTop - 0.5f * BellPull * t * t : t < fall + BellDown ? 0f : bellTop * Mathf.SmoothStep(0f, 1f, (t - fall - BellDown) / BellRaise);
                if (t >= fall && !landed)
                {
                    landed = true;
                    Strike();
                }
                if (t >= fall + BellDown && !raising)
                {
                    raising = true;
                    crypt.PlayAt("cr_bell_up", bell.position + Vector3.up * 6f, 5f, 42f, 0.8f);
                }
            }
            if (Mathf.Abs(bell.localPosition.y - y) > 0.0005f)
            {
                bell.localPosition = new Vector3(bell.localPosition.x, Mathf.Max(0.02f, y), bell.localPosition.z);
                // the chain comes out of the roof as the bell goes down
                for (int i = 0; i < chain.childCount; i++)
                {
                    var c = chain.GetChild(i).gameObject;
                    bool show = chain.localPosition.y + y + i * 1.08f < 13.9f;
                    if (c.activeSelf != show)
                    {
                        c.SetActive(show);
                    }
                }
            }
            bool down = busy && t > fall - 0.1f && y < 1.6f;
            if (bellBlock.enabled != down)
            {
                bellBlock.enabled = down;
            }
        }

        private float FromBell(Vector3 at)
        {
            var v = bell.parent.InverseTransformPoint(at) - new Vector3(bell.localPosition.x, 0f, bell.localPosition.z);
            return Mathf.Abs(v.y) > 3f ? 99f : new Vector2(v.x, v.z).magnitude;
        }

        private void Strike()
        {
            var at = new Vector3(bell.position.x, bell.parent.position.y + 1f, bell.position.z);
            crypt.PlayAt("cr_bell", at, 14f, 230f, 1f);
            RoundManager.Instance.PlayAudibleNoise(at, 70f, 1f, 0, false, 14622);
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && p.isInsideFactory)
            {
                float d = FromBell(p.transform.position);
                if (d < RimIn)
                {
                    // under it: deaf for a while, but nothing gets in
                    p.DamagePlayer(10, true, true, CauseOfDeath.Blast);
                    SoundManager.Instance.earsRingingTimer = 1f;
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.VeryStrong);
                }
                else if (d < RimOut)
                {
                    p.KillPlayer(Vector3.zero, true, CauseOfDeath.Crushing);
                }
                else if (d < 22f)
                {
                    HUDManager.Instance.ShakeCamera(d < 9f ? ScreenShakeType.Big : ScreenShakeType.Small);
                }
            }
            if (!Net.IsHost)
            {
                return;
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToList())
            {
                if (e != null && !e.isEnemyDead && e.enemyType.canDie && FromBell(e.transform.position) < RimOut)
                {
                    Plugin.Log.LogInfo($"Votive interior: the bell crushed {e.enemyType.enemyName}.");
                    e.KillEnemyOnOwnerClient(false);
                }
            }
        }

        public string Debug() => $"floor {(floor != null ? $"{Time.time - floorAt:0.0}s ago, open {string.Join("", pairs.Select(p => p.open ? "o" : "-"))}, from the {(fromFar ? "far" : "near")} end, at {Middle()}" : "none")}; bell {(bell != null ? $"{Time.time - bellAt:0.0}s ago, up {bell.localPosition.y:0.0}, at {bell.position}" : "none")}";
    }
}
