using System.Collections.Generic;
using System.Linq;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Sump
{
    /// <summary>
    /// The ducts are always a choice, never the only way: shorter, and something lies half way. After a while in there, something hits the
    /// metal, a long way back where one came in. Then again, less far away. It never does anything else, but the whole place hears it.
    /// The host decides when and where, everybody hears the same blow.
    /// </summary>
    internal class SuDucts : MonoBehaviour
    {
        private const byte Blow = 1, Drag = 2, Breath = 3;
        private const float Before = 5f, FirstGap = 3.4f, LastGap = 1.5f, Rest = 75f;
        private const int Far = 6;

        private static SuDucts instance;

        private class Guest
        {
            public readonly List<int> way = new List<int>();
            public float inside, next;
            public int blows;
            public bool chosen;
        }

        private SuPipes owner;
        private readonly List<Transform> cells = new List<Transform>();
        private readonly Dictionary<PlayerControllerB, Guest> guests = new Dictionary<PlayerControllerB, Guest>();
        private float check, quiet;

        public static void RegisterMessages() => Net.On("SuBang", (sender, r) =>
        {
            r.ReadValueSafe(out byte kind);
            r.ReadValueSafe(out Vector3 at);
            r.ReadValueSafe(out float strength);
            instance?.Hear(kind, at, strength);
        });

        public void Setup(SuPipes pipes, Transform[] all)
        {
            instance = this;
            owner = pipes;
            cells.AddRange(all.Where(t => t.name == "CR_Crawl"));
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        private int CellOf(Vector3 at)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                // the cells are square: a quarter turn of the room changes nothing
                var v = at + Vector3.up * 0.5f - cells[i].position;
                if (Mathf.Abs(v.x) < 0.85f && Mathf.Abs(v.z) < 0.85f && Mathf.Abs(v.y) < 1f)
                {
                    return i;
                }
            }
            return -1;
        }

        private void Update()
        {
            if (!Net.IsHost || cells.Count == 0)
            {
                return;
            }
            check -= Time.deltaTime;
            quiet -= Time.deltaTime;
            if (check > 0f)
            {
                return;
            }
            check = 0.2f;
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                int cell = p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory ? CellOf(p.transform.position) : -1;
                if (cell < 0)
                {
                    guests.Remove(p);
                    continue;
                }
                if (!guests.TryGetValue(p, out var g))
                {
                    guests[p] = g = new Guest { chosen = ModConfig.SumpDuctNoises.Value && quiet <= 0f && Random.value < 0.8f };
                }
                g.inside += 0.2f;
                int seen = g.way.IndexOf(cell);
                if (seen >= 0)
                {
                    // turned round: what lies ahead is no longer behind
                    g.way.RemoveRange(seen + 1, g.way.Count - seen - 1);
                }
                else
                {
                    g.way.Add(cell);
                }
                if (g.chosen && g.inside > Before && Time.time > g.next)
                {
                    Knock(p, g);
                }
            }
        }

        private void Knock(PlayerControllerB p, Guest g)
        {
            int behind = Far - g.blows;
            g.next = Time.time + Mathf.Lerp(FirstGap, LastGap, g.blows / (float)Far) + Random.Range(-0.25f, 0.35f);
            g.blows++;
            if (behind <= 1)
            {
                // right behind, once, and then nothing more
                g.chosen = false;
                quiet = Rest;
                Send(Breath, At(g, 1), 1f);
                return;
            }
            Send(behind == 4 || behind == 2 ? Drag : Blow, At(g, behind), 1f - (behind - 2) * 0.13f);
        }

        /// <summary>So many cells back on the way this player came; before the mouth it is still outside.</summary>
        private Vector3 At(Guest g, int back)
        {
            int i = g.way.Count - 1 - back;
            if (i >= 0)
            {
                return cells[g.way[i]].position;
            }
            var first = cells[g.way[0]].position;
            var into = g.way.Count > 1 ? (cells[g.way[1]].position - first).normalized : Vector3.zero;
            return first + into * (i * 1.7f);
        }

        private static void Send(byte kind, Vector3 at, float strength) => Net.ToAll("SuBang", w =>
        {
            w.WriteValueSafe(kind);
            w.WriteValueSafe(at);
            w.WriteValueSafe(strength);
        });

        private void Hear(byte kind, Vector3 at, float strength)
        {
            if (kind == Breath)
            {
                owner.PlayAt("su_breath", at, 1.2f, 9f, 0.8f);
                owner.Dim(at, 4f);
                return;
            }
            owner.PlayAt(kind == Drag ? "su_scrape" + Random.Range(1, 3) : "su_bang" + Random.Range(1, 5), at, 2.5f, 34f, kind == Drag ? 0.7f * strength : strength, Random.Range(0.92f, 1.06f));
            if (kind == Blow)
            {
                RoundManager.Instance.PlayAudibleNoise(at, 16f, 0.5f, 0, false, 14643);
                var p = World.PlayerWarp.Local;
                if (p != null && !p.isPlayerDead && CellOf(p.transform.position) >= 0 && (p.transform.position - at).sqrMagnitude < 8f * 8f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
        }

        public string Debug() => $"ducts {cells.Count} cells{(cells.Count > 0 ? $" first {cells[0].position}" : "")}, inside {string.Join(" ", guests.Select(g => $"{g.Key.playerClientId}:{g.Value.inside:0}s/{g.Value.way.Count}/{g.Value.blows}"))}, quiet {Mathf.Max(0f, quiet):0}";
    }
}
