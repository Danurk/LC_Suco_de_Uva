using System.Collections.Generic;
using System.IO;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Items
{
    /// <summary>
    /// The hammer of the old stories, in the shape of the viking age amulets (tools/mjolnir/make_hammer.py). One hand holds it,
    /// in the fist the game makes for the knife, and the arm is moved from here; it hits as hard as the shovel. It only answers the worthy:
    /// its runes stay dark until somebody kills with it, a monster or a colleague. Awake and held up for a moment it calls the
    /// lightning: every creature around dies, and so does whoever called it. That death counts too, so the hammer lies where
    /// they fell awake again, for the next one who dares.
    ///
    /// Net: the caller tells everybody that it is charging and that the bolt fell, and where. Every copy draws the bolt and
    /// kills the game's creatures it owns (as the game does with explosions); the blows on the mod's own monsters go out
    /// once, from the caller, by the road every weapon takes. Whoever swings it watches those it struck; when one of them dies
    /// the host tells everybody that the hammer is awake. The ship's save keeps it.
    /// </summary>
    internal sealed class MjolnirItem : Shovel, ITrophy
    {
        public static Item ItemDef { get; private set; }

        private const float HeldScale = 0.95f;
        /// <summary>What the arm does, also told to the others.</summary>
        private const byte Rest = 0, Reel = 1, Call = 2, Down = 3;
        /// <summary>Only in the message: raised and answering.</summary>
        private const byte Glowing = 4;
        private static readonly Color RuneColor = new Color(0.55f, 0.95f, 1.5f);
        private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
        private static ShovelStyle.Shape knife;
        private static Sprite icon;
        private static Material runeMaterial;

        public GlbModel Model => ModAssets.Mjolnir;
        public float Height => 0.748f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        private bool charging, ready, swung;
        private byte pose;
        private float swungAt = -9f;
        private readonly Arm[] arms = { new Arm(), new Arm() };
        private float charge, glow, wakesAt, proudUntil;
        private bool worthy;
        private readonly List<Prey> struck = new List<Prey>();
        private AudioSource hum, voice;
        private Light lamp;
        private HDAdditionalLightData lampData;
        private Renderer runes;
        private MaterialPropertyBlock block;
        private PlayerControllerB busy;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.Mjolnir");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.46f, 0.75f, 0.24f);
            box.center = new Vector3(0f, 0.375f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.Mjolnir";
            item.itemName = "Mjolnir";
            item.isScrap = true;
            // the scale of the game's items: the drawn value is multiplied by about 0.4
            item.minValue = Mathf.Max(1, ModConfig.MjolnirValueMin.Value);
            item.maxValue = Mathf.Max(item.minValue + 1, ModConfig.MjolnirValueMax.Value);
            item.weight = 1.18f;
            item.itemSpawnsOnGround = true;
            item.isConductiveMetal = true;
            item.requiresBattery = false;
            item.canBeInspected = false;
            item.toolTips = new string[0];
            // awake or not stays with the hammer in the ship's save
            item.saveItemVariable = true;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var hammer = prefab.AddComponent<MjolnirItem>();
            hammer.itemProperties = item;
            hammer.grabbable = true;
            hammer.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();
            ScanNode.Create(prefab.transform, new Vector3(0f, 0.3f, 0f), "Mjolnir", "Value: ???", 2, 1, 13);

            LethalLib.Modules.Items.RegisterScrap(item, Mathf.Max(0, ModConfig.MjolnirRarity.Value), LethalLib.Modules.Levels.LevelTypes.All);
            ItemDef = item;

            RegisterWorth();
            // asked by the holder, told to everybody by the host
            Net.On("MjRaiseUp", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out byte how);
                Net.ToAll("MjRaise", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(how);
                });
            });
            Net.On("MjRaise", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out byte how);
                var hammer2 = Find(id);
                if (hammer2 != null && !hammer2.IsOwner)
                {
                    hammer2.SetCharging(how == Glowing);
                    hammer2.pose = how == Glowing ? Call : how;
                }
            });
            Net.On("MjStrikeUp", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out int who);
                r.ReadValueSafe(out Vector3 at);
                var asleep = Find(id);
                if (asleep == null || !asleep.worthy)
                {
                    return;
                }
                Net.ToAll("MjStrike", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(who);
                    w.WriteValueSafe(at);
                });
            });
            Net.On("MjStrike", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out int who);
                r.ReadValueSafe(out Vector3 at);
                var hammer3 = Find(id);
                if (hammer3 != null)
                {
                    hammer3.Spend(who);
                }
                if (who >= 0 && who < StartOfRound.Instance.allPlayerScripts.Length)
                {
                    MjolnirBolt.Strike(at, StartOfRound.Instance.allPlayerScripts[who]);
                }
            });
        }

        private static void RegisterWorth()
        {
            // seen by whoever holds it, told to everybody by the host
            Net.On("MjWorthyUp", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out bool on);
                Net.ToAll("MjWorthy", w => WriteWorth(w, id, on, true));
            });
            Net.On("MjWorthy", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out bool on);
                r.ReadValueSafe(out bool loud);
                var hammer = Find(id);
                if (hammer != null)
                {
                    hammer.SetWorthy(on, loud);
                }
            });
        }

        private static void WriteWorth(FastBufferWriter w, ulong id, bool on, bool loud)
        {
            w.WriteValueSafe(id);
            w.WriteValueSafe(on);
            w.WriteValueSafe(loud);
        }

        /// <summary>Host: which hammers are awake, for the player who just joined.</summary>
        internal static int SendStateTo(ulong client)
        {
            int n = 0;
            foreach (var hammer in FindObjectsOfType<MjolnirItem>())
            {
                if (hammer.worthy && hammer.IsSpawned)
                {
                    ulong id = hammer.NetworkObjectId;
                    Net.ToClient("MjWorthy", client, w => WriteWorth(w, id, true, false));
                    n++;
                }
            }
            return n;
        }

        private static MjolnirItem Find(ulong id) =>
            Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var net) && net != null && net.TryGetComponent<MjolnirItem>(out var m) ? m : null;

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Shovel");
            var vanilla = ShovelStyle.Copy(itemProperties);
            ShovelStyle.CopyParts(this, vanilla);
            knife = ShovelStyle.OneHand(itemProperties);
            itemProperties.toolTips = AsleepTips;
            if (icon == null)
            {
                var tex = MaterialFactory.LoadPng(Path.Combine(ModAssets.Folder, "textures", "mjolnir_icon.png"));
                icon = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            itemProperties.itemIcon = icon;
            base.Start();
            hum = ModAudio.AddSource(gameObject, 2.5f, 30f);
            hum.clip = ModAudio.Clip("mjolnir_charge");
            voice = ModAudio.AddSource(gameObject, 3f, 32f);
            block = new MaterialPropertyBlock();
            var go = new GameObject("Glow");
            go.transform.SetParent(transform, false);
            lampData = go.AddHDLight(HDLightTypeAndShape.Point);
            lampData.SetColor(new Color(0.55f, 0.8f, 1f));
            lampData.SetIntensity(0f, LightUnit.Lumen);
            lampData.SetRange(9f);
            lampData.affectsVolumetric = false;
            lamp = go.GetComponent<Light>();
            lamp.enabled = false;
        }

        private static readonly string[] AsleepTips = { "Swing hammer : [LMB]", "Lightning : not worthy yet" };
        private static readonly string[] AwakeTips = { "Swing hammer : [LMB]", "Call lightning (hold) : [Q]" };

        private static readonly string[] IndoorTips = { "Swing hammer : [LMB]", "Lightning : only under the sky" };
        private string[] shownTips;

        /// <summary>The config can keep the lightning out of the facility: the charge waits for the open sky.</summary>
        private static bool Reaches => ModConfig.MjolnirInside.Value || PlayerWarp.Local == null || (!PlayerWarp.Local.isInsideFactory && PlayerWarp.Local.transform.position.y > -80f);

        private string[] Tips => !worthy ? AsleepTips : Reaches ? AwakeTips : IndoorTips;

        public override void SetControlTipsForItem()
        {
            shownTips = Tips;
            HUDManager.Instance.ChangeControlTipMultiple(shownTips, holdingItem: true, itemProperties);
        }

        public override int GetItemDataToSave() => worthy ? 1 : 0;

        public override void LoadItemSaveData(int saveData) => worthy = saveData == 1;

        /// <summary>Somebody the hammer struck, to see whether it was the last blow.</summary>
        private struct Prey
        {
            public object Who;
            public float Until;

            public bool Dead => Who is EnemyAI e ? e == null || e.isEnemyDead : Who is PlayerControllerB p ? p != null && p.isPlayerDead : Who is IMortal m && (m as Object) != null && m.Down;
        }

        /// <summary>Holder, just before the blow lands: everybody in its way who is still alive (the sweep of the game's shovel).</summary>
        internal void Aim(PlayerControllerB me)
        {
            if (worthy || me == null || me != PlayerWarp.Local)
            {
                return;
            }
            var eye = me.gameplayCamera.transform;
            foreach (var hit in Physics.SphereCastAll(eye.position + eye.right * -0.35f, 0.8f, eye.forward, 1.5f, ShovelMask(this), QueryTriggerInteraction.Collide))
            {
                if (hit.transform == me.transform || !hit.transform.TryGetComponent<IHittable>(out var target))
                {
                    continue;
                }
                object who = target is EnemyAICollisionDetect d ? d.mainScript : (object)target;
                Watch(who);
            }
        }

        private static readonly AccessTools.FieldRef<Shovel, int> ShovelMask = AccessTools.FieldRefAccess<Shovel, int>("shovelMask");

        private void Watch(object who, float seconds = 2f)
        {
            var prey = new Prey { Who = who, Until = Time.time + seconds };
            if ((who is EnemyAI || who is PlayerControllerB || who is IMortal) && !prey.Dead)
            {
                struck.RemoveAll(s => s.Who == who);
                struck.Add(prey);
            }
        }

        private void WatchStruck()
        {
            for (int i = struck.Count - 1; i >= 0; i--)
            {
                if (struck[i].Dead)
                {
                    struck.Clear();
                    AskWorthy(true);
                    return;
                }
                if (Time.time > struck[i].Until)
                {
                    struck.RemoveAt(i);
                }
            }
        }

        internal void AskWorthy(bool on)
        {
            ulong id = NetworkObjectId;
            Net.ToHost("MjWorthyUp", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(on);
            });
        }

        private void SetWorthy(bool on, bool loud)
        {
            if (worthy == on)
            {
                return;
            }
            worthy = on;
            if (on && loud)
            {
                proudUntil = Time.time + 1.1f;
                var clip = ModAudio.Clip("mjolnir_worthy");
                if (voice != null && clip != null)
                {
                    voice.PlayOneShot(clip, 0.75f * ModAudio.SfxVolume);
                    WalkieTalkie.TransmitOneShotAudio(voice, clip, 0.6f);
                }
                Plugin.Log.LogInfo("Mjolnir: worthy.");
            }
        }

        private static float ChargeSeconds => Mathf.Clamp(ModConfig.MjolnirCharge.Value, 0.5f, 10f);

        /// <summary>No blow while the hammer is up.</summary>
        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            if (!charging || !buttonDown)
            {
                base.ItemActivate(used, buttonDown);
            }
        }

        public override void Update()
        {
            base.Update();
            if (IsOwner)
            {
                OwnerUpdate();
            }
            else if (pose != Rest && (!isHeld || isPocketed || playerHeldBy == null || playerHeldBy.isPlayerDead))
            {
                pose = Rest;
                SetCharging(false);
            }
            WatchStruck();
            Look();
        }

        private void OwnerUpdate()
        {
            var me = PlayerWarp.Local;
            var sor = StartOfRound.Instance;
            bool can = me != null && sor != null && isHeld && !isPocketed && playerHeldBy == me && !me.isPlayerDead && !reelingUp && !sor.inShipPhase &&
                       Time.time >= wakesAt && !me.inTerminalMenu && !me.isTypingChat && !me.inSpecialInteractAnimation && !me.isClimbingLadder &&
                       me.quickMenuManager != null && !me.quickMenuManager.isMenuOpen && (charging || !me.activatingItem);
            bool held = IngamePlayerSettings.Instance != null && IngamePlayerSettings.Instance.playerInput.actions.FindAction("ItemSecondaryUse")?.IsPressed() == true;
            if (!held)
            {
                // the key has to be let go before the next call
                ready = true;
            }
            bool want = can && held && ready;
            // not worthy: it goes up and nothing answers
            SetCharging(want && worthy && Reaches);
            if (shownTips != Tips && me != null && isHeld && !isPocketed && playerHeldBy == me)
            {
                SetControlTipsForItem();
            }
            swung &= reelingUp;
            byte now = want ? Call : Time.time < swungAt + 0.26f ? Down : reelingUp && !swung && isHeld ? Reel : Rest;
            if (now != pose)
            {
                pose = now;
                ulong id = NetworkObjectId;
                byte told = charging ? Glowing : now;
                Net.ToHost("MjRaiseUp", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(told);
                });
            }
            if (!charging)
            {
                return;
            }
            charge += Time.deltaTime / ChargeSeconds;
            if (charge >= 1f)
            {
                ready = false;
                SetCharging(false);
                ulong id = NetworkObjectId;
                int who = (int)me.playerClientId;
                var at = me.transform.position;
                wakesAt = Time.time + 1f;
                Net.ToHost("MjStrikeUp", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(who);
                    w.WriteValueSafe(at);
                });
            }
        }

        private void SetCharging(bool on)
        {
            if (charging == on)
            {
                return;
            }
            charging = on;
            charge = 0f;
            if (on)
            {
                hum.pitch = hum.clip != null ? hum.clip.length / ChargeSeconds : 1f;
                hum.volume = 0.8f * ModAudio.SfxVolume;
                hum.Play();
            }
            // no other item and no blow while it is up
            if (on && playerHeldBy != null && playerHeldBy == PlayerWarp.Local)
            {
                busy = playerHeldBy;
                busy.activatingItem = true;
            }
            else if (!on && busy != null)
            {
                busy.activatingItem = false;
                busy = null;
            }
        }

        /// <summary>The shovel lets go of the blow: here one arm brings it down.</summary>
        internal void Swung(bool cancelled)
        {
            swung = true;
            if (!cancelled)
            {
                swungAt = Time.time;
            }
        }

        /// <summary>One way of standing: upper arm, forearm, head of the hammer as (right, up, forward), how much of the arm it takes over and how fast it gets there.</summary>
        internal struct Stand
        {
            public Vector3 Upper, Lower, Head;
            public float Arm, Speed;

            public Stand(Vector3 upper, Vector3 lower, Vector3 head, float arm, float speed)
            {
                Upper = upper;
                Lower = lower;
                Head = head;
                Arm = arm;
                Speed = speed;
            }
        }

        // rest, reel, call, down: as the others see the body, then as the holder sees the own arms
        internal static readonly Stand[] Stands =
        {
            new Stand(new Vector3(0.25f, -0.9f, 0.25f), new Vector3(-0.05f, 0.1f, 1f), new Vector3(0f, 1f, 0.12f), 0.6f, 9f),
            new Stand(new Vector3(0.75f, 0.5f, -0.2f), new Vector3(0.1f, 1f, -0.05f), new Vector3(0f, 0.45f, -0.9f), 1f, 11f),
            new Stand(new Vector3(0.4f, 0.9f, 0.2f), new Vector3(-0.1f, 0.92f, 0.4f), new Vector3(-0.02f, 1f, -0.12f), 1f, 7f),
            new Stand(new Vector3(0.2f, -0.15f, 1f), new Vector3(-0.15f, -0.4f, 0.9f), new Vector3(-0.05f, -0.1f, 1f), 1f, 26f),
            new Stand(new Vector3(0.5f, -0.45f, 0.75f), new Vector3(0.12f, 0.05f, 1f), new Vector3(-0.04f, 1f, 0.12f), 0.75f, 9f),
            new Stand(new Vector3(0.05f, -0.1f, 1f), new Vector3(0.12f, 0.8f, 0.6f), new Vector3(0.08f, 0.85f, -0.35f), 1f, 11f),
            new Stand(new Vector3(0.1f, 0f, 1f), new Vector3(-0.2f, 0.5f, 0.85f), new Vector3(-0.12f, 0.98f, 0.12f), 1f, 7f),
            new Stand(new Vector3(-0.05f, 0f, 1f), new Vector3(-0.3f, -0.1f, 0.95f), new Vector3(-0.2f, 0.45f, 0.85f), 1f, 26f)
        };

        /// <summary>Two bones and the hand that holds the hammer, in the body the others see or in the arms seen from within.</summary>
        private sealed class Arm
        {
            private readonly Transform[] bones = new Transform[3];
            private readonly Quaternion[] clean = new Quaternion[3], left = new Quaternion[3];
            private Transform holder;
            private Stand now;

            /// <summary>Over what the animation of this frame left: the two bones turn towards their directions, the hand turns the hammer.</summary>
            public void Set(Transform hand, Transform frame, Stand to, Quaternion inHand, Vector3 head, Vector3 along)
            {
                if (hand == null || hand.parent == null || hand.parent.parent == null)
                {
                    return;
                }
                if (holder != hand)
                {
                    holder = hand;
                    bones[2] = hand.parent;
                    bones[1] = bones[2].parent;
                    bones[0] = bones[1].parent;
                    now = to;
                    for (int i = 0; i < 3; i++)
                    {
                        left[i] = new Quaternion(0f, 0f, 0f, 0f);
                    }
                }
                float k = 1f - Mathf.Exp(-to.Speed * Time.deltaTime);
                now.Upper = Vector3.Slerp(now.Upper.normalized, to.Upper.normalized, k);
                now.Lower = Vector3.Slerp(now.Lower.normalized, to.Lower.normalized, k);
                now.Head = Vector3.Slerp(now.Head.normalized, to.Head.normalized, k);
                now.Arm = Mathf.Lerp(now.Arm, to.Arm, k);
                for (int i = 0; i < 3; i++)
                {
                    // a body the game did not animate in this frame still holds what was set here: start from the clean pose
                    if (Mathf.Abs(Quaternion.Dot(bones[i].localRotation, left[i])) > 0.9999999f)
                    {
                        bones[i].localRotation = clean[i];
                    }
                    clean[i] = bones[i].localRotation;
                }
                Turn(bones[0], bones[1].position - bones[0].position, frame.TransformDirection(now.Upper), now.Arm);
                Turn(bones[1], bones[2].position - bones[1].position, frame.TransformDirection(now.Lower), now.Arm);
                // the handle along its direction and the fist in line with the forearm; both almost parallel (arm straight up): in line with the swing
                var up = frame.TransformDirection(now.Head);
                var swing = Vector3.Cross(frame.right, up).normalized;
                var fist = Vector3.ProjectOnPlane(bones[2].position - bones[1].position, up) / Mathf.Max(0.01f, Vector3.Distance(bones[2].position, bones[1].position));
                var ahead = Vector3.Slerp(swing, fist.normalized, Mathf.InverseLerp(0.15f, 0.55f, fist.magnitude));
                var wanted = Quaternion.LookRotation(up, ahead) * Quaternion.Inverse(Quaternion.LookRotation(head, along));
                bones[2].rotation = wanted * Quaternion.Inverse(hand.rotation * inHand) * bones[2].rotation;
                for (int i = 0; i < 3; i++)
                {
                    left[i] = bones[i].localRotation;
                }
            }

            public void Forget() => holder = null;

            private static void Turn(Transform bone, Vector3 now, Vector3 to, float amount)
            {
                now.Normalize();
                bone.rotation = Quaternion.FromToRotation(now, Vector3.Slerp(now, to.normalized, amount)) * bone.rotation;
            }
        }

        /// <summary>The arm first, then the game puts the hammer in the hand.</summary>
        public override void LateUpdate()
        {
            var p = playerHeldBy;
            if (isHeld && !isPocketed && p != null && !p.isPlayerDead && !p.isClimbingLadder && !p.inSpecialInteractAnimation && knife.Has && !Mario.MarioHands.Has(p))
            {
                var inHand = Quaternion.Euler(itemProperties.rotationOffset);
                FindFist(p.serverItemHolder, inHand);
                arms[0].Set(p.serverItemHolder, p.transform, Stands[pose], inHand, -knife.Blade, fistAxis);
                if (p == PlayerWarp.Local)
                {
                    arms[1].Set(p.localItemHolder, p.gameplayCamera.transform, Stands[pose + 4], inHand, -knife.Blade, fistAxis);
                }
            }
            else
            {
                arms[0].Forget();
                arms[1].Forget();
            }
            base.LateUpdate();
        }

        // where the fist points (from the wrist to the knuckles) in the space of the item, square to the handle
        private static Vector3 fistAxis = Vector3.forward;
        private static bool fistFound;

        private static void FindFist(Transform holder, Quaternion inHand)
        {
            if (fistFound || holder == null || holder.parent == null)
            {
                return;
            }
            var hand = holder.parent;
            var sum = Vector3.zero;
            int n = 0;
            foreach (Transform f in hand)
            {
                // finger1 is the thumb
                if (f.name.StartsWith("finger") && !f.name.StartsWith("finger1"))
                {
                    sum += f.position - hand.position;
                    n++;
                }
            }
            var axis = Vector3.ProjectOnPlane(Quaternion.Inverse(holder.rotation * inHand) * sum, knife.Blade);
            if (n > 0 && axis.sqrMagnitude > 1e-8f)
            {
                fistAxis = axis.normalized;
            }
            fistFound = true;
            Plugin.Log.LogInfo($"Mjolnir: {n} fingers, handle {-knife.Blade}, fist {fistAxis} in the hand.");
        }

        /// <summary>The hammer in the space of the hand: its head comes out at the thumb (the other way round from the knife's blade), one face where the knuckles point.</summary>
        private static Quaternion Turned => Quaternion.LookRotation(-knife.Blade, fistAxis) * Quaternion.Inverse(Quaternion.LookRotation(Vector3.down, Vector3.right)) * Quaternion.Euler(0f, HeldTwist, 0f);

        /// <summary>The bolt fell, in every copy: that was the worth of the hammer, until the death of whoever called it gives it back.</summary>
        private void Spend(int who)
        {
            SetCharging(false);
            SetWorthy(false, false);
            wakesAt = Time.time + 1f;
            glow = 1f;
            struck.Clear();
            if (PlayerWarp.Local != null && who == (int)PlayerWarp.Local.playerClientId)
            {
                Watch(PlayerWarp.Local, 3f);
            }
        }

        public override void DiscardItem()
        {
            SetCharging(false);
            base.DiscardItem();
        }

        public override void PocketItem()
        {
            SetCharging(false);
            base.PocketItem();
        }

        /// <summary>The runes: dark while nobody is worthy, a slow breath when it is awake, bright when it wakes up and when it is about to answer. Never flickers.</summary>
        private void Look()
        {
            float to = charging || Time.time < proudUntil ? 1f : worthy ? 0.46f + 0.04f * Mathf.Sin(Time.time * 1.4f) : 0f;
            glow = Mathf.MoveTowards(glow, to, Time.deltaTime * (charging ? 1f / ChargeSeconds : 0.9f));
            if (!charging && hum.isPlaying)
            {
                hum.volume -= Time.deltaTime * 4f;
                if (hum.volume <= 0.01f)
                {
                    hum.Stop();
                }
            }
            lamp.enabled = glow > 0.27f && !isPocketed;
            if (lamp.enabled)
            {
                lampData.SetIntensity(210f * (glow - 0.27f) * (glow - 0.27f), LightUnit.Lumen);
            }
            if (runes == null)
            {
                foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Runes"))
                    {
                        runes = r;
                        r.sharedMaterial = runeMaterial != null ? runeMaterial : runeMaterial = MaterialFactory.CreateUnlitOpaque("BowserMod.MjolnirRunes", null);
                        lamp.transform.SetParent(r.transform, false);
                        lamp.transform.position = r.bounds.center + Vector3.up * 0.12f;
                        break;
                    }
                }
                if (runes == null)
                {
                    return;
                }
            }
            block.SetColor(ColorId, RuneColor * (0.02f + glow * glow * 1.4f + glow * 0.25f));
            runes.SetPropertyBlock(block);
        }

        /// <summary>The leather in the hand where the knife's handle is.</summary>
        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            scale = HeldScale;
            if (!knife.Has)
            {
                return false;
            }
            rotation = Turned;
            var grip = knife.Center - knife.Blade * (knife.Length * 0.5f - 0.05f);
            position = grip - rotation * new Vector3(model.center.x, model.max.y - HeldGrip, model.center.z) * scale;
            return true;
        }

        /// <summary>The turn around the handle, and how far from its end the hand closes.</summary>
        internal static float HeldTwist = 0f, HeldGrip = 0.27f;

        public Mesh HeldMesh(Mesh mesh) => null;

        /// <summary>For the tests.</summary>
        internal string Report() => $"held {isHeld} by {(playerHeldBy != null ? playerHeldBy.playerUsername : "-")} worthy {worthy} pose {pose} charge {charge:0.00} glow {glow:0.00} wakes in {Mathf.Max(0f, wakesAt - Time.time):0.0} s at {transform.position}";
    }

    /// <summary>A target of ours that can die: every copy knows when it is down.</summary>
    internal interface IMortal
    {
        bool Down { get; }
    }

    [HarmonyPatch(typeof(Shovel))]
    internal static class MjolnirBlow
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Shovel.HitShovel))]
        private static void Lands(Shovel __instance, bool cancel, PlayerControllerB ___previousPlayerHeldBy)
        {
            if (!cancel && __instance is MjolnirItem hammer)
            {
                hammer.Aim(___previousPlayerHeldBy);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(Shovel.SwingShovel))]
        private static void Swings(Shovel __instance, bool cancel)
        {
            if (__instance is MjolnirItem hammer)
            {
                hammer.Swung(cancel);
            }
        }
    }
}
