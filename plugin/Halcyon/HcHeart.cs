using System.Linq;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// The source under 113 Halcyon. Nothing tells anybody what it is: a stone the sea has worn through, with a ball of water in the hole and a small sea in that. It keeps the tides. Taken from its foot,
    /// the sea outside comes up long before its time, the crystals of the island go dim and the moon over it is angrier; put back, all of it goes down again. The small sea always stands as high as the real one.
    /// Whoever carries it does not drown.
    /// </summary>
    internal class HcHeart : OwnSource
    {
        public static Item Def { get; private set; }

        /// <summary>Host: the one of today.</summary>
        public static HcHeart Current { get; private set; }

        /// <summary>Host: whether there is one today at all.</summary>
        public static bool Placed { get; private set; }

        private static readonly int LevelId = Shader.PropertyToID("_Level"), OnId = Shader.PropertyToID("_On");

        private const float Large = 1.4f, Over = 0.36f * Large;

        private Renderer water;
        private MaterialPropertyBlock block;
        private float level = -0.5f, alive = 1f;
        private Vector3 home;
        private Quaternion homeTurn;
        private bool hasHome;

        public HcHeart()
        {
            Size = Large;
            HeldScale = 0.74f;
            HeldAt = new Vector3(0.12f, 0.12f, 0.44f);
            HeldTurn = new Vector3(4f, 12f, 2f);
            OtherAt = new Vector3(0f, 0f, 0.14f);
            Lying = 0.14f;
            LampHeld = 1.9f;
        }

        protected override string ModelName => "OceanHeart";

        protected override int Worth => ModConfig.HalcyonHeartValue.Value;

        public static void Register() => Def = Make<HcHeart>("OceanHeart", "Heart of the Ocean", 1.32f, new Vector3(0.72f, 0.80f, 0.46f));

        public static void Prepare(GameObject vanilla)
        {
            if (Like(Def, vanilla, "OceanHeart", false) != null)
            {
                Def.itemIcon = Def.itemIcon != null ? Def.itemIcon : SourceIcons.Stone();
            }
        }

        public static bool With(PlayerControllerB p) => With<HcHeart>(p);

        private static HcHeart latest;

        /// <summary>In every copy: today's stone while it is not aboard the ship.</summary>
        internal static HcHeart Afield => latest != null && !latest.isInShipRoom && !latest.isInElevator ? latest : null;

        /// <summary>Host, with the rooms in place. foot: where the stone foot stands.</summary>
        public static HcHeart HostSpawn(Vector3 foot, float yaw)
        {
            Current = null;
            Placed = false;
            if (Def == null || Def.grabSFX == null && Def.dropSFX == null || Model("OceanHeart") == null)
            {
                return null;
            }
            var go = Instantiate(Def.spawnPrefab, foot + Vector3.up * Over, Quaternion.Euler(0f, yaw, 0f), RoundManager.Instance.spawnedScrapContainer);
            var it = go.GetComponent<HcHeart>();
            it.fallTime = 1f;
            it.hasHitGround = true;
            go.GetComponent<NetworkObject>().Spawn();
            Current = it;
            Placed = true;
            return it;
        }

        public static void Forget()
        {
            Current = null;
            Placed = false;
        }

        /// <summary>Host: away from its foot, in somebody's hands or gone.</summary>
        public static bool Away => Placed && (Current == null || Current.hasHome && (Current.isHeld || !Current.AtHome));

        /// <summary>Test: where somebody stands who puts it back.</summary>
        public Vector3 HomeStand => home + homeTurn * Vector3.forward * 0.9f + Vector3.down * 0.9f;

        private bool AtHome => hasHome && (transform.position - home).sqrMagnitude < 1.5f * 1.5f;

        protected override void Dock()
        {
            home = transform.position;
            homeTurn = transform.rotation;
            hasHome = true;
            // the foot is no thing of the network: every copy puts its own under the stone
            var foot = Model("HeartCradle");
            if (foot != null && HcMoon.Instance != null)
            {
                var g = Instantiate(foot, home - Vector3.up * Over, homeTurn, HcMoon.Instance.transform);
                g.transform.localScale = Vector3.one * Large;
                foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
                {
                    r.gameObject.layer = 0;
                    var c = r.gameObject.AddComponent<BoxCollider>();
                    c.gameObject.layer = 8;
                    c.tag = "Rock";
                }
            }
        }

        protected override void Built()
        {
            water = model.Find("Water").GetComponent<Renderer>();
            if (isLungDocked)
            {
                latest = this;
            }
            block = new MaterialPropertyBlock();
            disconnectSFX = HcMoon.Instance != null ? HcMoon.Instance.Clip("idol_lift") ?? disconnectSFX : disconnectSFX;
            removeFromMachineSFX = HcMoon.Instance != null ? HcMoon.Instance.Clip("stone_groan") ?? removeFromMachineSFX : removeFromMachineSFX;
        }

        protected override void Taken()
        {
        }

        public override void Update()
        {
            base.Update();
            if (water == null)
            {
                return;
            }
            // the small sea has the height of the real one. Far from it, it stays as it was and slowly goes dark
            bool near = HcMoon.Instance != null;
            if (near)
            {
                float want = Mathf.Lerp(-0.55f, 0.70f, Mathf.InverseLerp(HcMoon.Low, HcMoon.High, HcMoon.SeaLevel));
                level = Mathf.MoveTowards(level, want, Time.deltaTime * 0.25f);
            }
            alive = Mathf.MoveTowards(alive, near ? 1f : 0.35f, Time.deltaTime / 8f);
            Shader.SetGlobalVector("_DpTime", new Vector4(Time.time, 0f, 0f, 0f));
            block.SetFloat(LevelId, level);
            block.SetFloat(OnId, alive);
            water.SetPropertyBlock(block);
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (model == null)
            {
                return;
            }
            if (!isHeld && !isLungDocked && AtHome)
            {
                // put down next to its foot it stands in it again, and that is where it is picked up
                if (hasHitGround && transform.parent != null)
                {
                    transform.SetPositionAndRotation(home, homeTurn);
                    startFallingPosition = targetFloorPosition = transform.localPosition;
                }
                model.localScale = Vector3.one * Size;
                model.SetPositionAndRotation(home, homeTurn);
            }
            else
            {
                Hold();
            }
            Lamp(alive, new Vector3(0f, 0.10f, 0.95f));
        }

        protected override string Tell() => $"small sea {level:0.00} (sea {HcMoon.SeaLevel:0.00}) home {hasHome}/{AtHome} away {Away}";
    }
}
