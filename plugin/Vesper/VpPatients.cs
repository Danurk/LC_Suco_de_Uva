using System.Collections.Generic;
using System.Linq;
using BowserMod.Company;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Vesper
{
    /// <summary>
    /// The room the pale one keeps, and whoever it keeps there. From outside the door looks like all the ones that were nailed
    /// up, only that its boards hold on to nothing. Nobody is killed in here: people sit at the foot of a bed with their hands
    /// tied until somebody unties them, until they work themselves loose, or until the ship leaves without them.
    /// The host decides who sits where; the tied player's own machine keeps them in place.
    /// </summary>
    internal class VpPatients : MonoBehaviour
    {
        private class Spot
        {
            public Transform at, ring;
            public TextMeshPro chart;
            public InteractTrigger untie;
            public int who = -1;
            public LineRenderer rope;
            public Transform[] hands;
        }

        private const string Room = "QuietRoom";

        public static VpPatients Instance { get; private set; }

        private readonly List<Spot> spots = new List<Spot>();
        private Transform door;
        private Transform left, right;
        private GameObject solid;
        private float swing = 1f;
        private Material ropeMat;
        private InteractTrigger pull;
        private float open, openTo, struggle, tugLeft, tipLeft;
        private int mySpot = -1;
        private bool found, mapped = true;
        private GameObject[] map;
        private VpWard ward;

        public Tile Tile { get; private set; }

        /// <summary>Just outside and just inside the door, on the floor.</summary>
        public Vector3 Outside { get; private set; }
        public Vector3 Inside { get; private set; }

        /// <summary>Where it stands when it has nothing to do.</summary>
        public Vector3 Home { get; private set; }
        public bool DoorOpen => open > 0.85f;
        public bool DoorWanted => openTo > 0.5f;
        public int Free => spots.FindIndex(s => s.who < 0);
        public int Held => spots.Count(s => s.who >= 0);
        public static bool LocalTied => Instance != null && Instance.mySpot >= 0;

        /// <summary>Host: how much has been heard from in here. At 1 the pale one comes to look.</summary>
        public float Noise { get; set; }

        /// <summary>Is there nobody else alive and free who could come? Then the ropes and the grip are weaker.</summary>
        public static bool NobodyComes(int except)
        {
            var sor = StartOfRound.Instance;
            foreach (var p in sor.allPlayerScripts)
            {
                int id = (int)p.playerClientId;
                if (id != except && p.isPlayerControlled && !p.isPlayerDead && (Instance == null || !Instance.IsHeld(id)))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Host: somebody is working on the ropes at this moment.</summary>
        public bool Tugging => Time.time - lastTug < 5f;
        private float lastTug = -99f;

        public static void RegisterMessages()
        {
            Net.On("VpDoorAsk", (sender, r) => { if (Net.IsHost && Instance != null) Instance.HostDoor(true, found: true); });
            Net.On("VpDoor", (sender, r) =>
            {
                r.ReadValueSafe(out bool on);
                r.ReadValueSafe(out bool byHand);
                Instance?.OnDoor(on, byHand);
            });
            Net.On("VpTie", (sender, r) =>
            {
                r.ReadValueSafe(out byte spot);
                r.ReadValueSafe(out sbyte who);
                Instance?.OnTie(spot, who);
            });
            Net.On("VpUntieAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte spot);
                if (Net.IsHost && Instance != null && spot < Instance.spots.Count && Instance.spots[spot].who >= 0)
                {
                    int who = Instance.spots[spot].who;
                    Instance.HostTie(spot, -1);
                    VpPale.Instance?.HostFreed(who);
                }
            });
            Net.On("VpTugAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte spot);
                r.ReadValueSafe(out float k);
                Net.ToAll("VpTug", w =>
                {
                    w.WriteValueSafe(spot);
                    w.WriteValueSafe(k);
                });
            });
            Net.On("VpTug", (sender, r) =>
            {
                r.ReadValueSafe(out byte spot);
                r.ReadValueSafe(out float k);
                Instance?.OnTug(spot, k);
            });
        }

        /// <summary>
        /// Rooms stand, nothing counted yet. The generator throws the nailed-up set of every doorway in use away, so a copy of
        /// this one is kept. It also stops the monsters' paths, which are laid later: none of them leads in here.
        /// </summary>
        public static void KeepDoor(Dungeon d)
        {
            kept = null;
            var way = Way(d);
            var set = way?.ConnectedDoorway != null ? Boards(way.ConnectedDoorway) : null;
            if (set == null)
            {
                Plugin.Log.LogWarning($"Respite: no door for the quiet room ({(way == null ? "no room" : "no boards")}).");
                return;
            }
            var tile = way.ConnectedDoorway.Tile;
            var from = tile.Prefab.transform;
            kept = Instantiate(set, tile.transform).transform;
            kept.name = "VpQuietDoor";
            kept.SetPositionAndRotation(tile.transform.TransformPoint(from.InverseTransformPoint(set.transform.position)),
                tile.transform.rotation * (Quaternion.Inverse(from.rotation) * set.transform.rotation));
            kept.gameObject.SetActive(true);
        }

        /// <summary>The same doorway in the room's prefab, which still has its boards.</summary>
        private static GameObject Boards(Doorway door)
        {
            if (door.Tile.Prefab == null)
            {
                return null;
            }
            int i = System.Array.IndexOf(door.Tile.GetComponentsInChildren<Doorway>(), door);
            var all = door.Tile.Prefab.GetComponentsInChildren<Doorway>();
            return i >= 0 && i < all.Length ? all[i].BlockerSceneObjects.FirstOrDefault(b => b != null) : null;
        }

        private static Transform kept;

        private static Doorway Way(Dungeon d) => d.AllTiles.FirstOrDefault(t => t.name.StartsWith(Room))?.UsedDoorways.FirstOrDefault();

        public static bool IsRoom(Tile t) => t != null && t.name.StartsWith(Room);

        public bool Setup(VpWard owner, Dungeon d)
        {
            var way = Way(d);
            door = way != null ? kept : null;
            if (door == null)
            {
                Plugin.Log.LogWarning("Respite: no quiet room today.");
                return false;
            }
            Instance = this;
            ward = owner;
            Tile = way.Tile;
            // the doorway looks out of its room; the closed set belongs to the room outside
            var outside = way.ConnectedDoorway.transform;
            Outside = Floor(outside.position - outside.forward * 1.6f);
            Inside = Floor(way.transform.position - way.transform.forward * 1.5f);
            Leaves(way.ConnectedDoorway);
            var here = Tile.GetComponentsInChildren<Transform>(true);
            Home = here.First(t => t.name == "WD_Quiet").position;
            ropeMat = Tile.GetComponentsInChildren<MeshRenderer>(true).SelectMany(m => m.sharedMaterials).FirstOrDefault(m => m != null && m.name.StartsWith("Rope"));
            for (int i = 0; ; i++)
            {
                var at = here.FirstOrDefault(t => t.name == "WD_Tie" + i);
                if (at == null)
                {
                    break;
                }
                var s = new Spot { at = at, ring = at.Find("WD_Ring") };
                byte n = (byte)i;
                s.untie = DrillFx.Trigger(at, "WD_Untie", new Vector3(0f, 1.0f, 0f), new Vector3(1.3f, 1.9f, 1.3f), 4f, p => AskUntie(n));
                s.untie.hoverTip = "Untie : [LMB]";
                s.untie.gameObject.SetActive(false);
                var line = new GameObject("WD_RopeLine");
                line.transform.SetParent(at, false);
                s.rope = line.AddComponent<LineRenderer>();
                s.rope.sharedMaterial = ropeMat;
                s.rope.widthMultiplier = 0.03f;
                s.rope.numCornerVertices = 2;
                s.rope.textureMode = LineTextureMode.Tile;
                s.rope.useWorldSpace = true;
                s.rope.generateLightingData = true;
                s.rope.enabled = false;
                var chart = here.FirstOrDefault(t => t.name == "WD_Chart" + i);
                if (chart != null)
                {
                    var go = new GameObject("Text");
                    go.transform.SetParent(chart, false);
                    // text is read from behind its own forward
                    go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    s.chart = go.AddComponent<TextMeshPro>();
                    s.chart.font = HUDManager.Instance.controlTipLines[0].font;
                    s.chart.fontSize = 0.74f;
                    s.chart.color = new Color(0.03f, 0.02f, 0.02f);
                    s.chart.alignment = TextAlignmentOptions.Top;
                    s.chart.rectTransform.sizeDelta = new Vector2(0.62f, 0.78f);
                    s.chart.enableWordWrapping = true;
                }
                spots.Add(s);
                Write(s);
            }
            // a hand's breadth out of the leaf on both sides, so that it can be pulled from outside and pushed from inside
            float near = -0.3f, far = 0.3f;
            foreach (var c in door.GetComponentsInChildren<Collider>().Where(c => c.gameObject.layer == 8))
            {
                float mid = outside.InverseTransformPoint(c.bounds.center).z, half = Mathf.Abs(Vector3.Dot(c.bounds.extents, new Vector3(Mathf.Abs(outside.forward.x), 0f, Mathf.Abs(outside.forward.z))));
                near = Mathf.Min(near, mid - half - 0.1f);
                far = Mathf.Max(far, mid + half + 0.1f);
            }
            pull = DrillFx.Trigger(door, "WD_Pull", Vector3.zero, new Vector3(2.4f, 2.6f, far - near), 3f, p => Net.ToHost("VpDoorAsk", w => { }));
            pull.transform.SetPositionAndRotation(outside.position + outside.forward * (near + far) / 2f + Vector3.up * 1.4f, outside.rotation);
            pull.hoverTip = "Force the door : [LMB]";
            pull.interactable = true;
            map = Tile.GetComponentsInChildren<Renderer>(true).Where(m => m.gameObject.layer == 14).Select(m => m.gameObject).ToArray();
            Plugin.Log.LogInfo($"Respite: quiet room behind a door of {way.ConnectedDoorway.Tile.name.Replace("(Clone)", "")} at {Outside:0.0}, {spots.Count} beds, rope {(ropeMat != null ? "ok" : "MISSING")}, {map.Length} pieces on the monitor.");
            return spots.Count > 0;
        }

        /// <summary>
        /// The boards and the plain leaves behind them are one piece. At this door the room has a pair that opens, with the boards
        /// sawn through in the middle: it takes their place.
        /// </summary>
        private void Leaves(Doorway outside)
        {
            var pair = outside.Tile.GetComponentsInChildren<Transform>(true).Where(t => t.name == "WD_Nailed").OrderBy(t => (t.position - outside.transform.position).sqrMagnitude).First();
            pair.gameObject.SetActive(true);
            left = pair.Find("WD_HingeL");
            right = pair.Find("WD_HingeR");
            foreach (var m in door.GetComponentsInChildren<MeshRenderer>(true))
            {
                m.gameObject.SetActive(false);
            }
            solid = door.GetComponentsInChildren<Collider>(true).First(c => c.gameObject.layer == 8).gameObject;
        }

        private static Vector3 Floor(Vector3 p) => Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out var hit, 4f, 1 << 8, QueryTriggerInteraction.Ignore) ? hit.point : p;

        private static void Write(Spot s)
        {
            if (s.chart == null)
            {
                return;
            }
            var all = StartOfRound.Instance.allPlayerScripts;
            s.chart.text = s.who >= 0 && s.who < all.Length
                ? $"PATIENT\n<b>{all[s.who].playerUsername}</b>\n\n<size=70%>DIAGNOSIS\nUNWELL\n\nTREATMENT\nREST\n\nMAY LEAVE\nWHEN BETTER</size>"
                : "PATIENT\n\n\n<size=70%>BED IS READY</size>";
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                if (mySpot >= 0)
                {
                    Release(PlayerWarp.Local);
                }
            }
        }

        // ------------------------------------------------------------------ the door

        public void HostDoor(bool on, bool found = false)
        {
            if (found || on != DoorWanted)
            {
                Net.ToAll("VpDoor", w =>
                {
                    w.WriteValueSafe(on);
                    w.WriteValueSafe(found);
                });
            }
        }

        private void OnDoor(bool on, bool byHand)
        {
            if (on && byHand && !found)
            {
                found = true;
                Noise += 0.4f;
                // it gives once; from then on it is a door like any other
                pull.timeToHold = 0.7f;
                pull.hoverTip = "Open the door : [LMB]";
                ward.PlayAt("wd_slam", Outside + Vector3.up * 1.5f, 4f, 40f, 0.7f, 1.15f);
            }
            if ((openTo > 0.5f) != on)
            {
                ward.PlayAt("wd_swing", Outside + Vector3.up * 1.5f, 3f, 28f, 0.75f, on ? 0.82f : 0.74f);
            }
            // broken open at a stroke; it takes its time
            swing = byHand ? 0.5f : 1.5f;
            openTo = on ? 1f : 0f;
        }

        // ------------------------------------------------------------------ tying and untying

        public void HostTie(int spot, int who)
        {
            Net.ToAll("VpTie", w =>
            {
                w.WriteValueSafe((byte)spot);
                w.WriteValueSafe((sbyte)who);
            });
        }

        public Vector3 SpotAt(int i) => spots[i].at.position;
        public Quaternion SpotTurn(int i) => spots[i].at.rotation;
        public int Who(int i) => spots[i].who;
        public bool IsHeld(int player) => spots.Any(s => s.who == player);
        public int Count => spots.Count;

        private static void AskUntie(byte spot) => Net.ToHost("VpUntieAsk", w => w.WriteValueSafe(spot));

        private void OnTie(int i, int who)
        {
            if (i >= spots.Count)
            {
                return;
            }
            var s = spots[i];
            var local = PlayerWarp.Local;
            int me = local != null ? (int)local.playerClientId : -2;
            if (s.who == me && who != me && mySpot == i)
            {
                Release(local);
                World.Hints.Tip("The ropes come loose", "Get out before it checks on you.");
            }
            if (s.who >= 0 && who < 0)
            {
                ward.PlayAt("pale_rope", s.at.position + Vector3.up, 2f, 16f, 0.5f, 1.2f);
            }
            s.who = who;
            s.hands = who >= 0 ? Hands(StartOfRound.Instance.allPlayerScripts[who]) : null;
            s.rope.enabled = who >= 0;
            Write(s);
            if (who == me && local != null && !local.isPlayerDead && (local.transform.position - s.at.position).sqrMagnitude > 64f)
            {
                // gone by the time the knot was made
                AskUntie((byte)i);
            }
            else if (who == me && local != null && !local.isPlayerDead)
            {
                mySpot = i;
                struggle = 0f;
                tipLeft = 7f;
                local.inSpecialInteractAnimation = true;
                local.Crouch(true);
                local.transform.rotation = s.at.rotation;
                Pin(local);
            }
            s.untie.gameObject.SetActive(who >= 0 && who != me);
            s.untie.interactable = true;
        }

        private static Transform[] Hands(PlayerControllerB p)
        {
            // one's own hands are the pair in front of the camera
            var from = p == PlayerWarp.Local && p.playerModelArmsMetarig != null ? p.playerModelArmsMetarig : p.transform;
            var all = from.GetComponentsInChildren<Transform>(true);
            return new[] { "hand.R", "hand.L" }.Select(n => all.FirstOrDefault(t => t.name == n)).ToArray();
        }

        private void Release(PlayerControllerB p)
        {
            mySpot = -1;
            if (p != null)
            {
                p.inSpecialInteractAnimation = false;
                p.fallValue = p.fallValueUncapped = 0f;
                if (!p.isPlayerDead)
                {
                    p.Crouch(false);
                }
            }
        }

        private void Pin(PlayerControllerB p)
        {
            var s = spots[mySpot];
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = s.at.position + Vector3.up * 0.05f;
            p.thisController.enabled = cc;
            p.fallValue = p.fallValueUncapped = 0f;
        }

        private void OnTug(int i, float k)
        {
            if (i >= spots.Count)
            {
                return;
            }
            ward.PlayAt("pale_rope", spots[i].at.position + Vector3.up * 0.8f, 2f, 20f, 0.45f, Random.Range(0.95f, 1.1f));
            // with nobody left to help, it is in no hurry to look again
            Noise += Random.Range(0.05f, 0.15f) * (NobodyComes(spots[i].who) ? 0.3f : 1f);
            lastTug = Time.time;
        }

        /// <summary>Host: it has come to look and pulls the ropes tight again.</summary>
        public void HostTighten()
        {
            Noise = 0f;
            for (int i = 0; i < spots.Count; i++)
            {
                if (spots[i].who >= 0)
                {
                    HostTie(i, spots[i].who);
                }
            }
        }

        private void Struggle(PlayerControllerB p)
        {
            float need = NobodyComes((int)p.playerClientId) ? ModConfig.PaleOneStruggleAlone.Value : ModConfig.PaleOneStruggle.Value;
            tipLeft -= Time.deltaTime;
            if (need <= 0f)
            {
                return;
            }
            var key = IngamePlayerSettings.Instance.playerInput.actions.FindAction("Interact");
            bool works = key != null && key.IsPressed() && !p.isTypingChat && !p.quickMenuManager.isMenuOpen;
            if (tipLeft < 6f)
            {
                World.Hints.Key("Work the knots loose : [Hold E]");
            }
            if (!works)
            {
                tugLeft = Mathf.Min(tugLeft, 0.6f);
                return;
            }
            struggle += Time.deltaTime / need;
            tugLeft -= Time.deltaTime;
            if (tugLeft <= 0f)
            {
                tugLeft = 4.5f;
                byte spot = (byte)mySpot;
                float k = struggle;
                Net.ToHost("VpTugAsk", w =>
                {
                    w.WriteValueSafe(spot);
                    w.WriteValueSafe(k);
                });
            }
            if (struggle >= 1f)
            {
                struggle = 0f;
                AskUntie((byte)mySpot);
            }
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            if (door == null || StartOfRound.Instance == null)
            {
                return;
            }
            if (open != openTo)
            {
                open = Mathf.MoveTowards(open, openTo, Time.deltaTime / swing);
                // into its room, one leaf a little ahead of the other
                left.localRotation = Quaternion.Euler(0f, Mathf.SmoothStep(0f, 86f, open * 1.12f), 0f);
                right.localRotation = Quaternion.Euler(0f, -Mathf.SmoothStep(0f, 86f, open * 1.12f - 0.12f), 0f);
                solid.SetActive(open < 0.35f);
                pull.gameObject.SetActive(open < 0.05f);
            }
            // the ship's monitor does not know this room until somebody has forced the door or is kept in here
            bool known = found || Held > 0;
            if (known != mapped)
            {
                mapped = known;
                foreach (var m in map)
                {
                    if (m != null)
                    {
                        // the object, not the renderer: the game turns renderers of near rooms on again
                        m.SetActive(known);
                    }
                }
            }
            var local = PlayerWarp.Local;
            if (mySpot >= 0 && local != null)
            {
                var s = spots[mySpot];
                if (local.isPlayerDead)
                {
                    byte n = (byte)mySpot;
                    Release(local);
                    AskUntie(n);
                }
                else if ((local.transform.position - s.at.position).sqrMagnitude > 16f)
                {
                    // the ship's teleporter is stronger than a rope
                    byte n = (byte)mySpot;
                    Release(local);
                    AskUntie(n);
                }
                else
                {
                    local.inSpecialInteractAnimation = true;
                    Pin(local);
                    Struggle(local);
                }
            }
            foreach (var s in spots)
            {
                if (s.who >= 0)
                {
                    Rope(s);
                    if (Net.IsHost)
                    {
                        var p = StartOfRound.Instance.allPlayerScripts[s.who];
                        if (p.isPlayerDead || !p.isPlayerControlled)
                        {
                            HostTie(spots.IndexOf(s), -1);
                        }
                    }
                }
            }
        }

        private static readonly Vector3[] line = new Vector3[26];

        /// <summary>Two turns round one wrist, over to the other, two turns, and down to the rail of the bed.</summary>
        private static void Rope(Spot s)
        {
            Vector3 a, b;
            if (s.hands != null && s.hands[0] != null && s.hands[1] != null)
            {
                a = s.hands[0].position;
                b = s.hands[1].position;
            }
            else
            {
                var p = s.at.position + Vector3.up * 0.9f + s.at.forward * 0.35f;
                a = p + s.at.right * 0.1f;
                b = p - s.at.right * 0.1f;
            }
            var across = (b - a).sqrMagnitude > 1e-4f ? (b - a).normalized : s.at.right;
            var u = Vector3.Cross(across, Vector3.up).normalized;
            if (u.sqrMagnitude < 0.5f)
            {
                u = s.at.forward;
            }
            var v = Vector3.Cross(across, u);
            for (int i = 0; i < 9; i++)
            {
                float t = i / 8f * Mathf.PI * 4f;
                var o = (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * 0.075f;
                line[i] = a + o + across * (i * 0.006f);
                line[9 + i] = b + o - across * (0.05f - i * 0.006f);
            }
            for (int i = 0; i < 8; i++)
            {
                float t = i / 7f;
                line[18 + i] = Vector3.Lerp(b, s.ring.position, t) + Vector3.down * (0.22f * Mathf.Sin(t * Mathf.PI));
            }
            s.rope.positionCount = line.Length;
            s.rope.SetPositions(line);
        }
    }
}
