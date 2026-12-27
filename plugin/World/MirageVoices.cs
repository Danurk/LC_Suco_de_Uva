using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BepInEx.Bootstrap;
using BowserMod.Assets;
using BowserMod.Items;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BowserMod.World
{
    /// <summary>
    /// The mod Mirage keeps what a player says on that player's own machine and lets the monsters play it to everybody at once, but it only finds monsters
    /// built on the game's own kind. Ours borrow a voice here: the host picks who is imitated, that player's machine picks the line and streams it through
    /// Mirage, and it comes out of our monster for all. The stream needs an object of the network, which most of ours are not: a few carriers wait for that.
    /// They exist with or without Mirage, so that the list of network objects is the same for everybody. Its rules hold: the host's chance for monsters
    /// other than the Masked, whether one hears oneself while alive, and everybody's own volume, mute and leave to be recorded.
    /// </summary>
    [HarmonyPatch]
    internal static class MirageVoices
    {
        private const string Guid = "qwbarch.Mirage";
        private const int Carriers = 4;
        private const float Reach = 100f;

        private static GameObject prefab;
        private static MirageApi api;
        private static Func<Task<string>> pick;
        private static bool refused, told, failed;
        private static readonly List<BorrowedMouth> pool = new List<BorrowedMouth>();
        // host: who has it as well, and whether their voice may be used
        private static readonly Dictionary<ulong, bool> has = new Dictionary<ulong, bool>();

        /// <summary>For tests: the lines heard on this machine.</summary>
        internal static readonly List<string> Heard = new List<string>();

        internal static MirageApi Api => api;

        internal static bool Here => api != null && ModConfig.MirageVoices.Value;

        internal static void Register()
        {
            prefab = LethalLib.Modules.NetworkPrefabs.CreateNetworkPrefab("BowserMod.BorrowedMouth");
            var net = prefab.GetComponent<NetworkObject>();
            net.AutoObjectParentSync = false;
            net.SynchronizeTransform = false;
            ModAudio.AddSource(prefab, 3f, 42f);
            prefab.AddComponent<BorrowedMouth>();

            Net.On("MirHere", (s, r) =>
            {
                r.ReadValueSafe(out bool lends);
                if (Net.IsHost)
                {
                    has[s] = lends;
                    Plugin.Log.LogInfo($"Mirage: client {s} has it too{(lends ? "" : ", but does not lend their voice to our monsters")}.");
                }
            });
            Net.On("MirSay", (s, r) =>
            {
                r.ReadValueSafe(out ulong carrier);
                r.ReadValueSafe(out byte slot);
                r.ReadValueSafe(out string who);
                r.ReadValueSafe(out Vector3 at);
                if (api == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(carrier, out var o) || !o.TryGetComponent<BorrowedMouth>(out var m) || m.Stream == null)
                {
                    return;
                }
                var from = ModConfig.MirageVoices.Value ? Voices.Nearest(who, at, 40f) : null;
                m.Bind(from, slot);
                if (from != null)
                {
                    Voices.Count(who);
                    Heard.Add($"{who} as player {slot}");
                }
                var me = StartOfRound.Instance.localPlayerController;
                if (me != null && slot == (int)me.playerClientId && ModConfig.MirageVoices.Value)
                {
                    api.Authorize(m.Stream, me.actualClientId); // Mirage asks on the sender's machine as well as on the host's, and does not pass it on
                    Send(m);
                }
            });
        }

        /// <summary>Its libraries come in the background, long after ours: this is the last moment before the first object of the match appears.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(StartOfRound), "Awake")]
        private static void Attach()
        {
            pool.Clear();
            has.Clear();
            told = false;
            if (api != null || refused || prefab == null || !Chainloader.PluginInfos.TryGetValue(Guid, out var info))
            {
                return;
            }
            var parts = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "Mirage");
            if (parts == null)
            {
                Plugin.Log.LogWarning("Mirage is installed, but its libraries are not loaded yet; our monsters stay silent in this match.");
                return;
            }
            try
            {
                var found = new MirageApi(parts);
                var how = found.Picker();
                if (prefab.AddComponent(found.StreamType) == null)
                {
                    throw new NotSupportedException("no stream");
                }
                pick = how;
                api = found;
                Plugin.Log.LogInfo($"Mirage {info.Metadata.Version} is here: our monsters may borrow the crew's voices too.");
            }
            catch (Exception e)
            {
                refused = true;
                Plugin.Log.LogWarning("Mirage is here, but not as we know it; our monsters stay silent: " + (e.InnerException ?? e).Message);
            }
        }

        /// <summary>StartOfRound.Start, with the messages registered: the host puts the carriers there, the others say that they can follow.</summary>
        internal static void MatchStarted()
        {
            if (api == null || !Net.Active)
            {
                return;
            }
            if (!Net.IsHost)
            {
                bool lends = ModConfig.MirageVoices.Value;
                Net.ToHost("MirHere", w => w.WriteValueSafe(lends));
                return;
            }
            Fill();
        }

        private static void Fill()
        {
            pool.RemoveAll(m => m == null);
            while (pool.Count < Carriers)
            {
                var go = UnityEngine.Object.Instantiate(prefab);
                go.GetComponent<NetworkObject>().Spawn();
                pool.Add(go.GetComponent<BorrowedMouth>());
            }
        }

        private static bool There(PlayerControllerB p) => p != null && (p.isPlayerControlled || p.isPlayerDead) && Net.Manager.ConnectedClients.ContainsKey(p.actualClientId);

        /// <summary>Host: this mouth of ours is due. Somebody else's voice, if there is anybody to hear it.</summary>
        internal static void HostSay(Voices v)
        {
            if (!Here || !Net.Active || !Net.IsHost || StartOfRound.Instance == null || !api.Ready)
            {
                return;
            }
            ulong without = Net.Manager.ConnectedClientsIds.Where(c => c != Net.LocalId && !has.ContainsKey(c)).DefaultIfEmpty(ulong.MaxValue).First();
            if (without != ulong.MaxValue)
            {
                if (!told)
                {
                    told = true;
                    Plugin.Log.LogInfo($"Mirage: client {without} does not have it; our monsters stay silent.");
                }
                return;
            }
            if (Random.Range(0, 100) >= api.Chance)
            {
                return;
            }
            Fill();
            var free = pool.FirstOrDefault(m => m.Free);
            var at = v.transform.position;
            var crew = StartOfRound.Instance.allPlayerScripts;
            var near = crew.Where(p => p != null && p.isPlayerControlled && !p.isPlayerDead && (p.transform.position - at).sqrMagnitude < Reach * Reach).ToList();
            if (free == null || near.Count == 0)
            {
                return;
            }
            bool own = api.HearAlive;
            var lenders = crew.Where(p => There(p) && (p.actualClientId == Net.LocalId || has.TryGetValue(p.actualClientId, out bool lends) && lends) &&
                                          (own || p.isPlayerDead || near.Any(n => n != p))).ToList();
            if (lenders.Count == 0)
            {
                return;
            }
            var who = lenders[Random.Range(0, lenders.Count)];
            free.Claim();
            api.Authorize(free.Stream, who.actualClientId);
            ulong id = free.GetComponent<NetworkObject>().NetworkObjectId;
            byte slot = (byte)who.playerClientId;
            string kind = v.Who;
            Net.ToAll("MirSay", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(slot);
                w.WriteValueSafe(kind);
                w.WriteValueSafe(at);
            });
        }

        /// <summary>On the machine of whoever is imitated: one of their own recordings, to everybody.</summary>
        private static async void Send(BorrowedMouth m)
        {
            try
            {
                if (!api.MaySend)
                {
                    return;
                }
                string file = await pick();
                if (file != null && m != null && Net.Active && api.MaySend)
                {
                    await api.Stream(m.Stream, file);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                if (!failed)
                {
                    failed = true;
                    Plugin.Log.LogWarning("Mirage: a line could not be sent (said once): " + (e.InnerException ?? e));
                }
            }
        }

        internal static string Report() =>
            $"api {api != null}, ready {api?.Ready}, {(api != null && api.Ready ? $"chance {api.Chance}, own while alive {api.HearAlive}" : "no settings")}, may send {api?.MaySend}, with it {string.Join(",", has.Keys)}, carriers " +
            string.Join(" | ", UnityEngine.Object.FindObjectsOfType<BorrowedMouth>().Select(m => m.Report())) + $"; heard {Heard.Count}: {string.Join(", ", Heard.Skip(Mathf.Max(0, Heard.Count - 8)))}";
    }

    /// <summary>A carrier: stands at the mouth of the monster that speaks and sounds like the voice of whoever is imitated.</summary>
    internal sealed class BorrowedMouth : MonoBehaviour
    {
        private AudioSource source;
        private Voices from;
        private int slot;
        private float busyUntil, longest, tuneIn;

        internal Component Stream { get; private set; }

        internal bool Free => Time.time > busyUntil && (!source.isPlaying || Time.time > longest);

        private void Awake()
        {
            ShipSave.Unhide(gameObject);
            source = GetComponent<AudioSource>();
            source.mute = true;
            if (MirageVoices.Api != null)
            {
                Stream = GetComponent(MirageVoices.Api.StreamType);
                if (Stream != null)
                {
                    MirageVoices.Api.SetAudio(Stream, source);
                }
            }
        }

        /// <summary>Host: the line takes a moment to arrive; no other one until it is over.</summary>
        internal void Claim()
        {
            busyUntil = Time.time + 4f;
            longest = Time.time + 30f;
        }

        internal void Bind(Voices mouth, int who)
        {
            from = mouth;
            slot = who;
            tuneIn = 0f;
            source.Stop();
            source.mute = true;
        }

        private void LateUpdate()
        {
            if (from == null)
            {
                source.mute = true;
                return;
            }
            transform.position = from.transform.position;
            if ((tuneIn -= Time.deltaTime) <= 0f)
            {
                tuneIn = 0.2f;
                Tune();
            }
        }

        private void Tune()
        {
            var api = MirageVoices.Api;
            var sor = StartOfRound.Instance;
            if (api == null || sor == null || slot >= sor.allPlayerScripts.Length)
            {
                source.mute = true;
                return;
            }
            var me = sor.localPlayerController;
            bool own = me != null && sor.allPlayerScripts[slot] == me;
            from.Shape(source);
            source.volume = own ? api.OwnVolume : 1f;
            var mixers = SoundManager.Instance.playerVoiceMixers; // their volume in the menu, and their pitch
            if (slot < mixers.Length)
            {
                source.outputAudioMixerGroup = mixers[slot];
            }
            source.mute = !from.MaySpeak || api.Muted || own && !me.isPlayerDead && !api.HearAlive;
        }

        /// <summary>For tests: the loudest of what has arrived of this line.</summary>
        private float Peak()
        {
            var clip = source.clip;
            if (clip == null)
            {
                return 0f;
            }
            var all = new float[clip.samples * clip.channels];
            clip.GetData(all, 0);
            float top = 0f;
            foreach (float x in all)
            {
                top = Mathf.Max(top, Mathf.Abs(x));
            }
            return top;
        }

        internal string Report() => $"{(from != null ? from.Who : "-")} as {slot}{(source.isPlaying ? $" playing {source.time:0.0}/{(source.clip != null ? source.clip.length : 0f):0.0} s peak {Peak():0.00}" : "")}{(source.mute ? " muted" : $" vol {source.volume:0.00}")} at {transform.position:0}";
    }
}
