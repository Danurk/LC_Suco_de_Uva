using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// O que dá para levar da ilha, cada um com o seu preço:
    /// o ídolo do altar vale muito, os olhos dele brilham mais quanto mais perto, a pé, está a pedra das marés lá embaixo (TideWay), mas quem o leva chama mais a Sombra;
    /// as pérolas da lagoa brilham mais quanto mais perto a Sombra está, mas quem leva uma a atrai mais.
    /// </summary>
    internal class HcRelic : PhysicsProp
    {
        private sealed class Kind
        {
            public string Id, Name;
            public bool Idol;
            public float Weight, Lure;
            public int Min, Max;
            public Vector3 Box;
            public Item Def;
        }

        private static readonly Kind IdolKind = new Kind { Id = "TideIdol", Name = "Tide idol", Idol = true, Weight = 1.32f, Lure = 1.35f, Min = 170, Max = 240, Box = new Vector3(0.5f, 0.72f, 0.5f) };
        private static readonly Kind PearlKind = new Kind { Id = "MoonPearl", Name = "Moon pearl", Weight = 1.05f, Lure = 1.6f, Min = 85, Max = 135, Box = new Vector3(0.3f, 0.3f, 0.3f) };
        private static readonly Kind[] Kinds = { IdolKind, PearlKind };

        public static HcRelic Idol { get; private set; }
        public static bool IdolSpawned { get; private set; }

        private static Mesh idolMesh;
        private static Material stone, eye, pearl;

        private Kind kind;
        private Material glow;
        private float shine, breath;

        public static void Register()
        {
            foreach (var k in Kinds)
            {
                var prefab = ShipSave.CreateItemPrefab("BowserMod." + k.Id);
                prefab.layer = 6;
                prefab.tag = "PhysicsProp";
                var box = prefab.AddComponent<BoxCollider>();
                box.size = k.Box;
                box.center = new Vector3(0f, k.Box.y / 2f, 0f);

                var item = ScriptableObject.CreateInstance<Item>();
                item.name = "BowserMod." + k.Id;
                item.itemName = k.Name;
                item.isScrap = true;
                item.weight = k.Weight;
                item.twoHanded = k.Idol;
                item.itemSpawnsOnGround = false;
                item.minValue = 1;
                item.maxValue = 2;
                item.spawnPrefab = prefab;
                item.meshVariants = new Mesh[0];
                item.materialVariants = new Material[0];
                item.toolTips = new string[0];
                item.canBeInspected = false;
                item.restingRotation = Vector3.zero;
                item.verticalOffset = 0.01f;
                item.highestSalePercentage = 80;
                k.Def = item;

                var scrap = prefab.AddComponent<HcRelic>();
                scrap.itemProperties = item;
                scrap.grabbable = true;
                scrap.grabbableToEnemies = false;

                ScanNode.Create(prefab.transform, new Vector3(0f, k.Box.y / 2f, 0f), k.Name, "Value: ???", 2, 1, 13);
                LethalLib.Modules.Items.RegisterItem(item);
            }
        }

        /// <summary>Host, no pouso: o ídolo no altar e algumas pérolas no fundo da lagoa.</summary>
        public static void HostSpawn(HcMoon moon)
        {
            Idol = null;
            IdolSpawned = false;
            var rm = RoundManager.Instance;
            if (!Net.IsHost || rm == null)
            {
                return;
            }
            var rnd = new System.Random(StartOfRound.Instance.randomMapSeed + 1130);
            Idol = Spawn(IdolKind, moon.At("HC_Idol").position, 90f, rnd);
            IdolSpawned = Idol != null;
            int want = rnd.Next(2, 5), done = 0;
            for (int i = 0; i < 200 && done < want; i++)
            {
                var at = new Vector3(Mathf.Lerp(-118f, -58f, (float)rnd.NextDouble()), 5f, Mathf.Lerp(-70f, 48f, (float)rnd.NextDouble()));
                if (Mathf.Abs(at.z + 11f) < 9f || !Physics.Raycast(at, Vector3.down, out var hit, 20f, 1 << 8, QueryTriggerInteraction.Ignore)
                    || hit.point.y > -5.6f || hit.point.y < -7.4f || hit.collider.CompareTag("Rock"))
                {
                    continue;
                }
                Spawn(PearlKind, hit.point, rnd.Next(0, 360), rnd);
                done++;
            }
            Plugin.Log.LogInfo($"Halcyon: idol {(IdolSpawned ? "on the altar" : "MISSING")}, {done} pearls in the lagoon.");
        }

        private static HcRelic Spawn(Kind k, Vector3 at, float yaw, System.Random rnd)
        {
            var go = Instantiate(k.Def.spawnPrefab, at + Vector3.up * k.Def.verticalOffset, Quaternion.Euler(0f, yaw, 0f), RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<HcRelic>();
            g.fallTime = 1f;
            g.hasHitGround = true;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            ScrapValue.HostSet(net, rnd.Next(k.Min, k.Max + 1));
            return g;
        }

        /// <summary>Quanto o que a pessoa carrega atrai a Sombra (1 = nada).</summary>
        public static float Lure(PlayerControllerB p)
        {
            float lure = 1f;
            if (p == null || p.ItemSlots == null)
            {
                return lure;
            }
            foreach (var item in p.ItemSlots)
            {
                if (item is HcRelic relic)
                {
                    lure *= Midas.MidasGold.Sheet(relic) == IdolKind.Def ? IdolKind.Lure : PearlKind.Lure;
                }
            }
            return Mathf.Min(lure, 3f);
        }

        private void Awake()
        {
            ShipSave.Unhide(gameObject);
            if (GetComponent<AudioSource>() == null)
            {
                ModAudio.AddSource(gameObject, 2f, 25f);
            }
        }

        public override void Start()
        {
            kind = Kinds.FirstOrDefault(k => k.Def == Midas.MidasGold.Sheet(this)) ?? PearlKind;
            BowserRewards.FillFromVanilla(itemProperties, kind.Idol ? "Large axle" : "Golden cup");
            if (kind.Idol)
            {
                PaperHold.Copy(itemProperties, kind.Name);
            }
            var src = GetComponent<AudioSource>();
            if (src != null && src.outputAudioMixerGroup == null)
            {
                src.outputAudioMixerGroup = ModAudio.MixerGroup;
            }
            base.Start();
            BuildModel();
        }

        public override void Update()
        {
            base.Update();
            if (glow == null)
            {
                return;
            }
            // brilho devagar, sem piscar. A pérola: a Sombra está perto. O ídolo: a pedra das marés está perto
            float near = kind.Idol ? isInShipRoom ? 0f : TideWay.Nearness(transform.position) : HcShadow.Instance != null ? HcShadow.Instance.PresenceAt(transform.position) : 0f;
            shine = Mathf.MoveTowards(shine, Mathf.Clamp01(near), Time.deltaTime * 0.35f);
            breath += Time.deltaTime * (kind.Idol ? Mathf.Lerp(0.8f, 2.8f, shine) : 1.4f);
            float breathe = 1f + 0.18f * Mathf.Sin(breath);
            var rest = kind.Idol ? new Color(0.02f, 0.10f, 0.12f) : new Color(0.62f, 0.80f, 0.86f);
            var full = kind.Idol ? new Color(0.5f, 6f, 7f) : new Color(2.2f, 7.5f, 9f);
            if (!kind.Idol && Midas.MidasGold.IsGold(this))
            {
                // all of it is light, which the gold leaves alone: a golden pearl shines golden
                rest = new Color(0.95f, 0.62f, 0.16f);
                full = new Color(9f, 5.4f, 1.2f);
            }
            glow.SetColor("_UnlitColor", Color.Lerp(rest, full * breathe, shine));
        }

        // ------------------------------------------------------------------ modelos

        /// <summary>The idol is carried upright with its face to whoever carries it: its eyes are what they go by. As the game holds it, it would lie across half the view.</summary>
        internal static Vector3 HeldAt = new Vector3(0.46f, -0.32f, 0.50f), HeldTurn = new Vector3(-6f, 212f, 0f), OtherAt = new Vector3(0f, -0.20f, 0.16f);
        internal static float HeldScale = 0.6f;

        private Transform body;

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (body == null)
            {
                return;
            }
            if (!isHeld || playerHeldBy == null)
            {
                body.localScale = Vector3.one;
                body.localPosition = Vector3.zero;
                body.localRotation = Quaternion.identity;
                return;
            }
            bool mine = playerHeldBy == PlayerWarp.Local;
            var frame = mine ? playerHeldBy.gameplayCamera.transform.rotation : playerHeldBy.transform.rotation;
            body.localScale = Vector3.one * HeldScale;
            body.SetPositionAndRotation(transform.position + frame * (mine ? HeldAt : OtherAt), frame * Quaternion.Euler(HeldTurn));
        }

        internal string Glow => kind != null && kind.Idol ? $"idol eyes {shine:0.00} at {transform.position:0}" : null;

        private void BuildModel()
        {
            if (stone == null)
            {
                stone = MaterialFactory.CreateLit("HcIdolStone", null, new Color(0.15f, 0.24f, 0.21f), "OPAQUE", 0.5f, false);
                stone.SetFloat("_Smoothness", 0.55f);
            }
            if (kind.Idol)
            {
                glow = MaterialFactory.CreateUnlitCutout("HcIdolEye", null);
                body = new GameObject("Body").transform;
                body.SetParent(transform, false);
                Part(IdolMesh(), Vector3.zero, Vector3.one, stone);
                foreach (int s in new[] { -1, 1 })
                {
                    Part(Sphere(), new Vector3(s * 0.085f, 0.475f, 0.135f), Vector3.one * 0.07f, glow);
                }
            }
            else
            {
                glow = MaterialFactory.CreateUnlitCutout("HcPearl", null);
                Part(Sphere(), new Vector3(0f, 0.13f, 0f), Vector3.one * 0.26f, glow);
            }
        }

        private static Mesh sphere;

        private static Mesh Sphere()
        {
            if (sphere == null)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sphere = g.GetComponent<MeshFilter>().sharedMesh;
                Destroy(g);
            }
            return sphere;
        }

        private void Part(Mesh mesh, Vector3 at, Vector3 scale, Material mat)
        {
            var g = new GameObject("Model");
            g.transform.SetParent(body != null ? body : transform, false);
            g.transform.localPosition = at;
            g.transform.localScale = scale;
            g.layer = gameObject.layer;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        /// <summary>Uma cabeça comprida de pedra: olhos fundos e redondos, boca aberta em círculo, testa alta.</summary>
        private static Mesh IdolMesh()
        {
            if (idolMesh != null)
            {
                return idolMesh;
            }
            const int around = 72, up = 64;
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int j = 0; j <= up; j++)
            {
                float h = (float)j / up;
                // perfil: base larga, pescoço, rosto, topo arredondado
                float body = Mathf.Lerp(0.20f, 0.15f, Mathf.SmoothStep(0f, 1f, h / 0.18f));
                body += 0.05f * Mathf.Exp(-Mathf.Pow((h - 0.62f) / 0.26f, 2f));
                body *= Mathf.Sqrt(Mathf.Clamp01(1f - Mathf.Pow(Mathf.InverseLerp(0.80f, 1f, h), 2f)));
                for (int i = 0; i <= around; i++)
                {
                    float a = i * Mathf.PI * 2f / around;
                    float x = Mathf.Sin(a), z = Mathf.Cos(a);
                    float r = body * (1f + 0.07f * Mathf.Cos(4f * a));
                    if (z > 0f)
                    {
                        float px = x * r, y = h * 0.72f;
                        float Hole(float cx, float cy, float s) => Mathf.Exp(-Mathf.Pow(((px - cx) * (px - cx) + (y - cy) * (y - cy)) / (s * s), 2f));
                        r -= 0.062f * Mathf.Max(Hole(0.085f, 0.475f, 0.058f), Hole(-0.085f, 0.475f, 0.058f));
                        r -= 0.085f * Hole(0f, 0.285f, 0.052f);
                        // nariz e sobrancelha
                        r += 0.030f * Mathf.Exp(-Mathf.Pow(px / 0.024f, 2f)) * Mathf.SmoothStep(0f, 1f, (y - 0.345f) / 0.03f) * (1f - Mathf.SmoothStep(0f, 1f, (y - 0.50f) / 0.05f));
                        r += 0.020f * Mathf.Exp(-Mathf.Pow((y - 0.555f) / 0.018f, 2f)) * Mathf.Clamp01(1f - Mathf.Abs(px) / 0.17f);
                    }
                    // faixas gravadas na base
                    r -= 0.008f * (Mathf.Abs(h - 0.10f) < 0.012f || Mathf.Abs(h - 0.17f) < 0.012f ? 1f : 0f);
                    v.Add(new Vector3(x * r, h * 0.72f, z * r));
                }
            }
            for (int j = 0; j < up; j++)
            {
                for (int i = 0; i < around; i++)
                {
                    int q = j * (around + 1) + i;
                    t.AddRange(new[] { q, q + 1, q + around + 1, q + 1, q + around + 2, q + around + 1 });
                }
            }
            idolMesh = new Mesh { name = "HcTideIdol" };
            idolMesh.SetVertices(v);
            idolMesh.SetTriangles(t, 0);
            idolMesh.RecalculateNormals();
            idolMesh.RecalculateBounds();
            idolMesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return idolMesh;
        }
    }
}
