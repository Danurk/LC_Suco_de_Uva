using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.Items;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The things in the hospital that still work. X-ray: whoever is on the table side when the switch is thrown burns, monster
    /// or not. Mortuary drawers: some hold something worth carrying, one does not like being opened, and they do not always wait
    /// for a hand. The host decides, everybody sees the same.
    /// </summary>
    internal class VpMachines : MonoBehaviour
    {
        private const float Charge = 3f, Beam = 2.6f, Rest = 24f, BeamRadius = 1.55f, Slide = 1.5f;
        private const int BeamHits = 6, BeamDamage = 18, SlamDamage = 35;

        private enum Inside : byte { Nothing, Scrap, Anger }

        private class Drawer
        {
            public Transform at;
            public Vector3 shut, open;
            public float k;
            public bool opened, angry;
            public Inside inside;
            public InteractTrigger trigger;
        }

        private static VpMachines instance;

        private readonly List<Drawer> drawers = new List<Drawer>();
        private VpWard ward;
        private Transform handle, beam;
        private InteractTrigger lever;
        private HDAdditionalLightData glare;
        private Tile mortuary;
        private float firedAt = -100f, hostReady, wait = 30f;
        private int hits;

        public static void RegisterMessages()
        {
            Net.On("VpMachineAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                if (Net.IsHost && instance != null)
                {
                    instance.HostAsk(what);
                }
            });
            Net.On("VpMachine", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out byte inside);
                instance?.Apply(what, (Inside)inside);
            });
        }

        public void Setup(VpWard owner, Transform[] all)
        {
            instance = this;
            ward = owner;
            var sw = all.FirstOrDefault(t => t.name == "WD_XrayLever");
            beam = all.FirstOrDefault(t => t.name == "WD_XrayBeam");
            if (sw != null && beam != null)
            {
                handle = sw.Find("Handle");
                lever = DrillFx.Trigger(sw, "WD_Use", new Vector3(0f, 0.2f, 0f), new Vector3(0.45f, 0.6f, 0.5f), 0.7f, p => Ask(255));
                lever.hoverTip = "Throw the switch : [LMB]";
                lever.disabledHoverTip = "[Cooling down]";
                var go = new GameObject("WD_Glare");
                go.transform.SetParent(beam, false);
                go.transform.localPosition = new Vector3(0f, 2.05f, 0f);
                go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                glare = go.AddHDLight(HDLightTypeAndShape.ConeSpot);
                glare.SetIntensity(26000f, LightUnit.Lumen);
                glare.SetSpotAngle(110f, 40f);
                glare.range = 9f;
                glare.color = new Color(0.72f, 0.86f, 1f);
                glare.lightDimmer = 0f;
                go.SetActive(false);
            }
            var rnd = new System.Random(StartOfRound.Instance.randomMapSeed + 14611);
            foreach (var t in all.Where(t => t.name == "WD_Drawer"))
            {
                int i = drawers.Count;
                var d = new Drawer { at = t, shut = t.localPosition, open = t.localPosition + t.localRotation * Vector3.forward * Slide };
                d.trigger = DrillFx.Trigger(t, "WD_Use", new Vector3(0f, 0f, 0.05f), new Vector3(0.9f, 0.8f, 0.35f), 0.8f, p => Ask((byte)i));
                d.trigger.hoverTip = "Open the drawer : [LMB]";
                d.trigger.interactable = true;
                drawers.Add(d);
                mortuary = t.GetComponentInParent<Tile>();
            }
            var order = Enumerable.Range(0, drawers.Count).OrderBy(_ => rnd.Next()).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                drawers[order[i]].inside = i < 2 ? Inside.Scrap : i == 2 ? Inside.Anger : Inside.Nothing;
            }
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        private static void Ask(byte what) => Net.ToHost("VpMachineAsk", w => w.WriteValueSafe(what));

        // ------------------------------------------------------------------ host

        private void HostAsk(byte what)
        {
            if (what == 255)
            {
                if (beam == null || !ward.Power || Time.time < hostReady)
                {
                    return;
                }
                hostReady = Time.time + Charge + Beam + Rest;
                Tell(what, Inside.Nothing);
            }
            else if (what < drawers.Count && !drawers[what].opened)
            {
                var d = drawers[what];
                Tell(what, d.inside);
                if (d.inside == Inside.Scrap)
                {
                    BackroomsScrap.HostSpawnMoonScrap(new List<Vector3> { InFront(d, 1.95f) }, 1, "Respite mortuary");
                }
            }
        }

        private static void Tell(byte what, Inside inside) => Net.ToAll("VpMachine", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe((byte)inside);
        });

        private static Vector3 InFront(Drawer d, float far)
        {
            var home = d.at.parent.TransformPoint(d.shut);
            home.y = d.at.GetComponentInParent<Tile>().transform.position.y + 0.1f;
            return home + d.at.forward * far;
        }

        private void HostHaunt()
        {
            // somebody stays among the drawers: sooner or later one opens on its own
            if (mortuary == null || !StartOfRound.Instance.allPlayerScripts.Any(p => p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory && mortuary.Bounds.Contains(p.transform.position + Vector3.up)))
            {
                return;
            }
            wait -= Time.deltaTime;
            if (wait > 0f)
            {
                return;
            }
            wait = Random.Range(45f, 100f);
            var closed = drawers.Where(d => !d.opened && d.inside == Inside.Nothing).ToList();
            if (closed.Count > 0)
            {
                Tell((byte)drawers.IndexOf(closed[Random.Range(0, closed.Count)]), Inside.Nothing);
            }
        }

        // ------------------------------------------------------------------ everybody

        private void Apply(byte what, Inside inside)
        {
            if (what == 255)
            {
                firedAt = Time.time;
                hits = 0;
                ward.PlayAt("wd_xcharge", handle.position, 4f, 40f, 0.9f);
                return;
            }
            if (what >= drawers.Count || drawers[what].opened)
            {
                return;
            }
            var d = drawers[what];
            d.opened = true;
            d.angry = inside == Inside.Anger;
            d.trigger.gameObject.SetActive(false);
            ward.PlayAt(d.angry ? "wd_slam" : "wd_drawer", d.at.position, d.angry ? 8f : 3f, d.angry ? 90f : 28f, d.angry ? 1f : 0.8f);
            if (!d.angry)
            {
                return;
            }
            // it was not empty and it was not asleep: heard all over the floor, and the lamps feel it
            ward.Dip(7f);
            RoundManager.Instance.PlayAudibleNoise(d.at.position, 45f, 1f, 0, false, 14611);
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || !p.isInsideFactory)
            {
                return;
            }
            var v = d.at.InverseTransformPoint(p.transform.position + Vector3.up);
            if (Mathf.Abs(v.x) < 0.8f && v.z > -0.3f && v.z < 2.1f)
            {
                p.DamagePlayer(SlamDamage, true, true, CauseOfDeath.Crushing, 0, false, d.at.forward * 6f);
                p.externalForceAutoFade += d.at.forward * 14f + Vector3.up * 3f;
            }
            if (Vector3.Distance(p.transform.position, d.at.position) < 9f)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            }
        }

        private void Update()
        {
            foreach (var d in drawers)
            {
                if (d.opened && d.k < 1f)
                {
                    d.k = Mathf.MoveTowards(d.k, 1f, Time.deltaTime / (d.angry ? 0.16f : 2.1f));
                    d.at.localPosition = Vector3.Lerp(d.shut, d.open, d.angry ? d.k : Mathf.SmoothStep(0f, 1f, d.k));
                }
            }
            if (Net.IsHost && drawers.Count > 0)
            {
                HostHaunt();
            }
            if (glare != null)
            {
                UpdateXray();
            }
        }

        private void UpdateXray()
        {
            float t = Time.time - firedAt;
            bool busy = t < Charge + Beam + Rest;
            lever.interactable = !busy && ward.Power;
            lever.disabledHoverTip = busy ? "[Cooling down]" : "[No power]";
            handle.localRotation = Quaternion.Euler(Mathf.Lerp(-35f, 35f, Mathf.Clamp01(t / 0.25f) * (1f - Mathf.SmoothStep(0f, 1f, (t - Charge - Beam) / 1.2f))), 0f, 0f);
            // swells and fades, never flashes
            float on = Mathf.SmoothStep(0f, 1f, (t - Charge + 0.4f) / 0.7f) * (1f - Mathf.SmoothStep(0f, 1f, (t - Charge - Beam + 0.2f) / 0.6f));
            if (glare.gameObject.activeSelf != on > 0.001f)
            {
                glare.gameObject.SetActive(on > 0.001f);
            }
            glare.lightDimmer = on;
            if (t < Charge || t > Charge + Beam || hits >= BeamHits || t < Charge + hits * Beam / BeamHits)
            {
                return;
            }
            if (hits == 0)
            {
                ward.PlayAt("wd_xfire", beam.position + Vector3.up * 2f, 5f, 55f, 1f);
                RoundManager.Instance.PlayAudibleNoise(beam.position, 30f, 0.9f, 0, false, 14612);
            }
            hits++;
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && p.isInsideFactory && Under(p.transform.position))
            {
                p.DamagePlayer(BeamDamage, true, true, CauseOfDeath.Burning);
            }
            if (!Net.IsHost)
            {
                return;
            }
            foreach (var e in RoundManager.Instance.SpawnedEnemies.ToList())
            {
                if (e != null && !e.isEnemyDead && Under(e.transform.position))
                {
                    if (hits == 1 && e.enemyType.canBeStunned)
                    {
                        e.SetEnemyStunned(true, Beam + 2f);
                    }
                    if (hits % 2 == 0)
                    {
                        e.HitEnemyOnLocalClient(2, Vector3.up);
                    }
                }
            }
        }

        private bool Under(Vector3 at)
        {
            var v = at - beam.position;
            return Mathf.Abs(v.y) < 2.6f && new Vector2(v.x, v.z).magnitude < BeamRadius;
        }

        public string Debug() => $"xray {(beam != null ? $"{Time.time - firedAt:0.0}s ago, {hits} hits, beam at {beam.position}" : "none")}; drawers {string.Join(" ", drawers.Select(d => $"{(d.opened ? "open" : "shut")}/{d.inside}"))} next {wait:0}";
    }
}
