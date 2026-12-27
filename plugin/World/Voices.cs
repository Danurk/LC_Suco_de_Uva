using System;
using BepInEx.Bootstrap;
using BowserMod.Assets;
using HarmonyLib;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BowserMod.World
{
    /// <summary>
    /// The mod Skinwalkers records the crew and lets the monsters repeat it, but it only finds monsters built on the game's own kind, and most of ours
    /// are not. Here ours take their lines from the same recordings, by the same rules: every 15 to 40 seconds, more or less often as its host wants,
    /// only with its option for "other enemies" on. Like there, every player hears lines of their own, and no monster that hunts by ear hears any.
    /// The biggest ones stay silent, as its forest giant and its worm do. With the mod Mirage instead, the lines come through MirageVoices, the same for
    /// everybody. Without either of them nothing of this exists.
    /// </summary>
    internal sealed class Voices : MonoBehaviour
    {
        private const string Guid = "RugbugRedfern.SkinwalkerMod";
        private const float Reach = 100f;

        private static bool looked;
        private static Func<object> store, rules;
        private static System.Reflection.MethodInfo take;
        private static System.Reflection.FieldInfo others, often;

        /// <summary>For tests: how many lines each of ours has spoken on this machine.</summary>
        internal static readonly System.Collections.Generic.Dictionary<string, int> Spoken = new System.Collections.Generic.Dictionary<string, int>();

        private static bool hurry;

        /// <summary>For tests: from now on twelve times as often.</summary>
        internal static void Rush()
        {
            hurry = true;
            foreach (var v in FindObjectsOfType<Voices>(true))
            {
                v.Wait();
            }
        }

        private AudioSource mouth;
        private Func<bool> may;
        private string who;
        private float next, rest;

        internal string Who => who;

        internal bool MaySpeak => this != null && may();

        /// <summary>Do the lines come from Skinwalkers? With both mods there it goes first, so that no monster speaks twice at once.</summary>
        private static bool Skin => ModConfig.SkinwalkerVoices.Value && Found;

        /// <summary>The mouth of this kind of monster nearest to a place.</summary>
        internal static Voices Nearest(string who, Vector3 at, float reach)
        {
            Voices best = null;
            float far = reach * reach;
            foreach (var v in FindObjectsOfType<Voices>())
            {
                float d = (v.transform.position - at).sqrMagnitude;
                if (v.who == who && d < far)
                {
                    best = v;
                    far = d;
                }
            }
            return best;
        }

        internal static void Count(string who) => Spoken[who] = Spoken.TryGetValue(who, out int n) ? n + 1 : 1;

        /// <summary>Carries as far as this one.</summary>
        internal void Shape(AudioSource other)
        {
            other.minDistance = mouth.minDistance;
            other.maxDistance = mouth.maxDistance;
        }

        internal static bool Found
        {
            get
            {
                if (!looked)
                {
                    looked = true;
                    Look();
                }
                return take != null;
            }
        }

        private static void Look()
        {
            if (!Chainloader.PluginInfos.TryGetValue(Guid, out var info) || ReferenceEquals(info.Instance, null))
            {
                return;
            }
            try
            {
                var parts = info.Instance.GetType().Assembly;
                Type keeper = null, net = null;
                foreach (var t in parts.GetTypes())
                {
                    keeper = t.Name == "SkinwalkerModPersistent" ? t : keeper;
                    net = t.Name == "SkinwalkerNetworkManager" ? t : net;
                }
                var one = AccessTools.PropertyGetter(keeper, "Instance");
                store = () => one.Invoke(null, null);
                if (net != null)
                {
                    var two = AccessTools.PropertyGetter(net, "Instance");
                    rules = () => two.Invoke(null, null);
                    others = AccessTools.Field(net, "VoiceEnabled_OtherEnemies");
                    often = AccessTools.Field(net, "VoiceLineFrequency");
                }
                take = AccessTools.Method(keeper, "GetSample");
                Plugin.Log.LogInfo($"Skinwalkers {info.Metadata.Version} is here: our monsters may borrow the crew's voices too.");
            }
            catch (Exception e)
            {
                take = null;
                Plugin.Log.LogWarning("Skinwalkers is here, but not as we know it; our monsters stay silent: " + e.Message);
            }
        }

        /// <param name="may">Is it there, alive and able to speak right now?</param>
        /// <param name="share">Mouths of one monster that take turns: each speaks that many times less often.</param>
        public static void Put(GameObject on, string who, Func<bool> may, float min = 3f, float max = 42f, int share = 1)
        {
            if (!Skin && !MirageVoices.Here)
            {
                return;
            }
            // of its own, so that a line never cuts into the monster's own sounds
            var g = new GameObject("BorrowedVoice");
            g.transform.SetParent(on.transform, false);
            var v = g.AddComponent<Voices>();
            v.mouth = ModAudio.AddSource(g, min, max);
            v.mouth.volume = 1f;
            v.may = may;
            v.who = who;
            v.rest = share;
            v.Wait();
        }

        internal string Report()
        {
            var me = StartOfRound.Instance.localPlayerController;
            return $"{who} {Vector3.Distance(me.transform.position, transform.position):0} m in {next - Time.time:0} s{(may() ? "" : " (not now)")}";
        }

        private static float Often()
        {
            var r = rules?.Invoke();
            return r != null && often?.GetValue(r) is Unity.Netcode.NetworkVariable<float> f ? f.Value : 1f;
        }

        private static bool Allowed()
        {
            var r = rules?.Invoke();
            return !(r != null && others?.GetValue(r) is Unity.Netcode.NetworkVariable<bool> b) || b.Value;
        }

        private void Wait()
        {
            float f = Skin ? Often() : 1f;
            next = f <= 0f ? float.MaxValue : Time.time + Random.Range(15f, 40f) * rest / f / (hurry ? 12f : 1f);
        }

        private void Update()
        {
            if (Time.time < next)
            {
                return;
            }
            Wait();
            if (!Skin)
            {
                if (Net.IsHost && may())
                {
                    MirageVoices.HostSay(this);
                }
                return;
            }
            var me = StartOfRound.Instance != null ? StartOfRound.Instance.localPlayerController : null;
            if (me == null || !may() || !Allowed())
            {
                return;
            }
            var ear = me.isPlayerDead && StartOfRound.Instance.spectateCamera != null ? StartOfRound.Instance.spectateCamera.transform.position : me.transform.position;
            if (Vector3.Distance(ear, transform.position) > Reach)
            {
                return;
            }
            var keeper = store();
            if (keeper != null && take.Invoke(keeper, null) is AudioClip line && line != null)
            {
                mouth.PlayOneShot(line);
                Count(who);
            }
        }
    }
}
