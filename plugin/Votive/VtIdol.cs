using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Company;
using BowserMod.World;
using DunGen;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Votive
{
    /// <summary>
    /// The idol takes what is laid on its altar, as the paintings show it. What it likes, it keeps, and it pays: a stone sinks away and a way out
    /// to the gatehouse near the ship opens, and The Ancient goes back to sleep for the rest of the day. What it does not like shuts the doors,
    /// and sand comes out of the ceiling. Out of that lead a second gift that it likes, or somebody outside who lifts one of the stones.
    /// The host draws the verdict, everybody runs the same clockwork.
    /// </summary>
    internal class VtIdol : MonoBehaviour
    {
        private const byte Take = 1, Like = 2, Hate = 3, Free = 4;
        private const float TakeTime = 4.2f, DropTime = 1.1f, LiftTime = 5f, Drain = 14f, GateTime = 6f, Full = 6.6f, Wide = 12f, Deep = 26f, Slab = 4.5f;

        private static VtIdol instance;

        /// <summary>Test: the next verdicts, 1 likes it, 0 does not.</summary>
        public static readonly Queue<int> Next = new Queue<int>();

        private class Stone
        {
            public Transform body;
            public Vector3 shut, side;
            public InteractTrigger lift;
        }

        private VtCrypt crypt;
        private Transform room, altar, gate, sand;
        private readonly List<Transform> pours = new List<Transform>();
        private readonly List<Stone> stones = new List<Stone>();
        private InteractTrigger leave;
        private readonly Collider[] near = new Collider[24];
        private GrabbableObject resting;
        private float restSince, lookIn;
        private HDAdditionalLightData glow;
        private Light lamp;
        private AudioSource hiss;
        private Transform gift, blind;
        private Vector3 giftFrom;
        private float takeAt = -100f, hateAt = -100f, freeAt = -100f, likeAt = -100f, judgeAt, levelThen, choke, giftSize;
        private bool judging, liked, shut, landed;
        private int judged, slow;

        public static void RegisterMessages()
        {
            Net.On("VtIdolAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out int item);
                r.ReadValueSafe(out int value);
                if (Net.IsHost && instance != null)
                {
                    instance.HostAsk(what, item, value);
                }
            });
            Net.On("VtIdol", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out int item);
                r.ReadValueSafe(out Vector3 from);
                if (sender == NetworkManager.ServerClientId)
                {
                    instance?.Apply(what, item, from);
                }
            });
        }

        public static void Setup(VtCrypt owner, Dungeon d, Transform[] all)
        {
            var altar = all.FirstOrDefault(t => t.name == "CR_IdolAltar");
            if (altar == null || !ModConfig.VotiveIdol.Value)
            {
                return;
            }
            var me = owner.gameObject.AddComponent<VtIdol>();
            instance = me;
            me.crypt = owner;
            me.altar = altar;
            me.room = altar.GetComponentInParent<Tile>().transform;
            me.Build(d);
        }

        private void Build(Dungeon d)
        {
            var parts = room.GetComponentsInChildren<Transform>(true);
            gate = parts.First(t => t.name == "CR_IdolGate");
            sand = parts.First(t => t.name == "CR_IdolSand");
            pours.AddRange(parts.Where(t => t.name.StartsWith("CR_IdolPour")));
            sand.gameObject.SetActive(false);
            foreach (var p in pours)
            {
                p.gameObject.SetActive(false);
            }
            var model = parts.First(t => t.name == "CR_IdolSlab");
            foreach (var door in room.GetComponent<Tile>().UsedDoorways)
            {
                var s = new Stone { side = door.transform.forward };
                s.shut = door.transform.position - s.side * 0.5f;
                s.body = Instantiate(model.gameObject, room).transform;
                s.body.name = "CR_IdolStone";
                s.body.SetPositionAndRotation(s.shut + Vector3.up * Slab, Quaternion.LookRotation(s.side));
                var block = s.body.gameObject.AddComponent<NavMeshObstacle>();
                block.shape = NavMeshObstacleShape.Box;
                block.size = new Vector3(3.6f, 4f, 0.9f);
                block.center = new Vector3(0f, 2f, 0f);
                block.carving = true;
                s.lift = DrillFx.Trigger(s.body, "CR_Lift", new Vector3(0f, 1.5f, 0.55f), new Vector3(3f, 2.4f, 0.5f), 3f, p => Ask(Free, 0, 0));
                s.lift.hoverTip = "Lift the stone : [LMB]";
                s.body.gameObject.SetActive(false);
                stones.Add(s);
            }
            var way = parts.First(t => t.name == "CR_IdolExit");
            leave = DrillFx.Trigger(way, "CR_Leave", new Vector3(0f, 1.7f, 0.2f), new Vector3(2.4f, 3.2f, 0.8f), 0.8f, p => Leave());
            leave.hoverTip = "Go out : [LMB]";
            leave.gameObject.SetActive(false);
            glow = way.GetComponentInChildren<HDAdditionalLightData>(true);
            lamp = way.GetComponentInChildren<Light>(true);
            lamp.enabled = false;
            hiss = ModAudio.AddSource(new GameObject("Cr.Hiss"), 6f, 40f);
            hiss.transform.SetParent(room, false);
            hiss.transform.localPosition = new Vector3(0f, 6f, 13f);
            hiss.clip = crypt.Clip("cr_sand");
            hiss.loop = true;
            hiss.volume = 0f;
            Plugin.Log.LogInfo($"Votive interior: the idol waits for a gift, {stones.Count} ways into its room.");
        }

        private void OnDestroy()
        {
            Slow(0);
            if (instance == this)
            {
                instance = null;
            }
        }

        // ------------------------------------------------------------------ the player at the altar

        private static void Ask(byte what, int item, int value) => Net.ToHost("VtIdolAsk", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(item);
            w.WriteValueSafe(value);
        });

        private void Leave()
        {
            var at = GameObject.Find("VT_IdolOut") ?? GameObject.Find("VT_GateFront");
            if (at == null)
            {
                return;
            }
            Slow(0);
            crypt.PlayAt("cr_shut", PlayerWarp.Local.transform.position, 3f, 20f, 0.5f);
            PlayerWarp.WarpLocal(at.transform.position + Vector3.up * 0.15f, at.transform.eulerAngles.y, false, false);
        }

        // ------------------------------------------------------------------ host

        /// <summary>Junk and tools anger it, a good piece hardly ever does.</summary>
        private static float Taste(int value) => value <= 0 ? 0.03f : Mathf.Clamp01((0.08f + 0.87f * Mathf.Clamp01((value - 12f) / 85f)) * ModConfig.VotiveIdolMercy.Value);

        private void HostAsk(byte what, int item, int value)
        {
            if (what == Take && !judging && !liked)
            {
                Judge(item, value, Road[0]);
            }
            else if (what == Free && shut && freeAt < hateAt)
            {
                Tell(Free, 0);
            }
        }

        private static void Tell(byte what, int item, Vector3 from = default) => Net.ToAll("VtIdol", w =>
        {
            w.WriteValueSafe(what);
            w.WriteValueSafe(item);
            w.WriteValueSafe(from);
        });

        private void Judge(int item, int value, Vector3 from)
        {
            judging = true;
            judged = value;
            judgeAt = Time.time + TakeTime;
            Tell(Take, item, from);
        }

        private bool Buried => shut && Level(Time.time - hateAt) > 1.9f;

        /// <summary>The place on the altar somebody looks at, if they stand close enough to lay something there.</summary>
        public static bool Aimed(PlayerControllerB who, out Vector3 at)
        {
            at = Vector3.zero;
            var i = instance;
            if (i == null || i.altar == null || !who.isInsideFactory)
            {
                return false;
            }
            var eye = i.altar.InverseTransformPoint(who.gameplayCamera.transform.position);
            var ahead = i.altar.InverseTransformDirection(who.gameplayCamera.transform.forward);
            if (eye.y < 0.3f || ahead.y > -0.05f)
            {
                return false;
            }
            var on = eye + ahead * (eye.y / -ahead.y);
            if ((on - eye).magnitude > 3.6f || Mathf.Abs(on.x) > 2.5f || Mathf.Abs(on.z) > 1.8f)
            {
                return false;
            }
            on = new Vector3(Mathf.Clamp(on.x, -1.7f, 1.7f), 0f, Mathf.Clamp(on.z, -0.7f, 0.7f));
            if (!Physics.Raycast(i.altar.TransformPoint(on + Vector3.up * 0.7f), Vector3.down, out var top, 1f, 268437761, QueryTriggerInteraction.Ignore) || Mathf.Abs(top.point.y - i.altar.position.y) > 0.35f)
            {
                return false;
            }
            at = top.point;
            return true;
        }

        /// <summary>What lies on the altar. Loot of the day may lie there too: for the idol only what somebody has carried counts.</summary>
        private GrabbableObject OnAltar()
        {
            int n = Physics.OverlapBoxNonAlloc(altar.position + Vector3.up * 0.45f, new Vector3(2.4f, 0.55f, 1.25f), near, room.rotation, 1 << 6, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var g = near[i].GetComponentInParent<GrabbableObject>();
                if (g != null && !g.isHeld && !g.heldByPlayerOnServer && !g.isHeldByEnemy && !g.deactivated && g.grabbable && g.hasBeenHeld && g.hasHitGround && !(g is RagdollGrabbableObject))
                {
                    return g;
                }
            }
            return null;
        }

        /// <summary>Whatever is put down on the altar is a gift. There is a moment to think better of it.</summary>
        private void HostAltar()
        {
            var g = OnAltar();
            if (g != resting)
            {
                resting = g;
                restSince = Time.time;
            }
            if (g == null || Time.time - restSince < 1f || judging || liked || Buried || shut && freeAt > hateAt || !g.NetworkObject.IsSpawned)
            {
                return;
            }
            resting = null;
            Plugin.Log.LogInfo($"Votive interior: {g.itemProperties.itemName} was laid on the altar.");
            Judge(StartOfRound.Instance.allItemsList.itemsList.IndexOf(Midas.MidasGold.Sheet(g)), g.itemProperties.isScrap ? g.scrapValue : 0, room.InverseTransformPoint(g.transform.position) - Vector3.up * g.itemProperties.verticalOffset);
            g.NetworkObject.Despawn();
        }

        private void HostWatch()
        {
            if (judging && Time.time > judgeAt)
            {
                judging = false;
                float taste = Taste(judged);
                bool yes = Next.Count > 0 ? Next.Dequeue() == 1 : Random.value < taste;
                Plugin.Log.LogInfo($"Votive interior: a gift worth {judged} for the idol ({taste:P0}): {(yes ? "it likes it" : "it does not like it")}.");
                Tell(yes ? Like : Hate, 0);
            }
            if (shut && freeAt < hateAt && Time.time - hateAt > 105f)
            {
                // whoever was in there is dead: the room opens again
                Tell(Free, 0);
            }
        }

        // ------------------------------------------------------------------ everybody

        private Vector3 Mouth => room.TransformPoint(new Vector3(0f, 6f, 25f));

        private void Apply(byte what, int item, Vector3 from)
        {
            switch (what)
            {
                case Take:
                    takeAt = Time.time;
                    giftFrom = from;
                    Lay(item);
                    crypt.PlayAt("cr_moan1", Mouth, 8f, 50f, 0.7f, 0.85f);
                    break;
                case Like:
                    liked = true;
                    likeAt = Time.time;
                    crypt.PlayAt("cr_moan2", Mouth, 10f, 60f, 1f, 1.1f);
                    crypt.PlayAt("cr_open", gate.position + Vector3.up, 6f, 45f, 1f, 0.8f);
                    VtWalker.Calm();
                    if (shut && freeAt < hateAt)
                    {
                        Loosen();
                    }
                    Say("It is pleased", "A door opens by the way in. Outside, The Ancient goes back to sleep.", false);
                    break;
                case Hate:
                    crypt.PlayAt("cr_moan1", Mouth, 14f, 90f, 1f, 0.6f);
                    if (!shut)
                    {
                        shut = true;
                        landed = false;
                        hateAt = Time.time;
                        foreach (var s in stones)
                        {
                            s.body.gameObject.SetActive(true);
                        }
                        Say("It does not like this", "Lay something better on the altar before it is buried, or have someone lift a stone from outside.", true);
                    }
                    break;
                case Free:
                    if (shut && freeAt < hateAt)
                    {
                        Loosen();
                    }
                    break;
            }
        }

        private void Loosen()
        {
            levelThen = Level(Time.time - hateAt);
            freeAt = Time.time;
            foreach (var s in stones)
            {
                crypt.PlayAt("cr_open", s.shut + Vector3.up, 5f, 40f, 0.9f, 0.9f);
            }
        }

        private void Say(string title, string text, bool warning)
        {
            if (InRoom(PlayerWarp.Local, out _))
            {
                World.Hints.Tip(title, text, warning);
            }
        }

        private bool InRoom(PlayerControllerB p, out Vector3 at)
        {
            at = Vector3.zero;
            if (p == null || p.isPlayerDead || !p.isInsideFactory)
            {
                return false;
            }
            at = room.InverseTransformPoint(p.transform.position);
            return Mathf.Abs(at.x) < Wide + 0.4f && at.z > -0.4f && at.z < Deep + 0.4f && at.y > -1.5f && at.y < 14f;
        }

        /// <summary>How high the sand stands: slowly past the altar, then faster.</summary>
        private static float Level(float t)
        {
            t -= DropTime + 1.5f;
            return t < 0f ? -0.6f : Mathf.Min(Full, t < 42f ? -0.05f + t * 0.052f : 2.13f + (t - 42f) * 0.1f);
        }

        /// <summary>A likeness of the thing on the altar, only to look at.</summary>
        private void Lay(int item)
        {
            if (gift != null)
            {
                Destroy(gift.gameObject);
                gift = null;
            }
            var list = StartOfRound.Instance.allItemsList.itemsList;
            if (item < 0 || item >= list.Count || list[item]?.spawnPrefab == null)
            {
                return;
            }
            var from = list[item].spawnPrefab.transform;
            gift = new GameObject("CR_Gift").transform;
            gift.SetParent(room, false);
            foreach (var f in from.GetComponentsInChildren<MeshFilter>(false))
            {
                var r = f.GetComponent<MeshRenderer>();
                if (r == null || !r.enabled || f.sharedMesh == null || f.gameObject.layer == 14 || f.gameObject.layer == 22)
                {
                    continue;
                }
                var c = new GameObject("part").transform;
                c.SetParent(gift, false);
                c.localPosition = Quaternion.Inverse(from.rotation) * (f.transform.position - from.position);
                c.localRotation = Quaternion.Inverse(from.rotation) * f.transform.rotation;
                c.localScale = f.transform.lossyScale;
                c.gameObject.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
                c.gameObject.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
            }
            gift.localRotation = Quaternion.Euler(list[item].restingRotation);
            giftSize = list[item].verticalOffset;
        }

        private static readonly Vector3[] Road = { new Vector3(0f, 0.95f, 18.2f), new Vector3(0f, 1.75f, 19.8f), new Vector3(-0.1f, 2.8f, 22f), new Vector3(0.2f, 4.6f, 23.6f), new Vector3(0f, 6f, 25.6f) };

        private void Update()
        {
            if (Net.IsHost)
            {
                HostWatch();
            }
            var me = PlayerWarp.Local;
            if (me == null)
            {
                return;
            }
            float now = Time.time, level = -1f;
            // the gift goes up the arm into the hole
            if (gift != null)
            {
                float k = Mathf.Clamp01((now - takeAt - 1.2f) / (TakeTime - 1.5f)) * (Road.Length - 1);
                int i = Mathf.Min((int)k, Road.Length - 2);
                gift.localPosition = Vector3.Lerp(i == 0 ? giftFrom : Road[i], Road[i + 1], k - i) + Vector3.up * giftSize;
                gift.localScale = Vector3.one * Mathf.Clamp01((Road.Length - 1 - k) * 2f);
                if (now > takeAt + TakeTime)
                {
                    Destroy(gift.gameObject);
                    gift = null;
                }
            }
            bool sands = shut;
            if (shut)
            {
                float t = now - hateAt, f = now - freeAt;
                bool free = freeAt > hateAt;
                float down = Mathf.Clamp01(t / DropTime);
                down *= down;
                if (free)
                {
                    down = Mathf.Min(down, 1f - Mathf.SmoothStep(0f, 1f, f / LiftTime));
                }
                foreach (var s in stones)
                {
                    s.body.position = s.shut + Vector3.up * Slab * (1f - down);
                    s.lift.interactable = !free && t > DropTime + 1f;
                    if (!free && down > 0.35f && down < 1f || !free && t < DropTime + 0.4f && down >= 1f)
                    {
                        PushAside(me, s);
                    }
                }
                if (!landed && t > DropTime)
                {
                    landed = true;
                    foreach (var s in stones)
                    {
                        crypt.PlayAt("cr_shut", s.shut + Vector3.up, 8f, 70f, 1f, 0.75f);
                        if (me.isInsideFactory && (me.transform.position - s.shut).sqrMagnitude < 400f)
                        {
                            HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                        }
                    }
                }
                level = free ? Mathf.Lerp(levelThen, -0.6f, Mathf.Clamp01(f / Drain)) : Level(t);
                if (free && f > Drain)
                {
                    shut = sands = false;
                    foreach (var s in stones)
                    {
                        s.body.gameObject.SetActive(false);
                    }
                }
            }
            bool pouring = sands && freeAt < hateAt && now - hateAt > DropTime + 0.8f;
            if (sand.gameObject.activeSelf != sands)
            {
                sand.gameObject.SetActive(sands);
            }
            if (sands)
            {
                sand.localPosition = new Vector3(0f, level, 0f);
            }
            foreach (var p in pours)
            {
                if (p.gameObject.activeSelf != pouring)
                {
                    p.gameObject.SetActive(pouring);
                }
                if (pouring)
                {
                    // the stream is lumpy and repeats every two metres
                    p.localPosition = new Vector3(p.localPosition.x, -Mathf.Repeat(now * 7.5f, 2f), p.localPosition.z);
                }
            }
            hiss.volume = Mathf.MoveTowards(hiss.volume, pouring ? 0.8f * VtCrypt.Loudness : 0f, Time.deltaTime * 0.8f);
            if (hiss.volume > 0.001f != hiss.isPlaying)
            {
                if (hiss.isPlaying)
                {
                    hiss.Stop();
                }
                else
                {
                    hiss.Play();
                }
            }
            // the door it pays with
            float open = liked ? Mathf.SmoothStep(0f, 1f, (now - likeAt - 0.6f) / GateTime) : 0f;
            gate.localPosition = new Vector3(gate.localPosition.x, -3.75f * open, gate.localPosition.z);
            if (gate.gameObject.activeSelf && open >= 1f)
            {
                gate.gameObject.SetActive(false);
            }
            if (liked && !leave.gameObject.activeSelf && open > 0.8f)
            {
                leave.gameObject.SetActive(true);
                leave.interactable = true;
            }
            lamp.enabled = open > 0.02f;
            glow.lightDimmer = open;
            if ((lookIn -= Time.deltaTime) <= 0f)
            {
                lookIn = 0.2f;
                if (Net.IsHost)
                {
                    HostAltar();
                }
            }
            Bury(me, sands ? level : -1f);
        }

        /// <summary>Nobody is caught in the wall: whoever stands right under a stone gets to the nearer side.</summary>
        private static void PushAside(PlayerControllerB me, Stone s)
        {
            var d = me.transform.position - s.shut;
            float along = Vector3.Dot(d, s.side), across = Vector3.Dot(d, Vector3.Cross(Vector3.up, s.side));
            if (me.isPlayerDead || Mathf.Abs(along) > 0.75f || Mathf.Abs(across) > 2f || Mathf.Abs(d.y) > 3f)
            {
                return;
            }
            me.thisController.enabled = false;
            me.transform.position += s.side * ((along > 0f ? 0.95f : -0.95f) - along);
            me.thisController.enabled = true;
        }

        // ------------------------------------------------------------------ in the sand

        /// <summary>0 free, 1 up to the knees, 2 up to the belt.</summary>
        private void Slow(int to)
        {
            var me = PlayerWarp.Local;
            if (me == null || slow == to)
            {
                slow = to;
                return;
            }
            if (me.isPlayerDead)
            {
                // the game has put everything back already
                slow = 0;
                return;
            }
            for (; slow < to; slow++)
            {
                me.isMovementHindered++;
                me.hinderedMultiplier *= 1.6f;
            }
            for (; slow > to; slow--)
            {
                me.isMovementHindered = Mathf.Max(0, me.isMovementHindered - 1);
                me.hinderedMultiplier = Mathf.Max(1f, me.hinderedMultiplier / 1.6f);
            }
        }

        private void Bury(PlayerControllerB me, float level)
        {
            bool here = InRoom(me, out var at) && level > -0.5f;
            float depth = here ? level - at.y : 0f;
            Slow(depth > 1.1f ? 2 : depth > 0.3f ? 1 : 0);
            bool under = here && level > room.InverseTransformPoint(me.gameplayCamera.transform.position).y - 0.04f;
            choke = under ? choke + Time.deltaTime : Mathf.Max(0f, choke - Time.deltaTime * 2f);
            Dark(me, under);
            if (choke > 1.8f)
            {
                choke = 0f;
                Plugin.Log.LogInfo("Votive interior: the sand buried the player.");
                me.KillPlayer(Vector3.zero, true, CauseOfDeath.Suffocation);
            }
        }

        /// <summary>With the head in the sand one sees nothing: a black box around the camera.</summary>
        private void Dark(PlayerControllerB me, bool on)
        {
            if (blind == null)
            {
                if (!on)
                {
                    return;
                }
                blind = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                blind.name = "CR_Blind";
                Destroy(blind.GetComponent<Collider>());
                var mesh = blind.GetComponent<MeshFilter>().mesh;
                mesh.triangles = mesh.triangles.Reverse().ToArray();
                mesh.normals = mesh.normals.Select(n => -n).ToArray();
                blind.SetParent(transform, false);
                blind.localScale = Vector3.one * 1.2f;
                var r = blind.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.sharedMaterial = room.GetComponentsInChildren<MeshRenderer>(true).SelectMany(x => x.sharedMaterials).FirstOrDefault(m => m != null && m.name.StartsWith("VtVoid")) ?? r.sharedMaterial;
            }
            if (blind.gameObject.activeSelf != on)
            {
                blind.gameObject.SetActive(on);
            }
            if (on)
            {
                blind.position = me.gameplayCamera.transform.position;
            }
        }

        public static string Report()
        {
            var i = instance;
            return i == null ? "idol: not today" : $"idol: at {i.altar.position}, liked {i.liked}, shut {i.shut} for {(i.shut ? Time.time - i.hateAt : 0f):0.0} s, sand {(i.sand.gameObject.activeSelf ? i.sand.localPosition.y : -1f):0.00}, gate {i.gate.localPosition.y:0.0}, stones {i.stones.Count}, slow {i.slow}, choke {i.choke:0.0}, me {i.room.InverseTransformPoint(PlayerWarp.Local.transform.position)}";
        }

        /// <summary>Test: everything loose near the altar and what the idol sees of it.</summary>
        public static string Things() => instance == null ? "" : string.Concat(FindObjectsOfType<GrabbableObject>().Where(g => (g.transform.position - instance.altar.position).sqrMagnitude < 100f)
            .Select(g => $"\n   {g.itemProperties.itemName} at {instance.altar.InverseTransformPoint(g.transform.position)} target {instance.altar.InverseTransformPoint(g.transform.parent != null ? g.transform.parent.TransformPoint(g.targetFloorPosition) : g.targetFloorPosition)} been held {g.hasBeenHeld} on the ground {g.hasHitGround} held {g.isHeld}/{g.heldByPlayerOnServer} grabbable {g.grabbable}"));

        /// <summary>Test: a gift without an item.</summary>
        public static void TestGift(int value) => Ask(Take, 0, value);

        public static void TestLift() => Ask(Free, 0, 0);

        /// <summary>Test: stand at the altar and let go of what is in the hand.</summary>
        public static void TestLay()
        {
            var p = PlayerWarp.Local;
            if (instance != null && p.currentlyHeldObjectServer != null)
            {
                p.DiscardHeldObject();
            }
        }

        public static void TestLeave() => instance?.Leave();
    }
}
