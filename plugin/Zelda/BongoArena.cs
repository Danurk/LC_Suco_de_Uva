using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Zelda
{
    /// <summary>
    /// A sala do Bongo Bongo (cena HAKAdan_bs do OoT) longe de tudo, em Oot.Origin: as salas e a colisão da cena, o
    /// tambor (Bg_Sst_Floor: treme e joga para cima quem está nele quando uma mão bate), luzes fracas por cima e o
    /// escuro em volta. Quem cai do tambor volta para ele com dano (o "void out" do OoT). Entra-se pelo buraco escuro
    /// na facility (BongoPit); sai-se pelo portal azul que aparece quando o Bongo morre (como no jogo).
    /// </summary>
    internal sealed class BongoArena : MonoBehaviour
    {
        public static BongoArena Instance;

        private const int LayerRoom = 8;
        private static readonly Vector3 RoomCenter = new Vector3(-50f, 0f, 0f);

        public BongoBoss Boss { get; private set; }
        public bool Cleared { get; private set; }

        private Transform drumVisual;
        private float drumAmp;
        private int drumPhase;
        private float drumClock;
        private GameObject warp;
        private bool localInArena;
        private float lastVoid;

        public static void Register()
        {
            Net.On("BgDrum", (s, r) => Instance?.OnDrumHit());
            Net.On("BgClear", (s, r) =>
            {
                r.ReadValueSafe(out bool cleared);
                Instance?.SetCleared(cleared);
            });
            BongoBoss.Register();
            BongoPit.Register();
        }

        public static void Create()
        {
            if (Instance != null || !ModAssets.TryLoad() || ModAssets.BongoArena == null)
            {
                return;
            }
            var go = new GameObject("BowserMod.BongoArena");
            Instance = go.AddComponent<BongoArena>();
            Instance.Build();
        }

        private void Build()
        {
            var arena = ModAssets.BongoArena.Spawn(Oot.Origin, Quaternion.identity, 1f, transform);
            AddCollision(arena);
            var drum = ModAssets.BongoDrum.Spawn(Oot.ToWorld(RoomCenter), Quaternion.identity, 1f, transform);
            AddCollision(drum);
            var r = drum.GetComponentInChildren<MeshRenderer>();
            drumVisual = r != null ? r.transform : null;

            // o escuro embaixo do tambor: um chão preto no lugar do chão da cena (y -100)
            var floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(floor.GetComponent<Collider>());
            floor.name = "BongoVoid";
            floor.transform.SetParent(transform, false);
            floor.transform.position = Oot.ToWorld(new Vector3(-50f, -98f, -160f));
            floor.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            floor.transform.localScale = new Vector3(80f, 80f, 1f);
            var black = MaterialFactory.CreateUnlitOpaque("BongoVoid", null);
            black.SetColor("_UnlitColor", Color.black);
            floor.GetComponent<MeshRenderer>().sharedMaterial = black;

            float k = ModConfig.BongoLightIntensity.Value;
            AddLight(new Vector3(-50f, 900f, 0f), new Color(0.75f, 0.7f, 1f), 26000f * k, 45f, spot: true);
            for (int i = 0; i < 4; i++)
            {
                float a = (i + 0.5f) * Mathf.PI / 2f;
                AddLight(new Vector3(-50f + Mathf.Sin(a) * 500f, 300f, Mathf.Cos(a) * 500f), new Color(0.55f, 0.45f, 0.9f), 2500f * k, 22f, spot: false);
            }
            Boss = BongoBoss.Create(transform);
            Plugin.Log.LogInfo($"Bongo Bongo arena built at {Oot.Origin}.");
        }

        private void AddCollision(GameObject model)
        {
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.GetComponent<Renderer>() != null || !mf.sharedMesh.name.StartsWith("col_"))
                {
                    continue;
                }
                var col = mf.gameObject.AddComponent<MeshCollider>();
                col.sharedMesh = mf.sharedMesh;
                mf.gameObject.layer = LayerRoom;
                mf.gameObject.tag = SurfaceTags.Stone();
            }
        }

        private void AddLight(Vector3 ootPos, Color color, float lumen, float range, bool spot)
        {
            var go = new GameObject("BowserMod.BongoLight");
            go.transform.SetParent(transform, false);
            go.transform.position = Oot.ToWorld(ootPos);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var hd = go.AddHDLight(spot ? HDLightTypeAndShape.ConeSpot : HDLightTypeAndShape.Point);
            if (spot)
            {
                hd.SetSpotAngle(70f);
            }
            hd.SetColor(color);
            hd.SetIntensity(lumen, LightUnit.Lumen);
            hd.SetRange(range);
            hd.affectsVolumetric = false;
        }

        // ------------------------------------------------------------------
        // Onde fica
        // ------------------------------------------------------------------

        public static bool IsInArena(Vector3 world)
        {
            var o = Oot.ToOot(world);
            return o.x > -1400f && o.x < 1300f && o.z > -1500f && o.z < 1250f && o.y > -600f && o.y < 2500f;
        }

        public static bool LocalInArena()
        {
            var p = PlayerWarp.Local;
            return p != null && !p.isPlayerDead && IsInArena(p.transform.position);
        }

        /// <summary>Quem cai no buraco: no tambor, perto da borda do lado oposto à cabeça, olhando para o centro.</summary>
        public static void EnterLocal()
        {
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || Instance == null)
            {
                return;
            }
            float a = Random.Range(-0.6f, 0.6f);
            var o = RoomCenter + new Vector3(Mathf.Sin(a) * 380f, 6f, Mathf.Cos(a) * 380f);
            float yaw = Oot.Deg(Oot.Yaw(o, RoomCenter));
            PlayerWarp.WarpLocal(Oot.ToWorld(o), -yaw, toArena: true, inside: true);
            ModAudio.Play2D("oot_bongo_land", 0.7f, 0.15f);
        }

        private static bool softLanding;

        /// <summary>
        /// Caiu pelo buraco (o portal): continua a queda acima do tambor, no ponto correspondente. Como o Link na
        /// entrada do OoT, a queda longa não machuca.
        /// </summary>
        public static void EnterFromPit(Vector3 world, float yaw)
        {
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || Instance == null)
            {
                return;
            }
            float fall = p.fallValue, fallUncapped = p.fallValueUncapped;
            PlayerWarp.WarpLocal(world, yaw, toArena: true, inside: true);
            p.fallValue = fall;
            p.fallValueUncapped = fallUncapped;
            softLanding = true;
            Plugin.Log.LogInfo("Local player fell through the Bongo Bongo pit.");
        }

        public void LeaveLocal()
        {
            BongoBoss.ReleaseLocal();
            if (BongoPit.TryGetReturnPoint(out var pos, out float yaw))
            {
                PlayerWarp.WarpLocal(pos, yaw, toArena: false, inside: true);
            }
            else
            {
                World.Hints.Note("The warp is blocked");
            }
        }

        // ------------------------------------------------------------------
        // Tambor
        // ------------------------------------------------------------------

        /// <summary>Host: BONGOFLOOR_HIT (a mão direita bateu).</summary>
        public static void HostDrumHit() => Net.ToAll("BgDrum", w => { });

        private void OnDrumHit()
        {
            drumAmp = 80f;
            drumPhase = 28;
            var p = PlayerWarp.Local;
            float k = ModConfig.BongoDrumBounce.Value;
            if (p == null || p.isPlayerDead || k <= 0f || !LocalInArena() || !p.thisController.isGrounded)
            {
                return;
            }
            var o = Oot.ToOot(p.transform.position);
            float rim = 600f - Oot.DistXZ(o, RoomCenter);
            if (rim > 0f && Mathf.Abs(o.y) < 25f)
            {
                // velocity.y = 9 * min(rim, 350) / 350 unidades por quadro
                float v = 9f * Mathf.Min(rim, 350f) / 350f;
                p.externalForceAutoFade += Vector3.up * (v * 1.1f * k);
            }
        }

        private void UpdateDrum()
        {
            drumClock += Time.deltaTime;
            while (drumClock >= Oot.Frame)
            {
                drumClock -= Oot.Frame;
                Oot.StepToF(ref drumAmp, 0f, 5f);
                if (drumPhase != 0)
                {
                    drumPhase--;
                }
            }
            if (drumVisual != null)
            {
                float h = Mathf.Sin(drumPhase * (Mathf.PI / 2f)) * -drumAmp;
                drumVisual.localScale = new Vector3(1f, Mathf.Max(0.001f, h * -0.0025f), 1f);
            }
        }

        // ------------------------------------------------------------------
        // Fim da luta
        // ------------------------------------------------------------------

        /// <summary>Host: o Bongo derreteu. Portal azul no centro e o Heart Container no chão.</summary>
        public static void HostCleared(Vector3 heartWorld)
        {
            Net.ToAll("BgClear", w => w.WriteValueSafe(true));
            Items.HeartContainerItem.HostSpawn(heartWorld + Vector3.up * 0.3f);
        }

        private void SetCleared(bool cleared)
        {
            Cleared = cleared;
            UpdateWarp();
            if (cleared)
            {
                BongoPit.SealCurrent();
            }
        }

        private void UpdateWarp()
        {
            bool show = Cleared || ModConfig.BongoExitBeforeDefeat.Value;
            if (show && warp == null)
            {
                warp = BlueWarp.Create(Oot.ToWorld(RoomCenter + new Vector3(0f, 1f, 0f)), transform);
                if (Cleared && LocalInArena())
                {
                    World.Hints.Tip("Bongo Bongo", "The blue warp will take you back to the facility.");
                }
            }
            else if (!show && warp != null)
            {
                // os materiais do portal azul são criados a cada vitória: vão junto
                foreach (var r in warp.GetComponentsInChildren<Renderer>(true))
                {
                    Destroy(r.sharedMaterial);
                }
                Destroy(warp);
                warp = null;
            }
        }

        public void ResetForNewRound()
        {
            Cleared = false;
            UpdateWarp();
            Boss?.ResetAll();
        }

        // ------------------------------------------------------------------
        // Laço
        // ------------------------------------------------------------------

        private void Update()
        {
            UpdateDrum();
            HandleDebugKeys();
            var p = PlayerWarp.Local;
            bool was = localInArena;
            localInArena = LocalInArena();
            if (was && !localInArena)
            {
                BongoBoss.ReleaseLocal();
            }
            if (!localInArena)
            {
                softLanding = false;
                return;
            }
            if (softLanding)
            {
                // abaixo de -35 o jogo tira vida ao pousar: a queda pelo buraco nunca chega lá
                p.fallValueUncapped = Mathf.Max(p.fallValueUncapped, -30f);
                if (p.thisController.isGrounded && Oot.ToOot(p.transform.position).y < 60f)
                {
                    softLanding = false;
                    ModAudio.Play2D("oot_bongo_land", 0.7f, 0.15f);
                }
            }
            // caiu do tambor no escuro: volta com dano (void out)
            var o = Oot.ToOot(p.transform.position);
            if (o.y < -60f && Time.time - lastVoid > 1f)
            {
                lastVoid = Time.time;
                float a = Mathf.Atan2(o.x - RoomCenter.x, o.z - RoomCenter.z);
                var back = RoomCenter + new Vector3(Mathf.Sin(a) * 450f, 6f, Mathf.Cos(a) * 450f);
                PlayerWarp.WarpLocal(Oot.ToWorld(back), -Oot.Deg(Oot.Yaw(back, RoomCenter)), toArena: true, inside: true);
                p.DamagePlayer(Mathf.Max(0, ModConfig.BongoFallDamage.Value), causeOfDeath: CauseOfDeath.Gravity);
            }
            if (warp != null && Vector3.Distance(p.transform.position, warp.transform.position) < 1.6f)
            {
                LeaveLocal();
            }
        }

        private void HandleDebugKeys()
        {
            var kb = Keyboard.current;
            var p = PlayerWarp.Local;
            if (!ModConfig.DebugKeys.Value || kb == null || p == null || p.isTypingChat || p.inTerminalMenu || !kb.shiftKey.isPressed)
            {
                return;
            }
            if (kb.f10Key.wasPressedThisFrame && !p.isPlayerDead && !StartOfRound.Instance.inShipPhase)
            {
                // Shift+F10: direto para o Bongo Bongo (de novo: volta)
                if (LocalInArena())
                {
                    LeaveLocal();
                }
                else
                {
                    EnterLocal();
                }
            }
            if (kb.f9Key.wasPressedThisFrame && Net.IsHost)
            {
                // Shift+F9: o buraco 3 m à frente
                var flat = p.transform.forward;
                flat.y = 0f;
                var at = p.transform.position + flat.normalized * 3f;
                if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                        QueryTriggerInteraction.Ignore))
                {
                    at = hit.point;
                }
                BongoPit.HostSpawnAt(at);
            }
            if (kb.f11Key.wasPressedThisFrame && Net.IsHost)
            {
                // Shift+F11: Bongo do começo (e some o portal)
                Net.ToAll("BgClear", w => w.WriteValueSafe(false));
                Boss?.ResetAll();
                HUDManager.Instance.DisplayTip("BowserMod", "Bongo Bongo reset.");
            }
        }
    }

    /// <summary>O portal azul (Door_Warp1): coluna de luz azul que gira devagar no centro do tambor.</summary>
    internal static class BlueWarp
    {
        public static GameObject Create(Vector3 at, Transform parent)
        {
            var root = new GameObject("BongoBlueWarp");
            root.transform.SetParent(parent, false);
            root.transform.position = at;
            var col = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(col.GetComponent<Collider>());
            col.transform.SetParent(root.transform, false);
            col.transform.localPosition = new Vector3(0f, 2.5f, 0f);
            col.transform.localScale = new Vector3(2.4f, 2.5f, 2.4f);
            col.GetComponent<MeshRenderer>().sharedMaterial = MaterialFactory.CreateUnlitTransparent("BlueWarp", null, new Color(0.3f, 0.55f, 1f, 0.35f), true);
            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(disc.GetComponent<Collider>());
            disc.transform.SetParent(root.transform, false);
            disc.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            disc.transform.localScale = new Vector3(3.2f, 0.02f, 3.2f);
            disc.GetComponent<MeshRenderer>().sharedMaterial = MaterialFactory.CreateUnlitTransparent("BlueWarpDisc", null, new Color(0.4f, 0.7f, 1f, 0.6f), true);
            var light = new GameObject("Light");
            light.transform.SetParent(root.transform, false);
            light.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            var hd = light.AddHDLight(HDLightTypeAndShape.Point);
            hd.SetColor(new Color(0.4f, 0.6f, 1f));
            hd.SetIntensity(3000f, LightUnit.Lumen);
            hd.SetRange(14f);
            hd.affectsVolumetric = false;
            ScanNode.Create(root.transform, new Vector3(0f, 1.5f, 0f), "Blue Warp", "Back to the facility", ScanNode.Info, 1, 40);
            return root;
        }
    }
}
