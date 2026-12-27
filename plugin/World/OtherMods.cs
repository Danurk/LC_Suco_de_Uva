using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Two mods the crew plays with. LethalCasino was made for an older version of the game and calls two things that are gone: at every main menu it broke
    /// off everything that starts after it (Mirage among them), and nobody could bet at the roulette. The rockets and other explosions of LethalThings
    /// make their own damage, so nothing of ours noticed them. Each repair looks first whether it is still needed.
    /// </summary>
    internal static class OtherMods
    {
        internal const string Casino = "mrgrm7.LethalCasino", Things = "evaisa.lethalthings", ThingsNew = "HQ_Team.LethalThingsReloaded.Internals";

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static FieldInfo bets;
        private static MethodInfo fuse;
        private static object near;
        private static readonly Collider[] met = new Collider[24];
        private static float blastAt = -99f;
        private static Vector3 blastWhere;

        /// <summary>Once, after our own patches; those mods load before ours when they are there.</summary>
        internal static void Mend(Harmony harmony)
        {
            Try("LethalCasino", () => MendCasino(harmony));
            Try("LethalThings", () => HearBlasts(harmony));
        }

        private static void Try(string what, Action act)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"{what} is here, but not as we know it; left as it is: {(e.InnerException ?? e).Message}");
            }
        }

        private static Assembly Of(string guid) =>
            Chainloader.PluginInfos.TryGetValue(guid, out var info) && !ReferenceEquals(info.Instance, null) ? info.Instance.GetType().Assembly : null;

        // ------------------------------------------------------------------ LethalCasino

        private static void MendCasino(Harmony harmony)
        {
            var casino = Of(Casino);
            if (casino == null)
            {
                return;
            }
            var done = new List<string>();
            var start = AccessTools.Method(typeof(MenuManager), "Start");
            if (typeof(MenuManager).GetMethod("DisplayMenuNotification", Any, null, new[] { typeof(string), typeof(string) }, null) == null)
            {
                // all it does there is warn about another mod that nobody has any more
                foreach (var p in Harmony.GetPatchInfo(start)?.Postfixes.Where(p => p.owner == Casino).ToList() ?? new List<Patch>())
                {
                    harmony.Unpatch(start, p.PatchMethod);
                    done.Add("the main menu");
                }
            }
            if (typeof(HUDManager).GetField("loadingDarkenScreen", Any) == null)
            {
                var table = casino.GetType("LethalCasino.Custom.Roulette", true);
                bets = table.GetField("localPlayerBetStrategies", Any) ?? throw new MissingFieldException("localPlayerBetStrategies");
                harmony.Patch(table.GetMethod("PlaceBetClientRpc", Any), transpiler: new HarmonyMethod(typeof(OtherMods), nameof(OwnPanel)));
                done.Add("the roulette");
            }
            if (done.Count > 0)
            {
                Plugin.Log.LogInfo($"LethalCasino {Chainloader.PluginInfos[Casino].Metadata.Version} was made for an older version of the game: mended {string.Join(" and ", done)}.");
            }
        }

        private static IEnumerable<CodeInstruction> OwnPanel(IEnumerable<CodeInstruction> code)
        {
            int n = 0;
            foreach (var c in code)
            {
                if (c.operand is MethodInfo m && m.Name == "UpdateLocalPlayerBetHUD")
                {
                    n++;
                    c.opcode = System.Reflection.Emit.OpCodes.Call;
                    c.operand = AccessTools.Method(typeof(OtherMods), nameof(Panel));
                }
                yield return c;
            }
            if (n == 0)
            {
                Plugin.Log.LogWarning("LethalCasino: the roulette's panel was not where we expected it.");
            }
        }

        /// <summary>Its own panel wrote on the loading screen, which this version of the game keeps hidden during the day: the bets stand with the keys now.</summary>
        private static void Panel(Component table)
        {
            if (!table.TryGetComponent<BetPanel>(out var panel))
            {
                panel = table.gameObject.AddComponent<BetPanel>();
            }
            panel.Bets = (Dictionary<GrabbableObject, string>)bets.GetValue(table);
        }

        /// <summary>What this player has on the table, for as long as it lies there.</summary>
        private sealed class BetPanel : MonoBehaviour
        {
            internal Dictionary<GrabbableObject, string> Bets;
            private readonly List<string> lines = new List<string>();
            private float next;

            private void Update()
            {
                if (Time.time >= next)
                {
                    next = Time.time + 0.2f;
                    lines.Clear();
                    foreach (var on in Bets.Where(b => b.Key != null).GroupBy(b => b.Value))
                    {
                        lines.Add($"Bet ■{on.Sum(b => b.Key.scrapValue)} on {on.Key}");
                    }
                }
                foreach (var line in lines)
                {
                    Hints.Key(line);
                }
            }
        }

        // ------------------------------------------------------------------ LethalThings

        private static void HearBlasts(Harmony harmony)
        {
            foreach (var mod in new[] { Things, ThingsNew })
            {
                var parts = Of(mod);
                if (parts == null)
                {
                    continue;
                }
                var boom = (parts.GetType("LethalThings.Utilities") ?? parts.GetType("LethalThings.EXPLOOOOOOOOOOOSIONUtilities"))?.GetMethod("CreateExplosion", Any);
                if (boom == null)
                {
                    throw new MissingMethodException("CreateExplosion");
                }
                harmony.Patch(boom, postfix: new HarmonyMethod(typeof(OtherMods), nameof(Blast)));
                // only the restored version has a fuse that feels enemies on the way; the old rocket bursts where it lands
                var rocket = parts.GetType("LethalThings.MonoBehaviours.Missile");
                fuse = rocket?.GetMethod("BeginExplosion", Any);
                if (fuse != null)
                {
near = Enum.Parse(fuse.GetParameters()[0].ParameterType, "EnemyProximity");
                    harmony.Patch(rocket.GetMethod("FixedUpdate", Any), postfix: new HarmonyMethod(typeof(OtherMods), nameof(Feel)));
                }
                Plugin.Log.LogInfo($"LethalThings {Chainloader.PluginInfos[mod].Metadata.Version} is here: its rockets count for our monsters too.");
            }
        }

        /// <summary>Host: a rocket that meets one of our monsters in the air bursts there, as it does with the game's own.</summary>
        private static void Feel(Component __instance)
        {
            if (!Net.IsHost || !__instance.TryGetComponent<Rigidbody>(out var body))
            {
                return;
            }
            var step = body.velocity * Time.fixedDeltaTime;
            int n = Physics.OverlapCapsuleNonAlloc(body.position, body.position + step, 0.6f, met, 1 << 19, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                if (met[i].TryGetComponent<IHittable>(out var ours) && ours.GetType().Assembly == typeof(Plugin).Assembly)
                {
                    fuse.Invoke(__instance, new[] { near });
                    return;
                }
            }
        }

        /// <summary>Runs on every copy, on the host twice for one rocket. Not the shock of a power outlet, which is made with the same thing.</summary>
        private static void Blast(Vector3 explosionPosition, float maxDamageRange, CauseOfDeath causeOfDeath)
        {
            if (!Net.IsHost || causeOfDeath != CauseOfDeath.Blast || Time.time - blastAt < 0.4f && (explosionPosition - blastWhere).sqrMagnitude < 4f)
            {
                return;
            }
            blastAt = Time.time;
            blastWhere = explosionPosition;
            Blasts.Host(explosionPosition, Mathf.Min(maxDamageRange, 8f));
        }
    }

    /// <summary>What an explosion of another mod does to what is ours: the same as one of the game's own (mines, eggs, our grenade).</summary>
    internal static class Blasts
    {
        internal static void Host(Vector3 at, float range)
        {
            Pueblo.PbFolk.Instance?.HostBlast(at, Mathf.Max(range, 4f));
            Vesper.VpPale.Instance?.HostBlast(at, Mathf.Max(range, 4f));
            Pyre.PyChoir.Instance?.HostBlast(at, Mathf.Max(range, 4f) + 2.5f);
            Pyre.PySol.Instance?.HostBlast(at, Mathf.Max(range, 4f) + 1.5f);
            Company.CompanyFacility.HostBlast(at, range);
        }
    }
}
