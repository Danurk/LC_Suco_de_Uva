using System;
using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// The game's zap gun and shotgun only know the game's own enemies (EnemyAICollisionDetect, a NetworkObject of
    /// their own). Our monsters have neither, so both weapons went right through them. A Zappable on the same object
    /// as the hitbox makes the zap gun lock on it; the host keeps the monster stunned for as long as the arc holds.
    /// </summary>
    internal sealed class Zappable : MonoBehaviour, IShockableWithGun
    {
        private static readonly List<Zappable> all = new List<Zappable>();

        private string kind;
        private byte id;
        private float hard;
        private Func<bool> can;
        private Action<int> hold;
        private Func<Vector3> at;
        private Collider box;
        private Vector3 last;

        /// <summary>can: may it be caught now (asked on the shooter's copy). hold: host, every frame the arc is on it, with the shooter.
        /// at: where the arc ends, if not in the middle of the hitbox.</summary>
        internal static void Put(GameObject hitbox, string kind, byte id, float hard, Func<bool> can, Action<int> hold, Func<Vector3> at = null)
        {
            var z = hitbox.AddComponent<Zappable>();
            z.kind = kind;
            z.id = id;
            z.hard = hard;
            z.can = can;
            z.hold = hold;
            z.at = at;
            z.box = hitbox.GetComponent<Collider>();
            z.last = hitbox.transform.position;
        }

        internal static Zappable Find(string kind, byte id) => all.FirstOrDefault(z => z != null && z.id == id && z.kind == kind);

        /// <summary>Is one of our monsters right by this place (it has somebody in its hands, or is about to)?</summary>
        internal static bool Beside(Vector3 at, float reach) => all.Any(z => z != null && z.There && (z.At - at).sqrMagnitude < reach * reach);

        internal string Kind => kind;

        internal byte Id => id;

        internal bool There => this != null && isActiveAndEnabled && box != null && box.enabled && can();

        internal void Hold(int who) => hold(who);

        private void Awake() => all.Add(this);

        private void OnDestroy() => all.Remove(this);

        internal Vector3 At
        {
            get
            {
                if (this != null && box != null && box.enabled && gameObject.activeInHierarchy)
                {
                    last = at != null ? at() : box.bounds.center;
                }
                return last;
            }
        }

        public bool CanBeShocked() => There;

        public float GetDifficultyMultiplier() => hard;

        public Vector3 GetShockablePosition() => At;

        public Transform GetShockableTransform() => ZapGun.Point(At);

        /// <summary>The game sends this over the network to tell the others what is being shocked: ours travel as the gun itself (see ZapRelay).</summary>
        public NetworkObject GetNetworkObject()
        {
            var me = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            return me != null && me.currentlyHeldObjectServer is PatcherTool gun ? gun.NetworkObject : null;
        }

        public void ShockWithGun(PlayerControllerB shockedByPlayer) => ZapGun.Begin(this, shockedByPlayer);

        public void StopShockingWithGun() => ZapGun.End();
    }

    /// <summary>On every zap gun: what the other players' copies shock when the target is one of ours.</summary>
    internal sealed class ZapRelay : MonoBehaviour, IShockableWithGun
    {
        internal PatcherTool Gun;
        private Vector3 last;

        public bool CanBeShocked() => false;

        public float GetDifficultyMultiplier() => 0.5f;

        public Vector3 GetShockablePosition()
        {
            var who = Gun != null ? Gun.playerHeldBy : null;
            var z = who != null ? ZapGun.TargetOf((int)who.playerClientId) : null;
            if (z != null)
            {
                last = z.At;
            }
            else if (who != null)
            {
                last = who.gameplayCamera.transform.position + who.gameplayCamera.transform.forward * 4f;
            }
            return last;
        }

        public Transform GetShockableTransform() => transform;

        public NetworkObject GetNetworkObject() => Gun != null ? Gun.NetworkObject : null;

        public void ShockWithGun(PlayerControllerB shockedByPlayer)
        {
        }

        public void StopShockingWithGun()
        {
        }
    }

    internal sealed class ZapGun : MonoBehaviour
    {
        private const float Beat = 0.3f, Lost = 1.2f;

        private sealed class Arc
        {
            public Zappable On;
            public float Until;
        }

        private static readonly Dictionary<int, Arc> arcs = new Dictionary<int, Arc>();
        private static ZapGun keeper;
        private static Zappable mine;
        private static float beatIn;

        internal static void Register()
        {
            Net.On("ZapUp", (s, r) =>
            {
                r.ReadValueSafe(out byte who);
                r.ReadValueSafe(out string kind);
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out bool on);
                if (!Net.IsHost || !Net.Owns(s, who))
                {
                    return;
                }
                Net.ToAll("Zap", w =>
                {
                    w.WriteValueSafe(who);
                    w.WriteValueSafe(kind);
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(on);
                });
            });
            Net.On("Zap", (s, r) =>
            {
                r.ReadValueSafe(out byte who);
                r.ReadValueSafe(out string kind);
                r.ReadValueSafe(out byte id);
                r.ReadValueSafe(out bool on);
                var z = on ? Zappable.Find(kind, id) : null;
                if (z == null)
                {
                    if (arcs.Remove(who) && Net.IsHost)
                    {
                        Plugin.Log.LogInfo($"Zap gun: player {who} let go of {kind} {id}.");
                    }
                    return;
                }
                if (!arcs.TryGetValue(who, out var arc) || arc.On != z)
                {
                    arcs[who] = arc = new Arc { On = z };
                    if (Net.IsHost)
                    {
                        Plugin.Log.LogInfo($"Zap gun: player {who} has {kind} {id}.");
                    }
                }
                arc.Until = Time.time + Lost;
            });
            var go = new GameObject("BowserMod.ZapGun") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            keeper = go.AddComponent<ZapGun>();
        }

        /// <summary>The camera of whoever shoots follows this and not the monster itself, which can go away at any moment.</summary>
        internal static Transform Point(Vector3 at)
        {
            keeper.transform.position = at;
            return keeper.transform;
        }

        internal static Zappable TargetOf(int who) => arcs.TryGetValue(who, out var arc) && arc.Until > Time.time ? arc.On : null;

        internal static void Begin(Zappable z, PlayerControllerB by)
        {
            if (by != null && by == GameNetworkManager.Instance.localPlayerController)
            {
                mine = z;
                beatIn = Beat;
                Send(true);
            }
        }

        internal static void End()
        {
            if (mine is object)
            {
                Send(false);
                mine = null;
            }
        }

        private static void Send(bool on)
        {
            var me = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (me == null)
            {
                return;
            }
            byte who = (byte)me.playerClientId, id = mine.Id;
            string kind = mine.Kind;
            Net.ToHost("ZapUp", w =>
            {
                w.WriteValueSafe(who);
                w.WriteValueSafe(kind);
                w.WriteValueSafe(id);
                w.WriteValueSafe(on);
            });
        }

        private void Update()
        {
            if (mine is object)
            {
                var me = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
                var gun = me != null ? me.currentlyHeldObjectServer as PatcherTool : null;
                if (gun == null || !gun.isShocking || me.isPlayerDead)
                {
                    End();
                }
                else if (!mine.There)
                {
                    // it died or went where no gun reaches: the arc has nothing to hold on to
                    gun.StopShockingAnomalyOnClient();
                    End();
                }
                else
                {
                    transform.position = mine.At;
                    if ((beatIn -= Time.deltaTime) <= 0f)
                    {
                        beatIn = Beat;
                        Send(true);
                    }
                }
            }
            if (arcs.Count == 0)
            {
                return;
            }
            foreach (var who in arcs.Keys.ToList())
            {
                var arc = arcs[who];
                if (arc.Until < Time.time || arc.On == null)
                {
                    arcs.Remove(who);
                }
                else if (Net.IsHost && arc.On.There)
                {
                    arc.On.Hold(who);
                }
            }
        }
    }

    [HarmonyPatch]
    internal static class WeaponPatches
    {
        private const int Monsters = 1 << 19;
        private static readonly RaycastHit[] struck = new RaycastHit[48];

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GrabbableObject), nameof(GrabbableObject.Start))]
        private static void Relay(GrabbableObject __instance)
        {
            if (__instance is PatcherTool gun && !gun.TryGetComponent<ZapRelay>(out _))
            {
                gun.gameObject.AddComponent<ZapRelay>().Gun = gun;
            }
        }

        /// <summary>
        /// The game's shotgun skips whatever is not one of its enemies. Same reach and strength here, but only what stands
        /// in front of the barrel, and each monster once (they have more than one hitbox).
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ShotgunItem), nameof(ShotgunItem.ShootGun))]
        private static void Shot(ShotgunItem __instance, Vector3 shotgunPosition, Vector3 shotgunForward)
        {
            if (!__instance.IsOwner)
            {
                return;
            }
            int n = Physics.SphereCastNonAlloc(new Ray(shotgunPosition - shotgunForward * 5f, shotgunForward), 5f, struck, 20f, Monsters, QueryTriggerInteraction.Collide);
            var best = new Dictionary<object, (IHittable at, float far)>();
            for (int i = 0; i < n; i++)
            {
                var c = struck[i].collider;
                if (c == null || !c.TryGetComponent<IHittable>(out var h) || h.GetType().Assembly != typeof(Plugin).Assembly)
                {
                    continue;
                }
                var at = c.ClosestPoint(shotgunPosition + shotgunForward * Mathf.Clamp(Vector3.Dot(c.bounds.center - shotgunPosition, shotgunForward), 0f, 15f));
                var d = at - shotgunPosition;
                float far = d.magnitude;
                if (far > 15f || far > 0.6f && Vector3.Angle(shotgunForward, d) > (far < 3.7f ? 30f : 18f) ||
                    Physics.Linecast(shotgunPosition, at, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                object whose = Whose(h);
                if (!best.TryGetValue(whose, out var b) || far < b.far)
                {
                    best[whose] = (h, far);
                }
            }
            foreach (var b in best.Values)
            {
                b.at.Hit(b.far < 3.7f ? 5 : b.far < 6f ? 3 : 2, shotgunForward, __instance.playerHeldBy, true);
            }
        }

        /// <summary>The gun takes the nearest target and players count as well: with a friend in a monster's arms it got the friend. The monster comes first.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerControllerB), "IShockableWithGun.CanBeShocked")]
        private static void Friend(PlayerControllerB __instance, ref bool __result)
        {
            if (__result && Zappable.Beside(__instance.transform.position + Vector3.up * 1.2f, 2.6f))
            {
                __result = false;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(StunGrenadeItem), nameof(StunGrenadeItem.StunExplosion))]
        private static void Dazzle(Vector3 explosionPosition)
        {
            if (Net.IsHost)
            {
                DarkSouls.AbyssWatcher.HostDazzle(explosionPosition);
            }
        }

        internal static object Whose(IHittable h) => h is Pueblo.FolkHitbox f ? "folk" + f.Id : h is DarkSouls.AbyssWatcherHitbox w ? "watcher" + w.Owner : h.GetType().Name;
    }
}
