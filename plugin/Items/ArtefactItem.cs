using System.Collections.Generic;
using System.IO;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Items
{
    /// <summary>
    /// The mysterious artefact: a reliquary of twelve iron plates around a core of light (own design, tools/artefact/make_artefact.py),
    /// found among the scrap. In a hand it does two things. It keeps the ghost girl away from whoever holds it and from anybody close by: she
    /// shows herself, it opens, and she is gone for a while (ArtefactGirl). And it finds people: it sends out a light that walks
    /// ahead of the holder along the way to one colleague, chosen by name, round the corners and through the doors
    /// (ArtefactLight, WayTo). Gold for somebody alive, red when it leads to a body.
    ///
    /// Net: the holder works out the way and tells everybody; each copy walks the light by itself, ahead of the holder it sees.
    /// </summary>
    internal sealed class ArtefactItem : PhysicsProp, ITrophy
    {
        public static Item ItemDef { get; private set; }
        internal static readonly List<ArtefactItem> All = new List<ArtefactItem>();

        internal static readonly Color Gold = new Color(1f, 0.72f, 0.34f), Red = new Color(1f, 0.16f, 0.09f), Pale = new Color(0.72f, 0.62f, 1f);
        private const float HeldScale = 0.8f, FloorHeight = 0.172f;
        private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
        private static Material litMaterial;
        private static Sprite icon;

        public GlbModel Model => ModAssets.Artefact;
        public float Height => FloorHeight;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        private TrophyModel trophy;
        private Transform[] plates;
        private Vector3[] outward;
        private Renderer[] glowing;
        private Renderer core;
        private MaterialPropertyBlock block;
        private AudioSource voice;
        private HDAdditionalLightData lampData;
        private Light lamp;
        private float open, turn, restUntil, flareAt = -9f, pressedAt = -9f;
        private Color tint = Gold;
        private int chosen = -1;
        private string[] shownTips;
        private ArtefactLight guide;
        // holder: where the way led when it was last worked out
        private float nextLook;
        private Vector3 ledTo;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.Artefact");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.26f, 0.2f, 0.26f);
            box.center = new Vector3(0f, 0.1f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.Artefact";
            item.itemName = "Mysterious artefact";
            item.isScrap = true;
            // the scale of the game's items: the drawn value is multiplied by about 0.4
            item.minValue = Mathf.Max(1, ModConfig.ArtefactValueMin.Value);
            item.maxValue = Mathf.Max(item.minValue + 1, ModConfig.ArtefactValueMax.Value);
            item.weight = 1.04f;
            item.itemSpawnsOnGround = true;
            item.requiresBattery = false;
            item.syncUseFunction = false;
            item.syncInteractLRFunction = false;
            item.canBeInspected = false;
            item.toolTips = new string[0];
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var artefact = prefab.AddComponent<ArtefactItem>();
            artefact.itemProperties = item;
            artefact.grabbable = true;
            artefact.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.1f, 0f), "Mysterious artefact", "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterScrap(item, Mathf.Max(0, ModConfig.ArtefactRarity.Value), LethalLib.Modules.Levels.LevelTypes.All);
            ItemDef = item;

            // seen by one copy, told to everybody by the host
            Net.On("ArWayUp", (sender, r) =>
            {
                ReadWay(r, out ulong id, out byte who, out bool dead, out var way);
                Net.ToAll("ArWay", w => WriteWay(w, id, who, dead, way));
            });
            Net.On("ArWay", (sender, r) =>
            {
                ReadWay(r, out ulong id, out byte who, out bool dead, out var way);
                Find(id)?.Lead(who, dead, way);
            });
            Net.On("ArFlareUp", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out byte what);
                Net.ToAll("ArFlare", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(what);
                });
            });
            Net.On("ArFlare", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out byte what);
                Find(id)?.React(what);
            });
        }

        private static ArtefactItem Find(ulong id) =>
            Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var net) && net != null && net.TryGetComponent<ArtefactItem>(out var a) ? a : null;

        private static void WriteWay(FastBufferWriter w, ulong id, byte who, bool dead, Vector3[] way)
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(who);
            w.WriteValueSafe(dead);
            w.WriteValueSafe((byte)way.Length);
            foreach (var p in way)
            {
                w.WriteValueSafe(p);
            }
        }

        private static void ReadWay(FastBufferReader r, out ulong id, out byte who, out bool dead, out Vector3[] way)
        {
            r.ReadValueSafe(out id);
            r.ReadValueSafe(out who);
            r.ReadValueSafe(out dead);
            r.ReadValueSafe(out byte n);
            way = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                r.ReadValueSafe(out way[i]);
            }
        }

        // ------------------------------------------------------------------ the item

        private void OnEnable() => All.Add(this);

        private void OnDisable()
        {
            All.Remove(this);
            EndGuide();
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Golden cup");
            itemProperties.toolTips = new string[0];
            if (icon == null)
            {
                var tex = MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", "artefact_icon.png"));
                icon = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            itemProperties.itemIcon = icon;
            base.Start();
            trophy = GetComponent<TrophyModel>();
            block = new MaterialPropertyBlock();
            voice = ModAudio.AddSource(gameObject, 2f, 26f);
            var go = new GameObject("Glow");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * 0.1f;
            lampData = go.AddHDLight(HDLightTypeAndShape.Point);
            lampData.SetIntensity(0f, LightUnit.Lumen);
            lampData.SetRange(7f);
            lampData.affectsVolumetric = false;
            lamp = go.GetComponent<Light>();
        }

        private bool InMyHand => isHeld && !isPocketed && playerHeldBy != null && playerHeldBy == PlayerWarp.Local && !playerHeldBy.isPlayerDead;

        /// <summary>In somebody's hand, near enough to look after this person.</summary>
        internal static ArtefactItem Guarding(PlayerControllerB who)
        {
            float reach = ModConfig.ArtefactGirlRange.Value;
            foreach (var a in All)
            {
                var holder = a.playerHeldBy;
                if (a.isHeld && !a.isPocketed && holder != null && !holder.isPlayerDead &&
                    (holder == who || (holder.transform.position - who.transform.position).sqrMagnitude < reach * reach))
                {
                    return a;
                }
            }
            return null;
        }

        public override void EquipItem()
        {
            base.EquipItem();
            playerHeldBy.equippedUsableItemQE = true;
        }

        public override void PocketItem()
        {
            if (playerHeldBy != null)
            {
                playerHeldBy.equippedUsableItemQE = false;
            }
            base.PocketItem();
        }

        public override void DiscardItem()
        {
            if (playerHeldBy != null)
            {
                playerHeldBy.equippedUsableItemQE = false;
            }
            base.DiscardItem();
        }

        // ------------------------------------------------------------------ whom to look for

        private static bool Sought(PlayerControllerB p) =>
            p != null && p != PlayerWarp.Local && (p.isPlayerControlled || (p.isPlayerDead && p.deadBody != null && !p.deadBody.deactivated));

        private PlayerControllerB Chosen()
        {
            var all = StartOfRound.Instance.allPlayerScripts;
            if (chosen < 0 || chosen >= all.Length || !Sought(all[chosen]))
            {
                chosen = System.Array.FindIndex(all, Sought);
            }
            return chosen < 0 ? null : all[chosen];
        }

        public override void ItemInteractLeftRight(bool right)
        {
            base.ItemInteractLeftRight(right);
            if (right || guide != null)
            {
                return;
            }
            var all = StartOfRound.Instance.allPlayerScripts;
            for (int i = 1; i <= all.Length; i++)
            {
                int next = (Mathf.Max(chosen, 0) + i) % all.Length;
                if (Sought(all[next]))
                {
                    chosen = next;
                    break;
                }
            }
        }

        private static string Short(string name) => name.Length > 14 ? name.Substring(0, 13) + "." : name;

        private void Tips()
        {
            var who = Chosen();
            string first = guide != null && !guide.Ending ? "Let the light go : [LMB]" : StartOfRound.Instance.inShipPhase ? "" : who == null ? "Nobody to look for" :
                guide != null || Time.time < restUntil ? "The light rests" : $"Find {Short(who.playerUsername)} : [LMB]";
            string second = guide == null && who != null && StartOfRound.Instance.allPlayerScripts.Count(Sought) > 1 ? "Somebody else : [Q]" : "";
            if (shownTips == null || shownTips[0] != first || shownTips[1] != second)
            {
                shownTips = new[] { first, second };
                HUDManager.Instance.ChangeControlTipMultiple(shownTips, holdingItem: true, itemProperties);
            }
        }

        public override void SetControlTipsForItem()
        {
            shownTips = null;
            Tips();
        }

        // ------------------------------------------------------------------ the light

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            // a double click does not send it out and call it back
            if (!buttonDown || !InMyHand || StartOfRound.Instance.inShipPhase || Time.time - pressedAt < 0.4f)
            {
                return;
            }
            pressedAt = Time.time;
            if (guide != null && !guide.Ending)
            {
                Tell(LetGo);
                return;
            }
            if (guide != null || Time.time < restUntil)
            {
                return;
            }
            var who = Chosen();
            if (who == null || !Look(who))
            {
                Tell(NoAnswer);
            }
        }

        private const byte LetGo = 0, NoAnswer = 1, Banish = 2;

        private void Tell(byte what)
        {
            ulong id = NetworkObjectId;
            Net.ToHost("ArFlareUp", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(what);
            });
        }

        internal void TellBanish() => Tell(Banish);

        private static Vector3 WhereIs(PlayerControllerB who) => who.isPlayerDead && who.deadBody != null ? who.deadBody.bodyParts[5].position : who.transform.position;

        /// <summary>Holder: the way to them from here, told to everybody. False = there is none.</summary>
        private bool Look(PlayerControllerB who)
        {
            var me = playerHeldBy;
            var at = WhereIs(who);
            var way = WayTo.Find(me.transform.position, at);
            if (way == null)
            {
                return false;
            }
            ledTo = at;
            nextLook = Time.time + 2.5f;
            ulong id = NetworkObjectId;
            byte index = (byte)who.playerClientId;
            bool dead = who.isPlayerDead;
            Net.ToHost("ArWayUp", w => WriteWay(w, id, index, dead, way));
            return true;
        }

        /// <summary>Every copy: the light goes out, or takes the new way when they moved.</summary>
        private void Lead(byte who, bool dead, Vector3[] way)
        {
            if (way.Length < 2)
            {
                return;
            }
            if (guide != null)
            {
                guide.Take(way, dead);
                return;
            }
            chosen = playerHeldBy == PlayerWarp.Local ? who : chosen;
            guide = ArtefactLight.Send(this, Center, way, dead);
            tint = dead ? Red : Gold;
            Play("artefact_seek", 0.7f);
            Plugin.Log.LogInfo($"Artefact: a light sets out for player {who} ({(dead ? "a body" : "alive")}), {way.Length} corners, {WayTo.Length(way):0} m.");
        }

        private void React(byte what)
        {
            if (what == LetGo)
            {
                guide?.End();
            }
            else if (what == NoAnswer)
            {
                restUntil = Time.time + 1.5f;
                Play("artefact_silent", 0.7f);
            }
            else
            {
                flareAt = Time.time;
                Play("artefact_banish", 0.85f);
                Plugin.Log.LogInfo("Artefact: it drives her away.");
            }
        }

        private void Play(string clip, float volume)
        {
            var c = ModAudio.Clip(clip);
            if (c != null && voice != null)
            {
                voice.PlayOneShot(c, volume * ModAudio.SfxVolume);
                WalkieTalkie.TransmitOneShotAudio(voice, c, volume * 0.8f);
            }
        }

        /// <summary>The light is gone (arrived, let go or out of time).</summary>
        internal void GuideEnded()
        {
            guide = null;
            restUntil = Time.time + Mathf.Max(0f, ModConfig.ArtefactRest.Value);
        }

        private void EndGuide()
        {
            if (guide != null)
            {
                Destroy(guide.gameObject);
                guide = null;
            }
        }

        public override void Update()
        {
            base.Update();
            if (!InMyHand)
            {
                shownTips = null;
                return;
            }
            Tips();
            if (guide == null || guide.Ending || Time.time < nextLook)
            {
                return;
            }
            nextLook = Time.time + 1f;
            var who = Chosen();
            // they went somewhere else, or the holder left the way
            if (who != null && ((WhereIs(who) - ledTo).sqrMagnitude > 16f || guide.Astray))
            {
                Look(who);
            }
        }

        // ------------------------------------------------------------------ what it looks like

        private Vector3 Center => trophy != null && trophy.ModelRoot != null ? trophy.ModelRoot.TransformPoint(Vector3.up * (FloorHeight * 0.5f)) : transform.position;

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = HeldScale;
            return true;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (trophy == null || trophy.ModelRoot == null || (plates == null && !FindPlates()))
            {
                return;
            }
            bool held = isHeld && !isPocketed && playerHeldBy != null;
            float flare = Mathf.Clamp01((Time.time - flareAt) / 0.4f) * Mathf.Clamp01(1f - (Time.time - flareAt - 0.5f) / 1.5f);
            flare = Mathf.SmoothStep(0f, 1f, flare);
            float to = Mathf.Max(guide != null ? 0.6f : held ? 0.05f + 0.03f * Mathf.Sin(Time.time * 1.1f) : 0f, flare);
            open = Mathf.Lerp(open, to, 1f - Mathf.Exp(-5f * Time.deltaTime));
            if (held)
            {
                // it floats over the palm and turns by itself
                turn += Time.deltaTime * (14f + 70f * open);
                var root = trophy.ModelRoot;
                var way = Quaternion.AngleAxis(18f, Vector3.right) * Quaternion.AngleAxis(turn, Vector3.up) * Quaternion.AngleAxis(turn * 0.37f, Vector3.forward);
                var center = Palm(playerHeldBy == PlayerWarp.Local ? playerHeldBy.localItemHolder : playerHeldBy.serverItemHolder, out var mid, out var away)
                    ? mid + away * (HeldAbove + 0.02f * open + 0.004f * Mathf.Sin(Time.time * 1.6f)) : transform.position + Vector3.up * 0.13f;
                root.rotation = way;
                root.position = center - way * (Vector3.up * (FloorHeight * 0.5f * root.lossyScale.y));
            }
            for (int i = 0; i < plates.Length; i++)
            {
                plates[i].localPosition = outward[i] * (0.03f * open);
                plates[i].localRotation = Quaternion.AngleAxis(open * 34f, outward[i]);
            }
            tint = Color.Lerp(tint, flare > 0.05f ? Pale : guide != null && guide.Dead ? Red : Gold, 1f - Mathf.Exp(-4f * Time.deltaTime));
            float glow = 0.16f + 1.25f * open;
            block.SetColor(ColorId, tint * glow);
            foreach (var r in glowing)
            {
                r.SetPropertyBlock(block);
            }
            block.SetColor(ColorId, tint * (glow * 1.6f));
            core.SetPropertyBlock(block);
            lamp.enabled = !isPocketed && open > 0.02f;
            if (lamp.enabled)
            {
                lamp.transform.position = Center;
                lampData.SetColor(tint);
                lampData.SetIntensity(6f + 60f * open + 340f * flare, LightUnit.Lumen);
            }
        }

        /// <summary>From the middle of the hand to the middle of the artefact.</summary>
        internal static float HeldAbove = 0.09f;

        /// <summary>The middle of the open hand, between the knuckles and the tips of the fingers, and the way out of the palm (a little upwards: it floats).</summary>
        private static bool Palm(Transform holder, out Vector3 mid, out Vector3 away)
        {
            mid = away = Vector3.zero;
            var hand = holder != null ? holder.parent : null;
            if (hand == null)
            {
                return false;
            }
            Vector3 roots = Vector3.zero, tips = Vector3.zero, first = Vector3.zero, last = Vector3.zero;
            int n = 0;
            foreach (Transform f in hand)
            {
                // finger1 is the thumb
                if (!f.name.StartsWith("finger") || f.name.StartsWith("finger1"))
                {
                    continue;
                }
                var tip = f;
                while (tip.childCount > 0)
                {
                    tip = tip.GetChild(0);
                }
                roots += f.position;
                tips += tip.position;
                first = n == 0 ? f.position : first;
                last = f.position;
                n++;
            }
            if (n < 2)
            {
                return false;
            }
            roots /= n;
            tips /= n;
            var flat = Vector3.Cross(last - first, roots - hand.position);
            if (flat.sqrMagnitude < 1e-10f)
            {
                return false;
            }
            // the fingers bend towards the inside of the hand
            flat = flat.normalized * (Vector3.Dot(flat, tips - roots) < 0f ? -1f : 1f);
            mid = (roots * 2f + tips + hand.position) * 0.25f;
            away = (flat + Vector3.up * 0.5f).normalized;
            return true;
        }

        private bool FindPlates()
        {
            var parts = trophy.ModelRoot.GetComponentsInChildren<MeshFilter>(true);
            var found = parts.Where(p => p.name.StartsWith("Plate")).ToList();
            var lights = trophy.ModelRoot.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.sharedMaterial != null && (r.sharedMaterial.name.StartsWith("Glyph") || r.sharedMaterial.name.StartsWith("Core"))).ToList();
            if (found.Count == 0 || lights.Count == 0)
            {
                return false;
            }
            if (litMaterial == null)
            {
                litMaterial = MaterialFactory.CreateUnlitOpaque("BowserMod.ArtefactLit", null);
            }
            core = lights.First(r => r.sharedMaterial.name.StartsWith("Core"));
            glowing = lights.Where(r => r != core).ToArray();
            foreach (var r in lights)
            {
                r.sharedMaterial = litMaterial;
            }
            // a plate with several materials may be one node with children: the node that is moved is the one called Plate
            var tops = trophy.ModelRoot.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Plate") && (t.parent == null || !t.parent.name.StartsWith("Plate"))).ToArray();
            plates = tops;
            outward = tops.Select(t =>
            {
                var b = TrophyModel.LocalBounds(t, t.gameObject);
                return b.center.normalized;
            }).ToArray();
            return true;
        }

        /// <summary>For the tests.</summary>
        internal string Report() => $"${scrapValue} held {isHeld} by {(playerHeldBy != null ? playerHeldBy.playerUsername : "-")} open {open:0.00} rests {Mathf.Max(0f, restUntil - Time.time):0.0} s, " +
            $"plates {(plates != null ? plates.Length : -1)}, light {(guide != null ? guide.Report() : "none")} at {transform.position}, hand {HandReport()}";

        private string HandReport() => playerHeldBy != null && Palm(playerHeldBy == PlayerWarp.Local ? playerHeldBy.localItemHolder : playerHeldBy.serverItemHolder, out var mid, out var away) ? $"middle {mid - transform.position} away {away}" : "not found";
    }
}
