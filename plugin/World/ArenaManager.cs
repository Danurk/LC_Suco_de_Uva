using System.Collections;
using System.Collections.Generic;
using BowserMod.Assets;
using BowserMod.Boss;
using GameNetcodeStuff;
using Newtonsoft.Json.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.World
{
    /// <summary>
    /// A arena do Bowser, montada longe do mapa. Existe uma por cliente, criada quando a partida
    /// carrega; o host escolhe a luta (Dark World, Fire Sea ou Sky) a cada lua e avisa todos.
    /// </summary>
    internal class ArenaManager : MonoBehaviour
    {
        public static ArenaManager Instance;

        private const int LayerRoom = 8;

        /// <summary>Tempo "descendo" no cano antes de sair na facility (a parte forte do som de entrar).</summary>
        private const float PipeEnterSeconds = 0.75f;

        /// <summary>Em m/s, por seno da inclinação: quanto a plataforma do Fire Sea empurra ladeira abaixo.</summary>
        private const float TiltSlide = 6f;

        public BowserController Bowser;
        public readonly List<BowserMine> Mines = new List<BowserMine>();
        public readonly List<FallingPlatform> SkyPlatforms = new List<FallingPlatform>();

        public BowserStage Stage { get; private set; } = BowserStage.DarkWorld;
        public StageInfo Info => StageInfo.Get(Stage);

        /// <summary>A plataforma que inclina do Fire Sea (null nas outras lutas).</summary>
        public Transform TiltPlatform { get; private set; }

        private readonly Dictionary<Collider, string> surfaces = new Dictionary<Collider, string>();
        private GameObject content;
        private WarpPipe edgePipe;
        private WarpPipe centerPipe;
        private AudioSource tiltAudio;
        private Quaternion lastTilt = Quaternion.identity;
        private bool localAliveInArena;
        private bool leavingThroughPipe;
        private float lastLavaBurn;

        public static void Register()
        {
            Net.On("Stage", (s, r) =>
            {
                r.ReadValueSafe(out byte stage);
                r.ReadValueSafe(out bool reset);
                Instance?.SetStage((BowserStage)stage, reset);
            });
        }

        public static void Create()
        {
            if (Instance != null || !ModAssets.TryLoad())
            {
                return;
            }
            var go = new GameObject("BowserMod.Arena");
            Instance = go.AddComponent<ArenaManager>();
            Instance.Build();
            go.AddComponent<ArenaMusic>();
        }

        /// <summary>Host: escolhe a luta desta lua e manda para todos.</summary>
        public static void HostChooseStage()
        {
            if (Net.IsHost)
            {
                HostSetStage(StageInfo.ForCurrentMoon(), reset: false);
            }
        }

        public static void HostSetStage(BowserStage stage, bool reset)
        {
            byte s = (byte)stage;
            Net.ToAll("Stage", w =>
            {
                w.WriteValueSafe(s);
                w.WriteValueSafe(reset);
            });
        }

        public void SetStage(BowserStage stage, bool reset)
        {
            if (stage != Stage || content == null)
            {
                Stage = stage;
                Build();
                Plugin.Log.LogInfo($"Fight for this moon: {Info.Title}.");
            }
            else if (reset)
            {
                ResetForNewRound();
            }
        }

        // ------------------------------------------------------------------
        // Montagem
        // ------------------------------------------------------------------

        private void Build()
        {
            if (content != null)
            {
                Destroy(content);
            }
            Mines.Clear();
            SkyPlatforms.Clear();
            surfaces.Clear();
            edgePipe = centerPipe = null;
            TiltPlatform = null;
            Bowser = null;

            var info = Info;
            Sm64Space.ArenaFloorY = info.FloorY;
            content = new GameObject("BowserMod.ArenaContent." + Stage);
            content.transform.SetParent(transform, false);

            var arena = ModAssets.Arenas[info.ArenaModel].Spawn(Sm64Space.ArenaOrigin, Quaternion.identity, Sm64Space.ModelScale, content.transform);
            AddCollision(arena);

            if (Stage == BowserStage.FireSea)
            {
                // bhvTiltingBowserLavaPlatform: objeto na origem, gira em torno dela
                var platform = ModAssets.FireSeaPlatform.Spawn(Sm64Space.ArenaOrigin, Quaternion.identity, Sm64Space.ModelScale, content.transform);
                var body = platform.AddComponent<Rigidbody>();
                body.isKinematic = true;
                AddCollision(platform);
                TiltPlatform = platform.transform;
                tiltAudio = ModAudio.AddSource(platform, 10f, 110f);
                tiltAudio.loop = true;
                tiltAudio.clip = ModAudio.Clip("platform_tilt");
            }
            else if (Stage == BowserStage.Sky)
            {
                for (int i = 0; i < ModAssets.SkyPlatforms.Length; i++)
                {
                    var piece = ModAssets.SkyPlatforms[i].Spawn(Sm64Space.ArenaOrigin, Quaternion.identity, Sm64Space.ModelScale, content.transform);
                    AddCollision(piece);
                    SkyPlatforms.Add(FallingPlatform.Attach(piece, i + 1));
                }
            }

            var meta = ModAssets.ArenaMeta[info.ArenaModel];
            Vector3 home = new Vector3(0f, info.FloorY, -1000f);
            foreach (JObject sp in (JArray)meta["special_objects"])
            {
                string preset = (string)sp["preset"];
                var pos = ModAssets.SpecialPosition(sp);
                if (preset == "special_level_geo_03")
                {
                    // MODEL_LEVEL_GEOMETRY_03 é a esfera amarela no Dark World e o suporte da bomba no Sky
                    if (Stage == BowserStage.Sky)
                    {
                        ModAssets.BombStand.Spawn(Sm64Space.ToWorld(pos), Quaternion.identity, Sm64Space.ModelScale, content.transform);
                    }
                    else
                    {
                        var sphere = ModAssets.YellowSphere.Spawn(Sm64Space.ToWorld(pos), Quaternion.identity, Sm64Space.ModelScale, content.transform);
                        Billboard.AddTo(sphere.transform);
                    }
                }
                else if (preset == "special_mine")
                {
                    Mines.Add(BowserMine.Create(pos, content.transform, Mines.Count));
                }
                else if (preset == "special_bowser")
                {
                    home = pos;
                }
            }
            // nas outras lutas as bombas são objetos do script da fase (vêm no .json do exportador)
            if (meta["mines_sm64"] is JArray mines)
            {
                foreach (JArray m in mines)
                {
                    Mines.Add(BowserMine.Create(new Vector3((float)m[0], (float)m[1], (float)m[2]), content.transform, Mines.Count));
                }
            }

            Bowser = BowserController.Create(home, Stage, content.transform);
            AddLights(info);
            ResetForNewRound();
            Plugin.Log.LogInfo($"Arena {info.Title} built at {Sm64Space.ArenaOrigin} ({Mines.Count} bombs).");
        }

        /// <summary>Colisão do SM64: chão e lava (o plano de morte não vira collider; cair dele mata antes).</summary>
        private void AddCollision(GameObject model)
        {
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.GetComponent<Renderer>() != null || !mf.sharedMesh.name.StartsWith("col_SURFACE_"))
                {
                    continue;
                }
                string type = mf.sharedMesh.name.Substring("col_SURFACE_".Length);
                if (type == "DEATH_PLANE")
                {
                    continue;
                }
                var col = mf.gameObject.AddComponent<MeshCollider>();
                col.sharedMesh = mf.sharedMesh;
                mf.gameObject.layer = LayerRoom;
                mf.gameObject.tag = SurfaceTags.Stone();
                surfaces[col] = type;
            }
        }

        private void AddLights(StageInfo info)
        {
            float k = ModConfig.ArenaLightIntensity.Value;
            AddLight(new Vector3(0f, info.FloorY + 1500f, 0f), info.LightColor, 60000f * k, 70f);
            for (int i = 0; i < 8; i++)
            {
                float a = i / 8f * Mathf.PI * 2f;
                var p = new Vector3(Mathf.Sin(a) * 2300f, info.FloorY + 600f, Mathf.Cos(a) * 2300f);
                AddLight(p, info.RimLightColor, 9000f * k, 30f);
            }
            if (Stage == BowserStage.FireSea)
            {
                // brilho da lava por baixo
                for (int i = 0; i < 4; i++)
                {
                    float a = (i + 0.5f) / 4f * Mathf.PI * 2f;
                    AddLight(new Vector3(Mathf.Sin(a) * 4200f, -700f, Mathf.Cos(a) * 4200f), new Color(1f, 0.35f, 0.05f), 30000f * k, 60f);
                }
            }
        }

        private void AddLight(Vector3 smPos, Color color, float lumen, float range)
        {
            var go = new GameObject("BowserMod.ArenaLight");
            go.transform.SetParent(content.transform, false);
            go.transform.position = Sm64Space.ToWorld(smPos);
            var hd = go.AddHDLight(HDLightTypeAndShape.Point);
            hd.SetColor(color);
            hd.SetIntensity(lumen, LightUnit.Lumen);
            hd.SetRange(range);
            hd.affectsVolumetric = false;
        }

        // ------------------------------------------------------------------
        // Estado da rodada
        // ------------------------------------------------------------------

        /// <summary>Volta tudo ao estado inicial: Bowser, bombas, plataformas e canos.</summary>
        public void ResetForNewRound()
        {
            SetTilt(Quaternion.identity);
            foreach (var piece in SkyPlatforms)
            {
                piece.ResetPiece();
            }
            foreach (var m in Mines)
            {
                m.ResetMine();
            }
            if (Bowser != null)
            {
                Bowser.ResetBowser();
            }
            SetCenterPipe(false);
            if (ModConfig.ExitPipeBeforeDefeat.Value && edgePipe == null)
            {
                edgePipe = CreateExitPipe(Info.EdgePipe, Sm64Space.YawToWorld(0x8000).eulerAngles.y);
            }
        }

        /// <summary>Cano de saída num ponto da arena; no Fire Sea fica preso na plataforma e inclina junto.</summary>
        private WarpPipe CreateExitPipe(Vector3 sm, float yaw)
        {
            var pipe = WarpPipe.Create(WarpPipe.Kind.ToFacility, Sm64Space.ToWorld(sm), yaw, Sm64Space.ModelScale, content.transform);
            if (TiltPlatform != null)
            {
                // a posição do SM64 é a da plataforma reta: prende com ela reta e devolve a inclinação
                var tilt = TiltPlatform.rotation;
                TiltPlatform.rotation = Quaternion.identity;
                pipe.transform.SetParent(TiltPlatform, true);
                TiltPlatform.rotation = tilt;
            }
            return pipe;
        }

        public void SetCenterPipe(bool visible)
        {
            if (visible && centerPipe == null)
            {
                centerPipe = CreateExitPipe(Info.CenterPipe, 0f);
            }
            else if (!visible && centerPipe != null)
            {
                Destroy(centerPipe.gameObject);
                centerPipe = null;
            }
        }

        /// <summary>
        /// Inclinação da plataforma do Fire Sea a partir dos ângulos do SM64. Com o espelho em X
        /// (SM64 -> Unity), pitch continua igual e roll troca de sinal; a ordem Z, X, Y é a mesma.
        /// </summary>
        public static Quaternion TiltFromSm64(int pitch, int roll) =>
            Quaternion.Euler((short)pitch / 65536f * 360f, 0f, -(short)roll / 65536f * 360f);

        public void SetTilt(Quaternion rotation)
        {
            if (TiltPlatform == null)
            {
                return;
            }
            TiltPlatform.rotation = rotation;
            // o som de plataforma pesada enquanto ela se mexe
            bool moving = Quaternion.Angle(rotation, lastTilt) > 0.01f;
            lastTilt = rotation;
            if (tiltAudio != null && tiltAudio.clip != null)
            {
                tiltAudio.volume = ModAudio.SfxVolume;
                if (moving && !tiltAudio.isPlaying)
                {
                    tiltAudio.Play();
                }
                else if (!moving && tiltAudio.isPlaying)
                {
                    tiltAudio.Stop();
                }
            }
        }

        public FallingPlatform PlatformOf(Collider col)
        {
            if (col == null)
            {
                return null;
            }
            foreach (var p in SkyPlatforms)
            {
                if (p.Owns(col))
                {
                    return p;
                }
            }
            return null;
        }

        public bool IsTiltPlatform(Collider col) => col != null && TiltPlatform != null && col.transform.IsChildOf(TiltPlatform);

        /// <summary>Tipo de superfície do SM64 de um collider da arena (DEFAULT para o resto, como os canos).</summary>
        public string SurfaceOf(Collider col) => col != null && surfaces.TryGetValue(col, out var t) ? t : "DEFAULT";

        /// <summary>find_floor: o chão abaixo de um ponto (unidades do SM64), na arena.</summary>
        public bool RaycastFloor(Vector3 sm, out float floorY, out Collider collider)
        {
            // find_floor procura o chão abaixo de y + 78
            var origin = Sm64Space.ToWorld(sm + Vector3.up * 78f);
            if (Physics.Raycast(origin, Vector3.down, out var hit, 9000f * Sm64Space.Scale, 1 << LayerRoom, QueryTriggerInteraction.Ignore))
            {
                floorY = Sm64Space.ToSm64(hit.point).y;
                collider = hit.collider;
                return true;
            }
            floorY = 0f;
            collider = null;
            return false;
        }

        // ------------------------------------------------------------------
        // Jogador local
        // ------------------------------------------------------------------

        public void EnterArena(WarpSound sound = WarpSound.None)
        {
            // como o Mario no começo da fase: do lado oposto ao Bowser, olhando para ele
            var info = Info;
            var sm = info.Spawn + new Vector3(Random.Range(-info.SpawnSpread, info.SpawnSpread), 30f,
                Random.Range(-info.SpawnSpread, info.SpawnSpread) * 0.4f);
            float yaw = Sm64Space.YawToWorld(0x8000).eulerAngles.y;
            PlayerWarp.WarpLocal(Sm64Space.ToWorld(sm), yaw, toArena: true, inside: true, sound);
        }

        /// <summary>Caiu pelo cano (o portal): continua a queda acima da arena, no ponto correspondente, sem dano.</summary>
        public void EnterFromPipe(Vector3 world, float yaw)
        {
            SoftLanding.WarpKeepingFall(world, yaw, toArena: true, inside: true);
            SoftLanding.Begin();
        }

        public void LeaveArena(WarpSound sound = WarpSound.EnterPipe | WarpSound.ExitPipe)
        {
            if ((sound & WarpSound.EnterPipe) != 0)
            {
                // como no SM64: primeiro entra no cano, depois sai do outro (sem um som em cima do outro)
                if (!leavingThroughPipe)
                {
                    StartCoroutine(LeaveThroughPipe(sound));
                }
                return;
            }
            WarpToFacility(sound, enterAlreadyPlayed: false);
        }

        private IEnumerator LeaveThroughPipe(WarpSound sound)
        {
            leavingThroughPipe = true;
            var p = PlayerWarp.Local;
            ModAudio.Play2D("pipe_enter");
            if (p != null)
            {
                p.disableMoveInput = true;
            }
            yield return new WaitForSeconds(PipeEnterSeconds);
            leavingThroughPipe = false;
            if (p == null)
            {
                yield break;
            }
            p.disableMoveInput = false;
            if (!p.isPlayerDead)
            {
                WarpToFacility(sound, enterAlreadyPlayed: true);
            }
        }

        private void WarpToFacility(WarpSound sound, bool enterAlreadyPlayed)
        {
            if (FacilityPipe.TryGetReturnPoint(out var pos, out float yaw, out bool inside))
            {
                // sai ao lado do cano da facility; ele não pega de novo logo em seguida
                WarpPipe.DisarmTrapFor(3f);
                if (inside)
                {
                    Pyre.PyMass.Open(ref pos, ref yaw);
                }
                if (!FacilityPipe.Exists)
                {
                    sound &= ~WarpSound.ExitPipe;
                }
                PlayerWarp.WarpLocal(pos, yaw, toArena: false, inside: inside, sound, enterAlreadyPlayed);
            }
            else
            {
                World.Hints.Note("The pipe is blocked");
            }
        }

        public static bool LocalPlayerInArena()
        {
            var p = PlayerWarp.Local;
            return p != null && !p.isPlayerDead && Sm64Space.IsInArena(p.transform.position);
        }

        /// <summary>Abaixo disso quem cai da arena morre (ou volta): no Fire Sea fica abaixo da lava.</summary>
        private float KillY => Stage == BowserStage.FireSea ? -1600f : Info.FloorY - 1500f;

        private void Update()
        {
            HandleDebugKeys();
            var p = PlayerWarp.Local;
            if (p != null && p.isPlayerDead && localAliveInArena)
            {
                // morreu na fase do Bowser: a risada do game over do SM64
                ModAudio.Play2D("bowser_laugh");
            }
            localAliveInArena = p != null && !p.isPlayerDead && Sm64Space.IsInArena(p.transform.position);
            if (!localAliveInArena)
            {
                return;
            }
            var sm = Sm64Space.ToSm64(p.transform.position);
            if (sm.y < KillY)
            {
                if (ModConfig.FallOff.Value == FallOffBehavior.ReturnToFacility)
                {
                    LeaveArena(WarpSound.ExitPipe);
                    p.DamagePlayer(20, causeOfDeath: CauseOfDeath.Gravity);
                }
                else
                {
                    p.KillPlayer(Vector3.zero, spawnBody: false, CauseOfDeath.Gravity);
                }
                return;
            }
            CheckLava(p);
        }

        /// <summary>Floor do jogador local na arena (raio curto para baixo a partir dos pés).</summary>
        private bool LocalFloor(PlayerControllerB p, out RaycastHit hit)
        {
            return Physics.Raycast(p.transform.position + Vector3.up * 0.3f, Vector3.down, out hit, 0.7f, 1 << LayerRoom,
                QueryTriggerInteraction.Ignore);
        }

        /// <summary>Lava do Fire Sea: como o Mario, queima e é jogado para cima, de volta para a plataforma.</summary>
        private void CheckLava(PlayerControllerB p)
        {
            if (Time.time - lastLavaBurn < 1f || !LocalFloor(p, out var hit) || SurfaceOf(hit.collider) != "BURNING")
            {
                return;
            }
            lastLavaBurn = Time.time;
            if (ModConfig.FallOff.Value == FallOffBehavior.ReturnToFacility)
            {
                // a lava fica muito abaixo da plataforma: com essa opção conta como cair da arena
                LeaveArena(WarpSound.ExitPipe);
                p.DamagePlayer(ModConfig.LavaDamage.Value, causeOfDeath: CauseOfDeath.Burning);
                return;
            }
            p.DamagePlayer(ModConfig.LavaDamage.Value, causeOfDeath: CauseOfDeath.Burning);
            var toCenter = Sm64Space.ArenaOrigin - p.transform.position;
            toCenter.y = 0f;
            p.externalForceAutoFade += toCenter.normalized * 9f + Vector3.up * 26f;
            if (ModConfig.MarioVoice.Value)
            {
                ModAudio.Play2D("mario_on_fire");
            }
        }

        /// <summary>
        /// Chamado antes de PlayerControllerB.Update (externalForces é zerado no fim dele):
        /// na plataforma inclinada do Fire Sea o jogador escorrega ladeira abaixo.
        /// </summary>
        public static void ApplyArenaForces(PlayerControllerB p)
        {
            var arena = Instance;
            if (arena == null || arena.TiltPlatform == null || !arena.localAliveInArena || p != PlayerWarp.Local
                || !arena.LocalFloor(p, out var hit) || !arena.IsTiltPlatform(hit.collider))
            {
                return;
            }
            var up = arena.TiltPlatform.up;
            float sin = Mathf.Sqrt(Mathf.Max(0f, 1f - up.y * up.y));
            if (sin < 0.05f)
            {
                return;
            }
            var downhill = Vector3.ProjectOnPlane(Vector3.down, up).normalized;
            p.externalForces += downhill * (TiltSlide * sin);
        }

        private void HandleDebugKeys()
        {
            var kb = Keyboard.current;
            var p = PlayerWarp.Local;
            if (!ModConfig.DebugKeys.Value || kb == null || p == null || p.isTypingChat || p.inTerminalMenu)
            {
                return;
            }
            if (kb.f1Key.wasPressedThisFrame && kb.shiftKey.isPressed && !p.isPlayerDead && !StartOfRound.Instance.inShipPhase)
            {
                // portal da sala amarela: liga sem a chance e leva até a frente dele
                BackroomsPortal.Instance?.DebugGoTo(p);
                return;
            }
            if (kb.f1Key.wasPressedThisFrame && !p.isPlayerDead && !StartOfRound.Instance.inShipPhase)
            {
                BackroomsManager.Instance?.DebugToggle(p);
            }
            if (kb.f3Key.wasPressedThisFrame)
            {
                // Leon sem precisar da jaqueta (teste)
                if (Leon.LeonPlayer.Local != null)
                {
                    Leon.LeonPlayer.Local.End();
                }
                else if (!p.isPlayerDead && Mario.MarioPlayer.Local == null)
                {
                    Leon.LeonPlayer.Begin(p);
                }
            }
            if (kb.f4Key.wasPressedThisFrame && Net.IsHost)
            {
                // pinguim bebê na sua frente
                var flat = p.transform.forward;
                flat.y = 0f;
                var at = p.transform.position + flat.normalized * 1.5f;
                if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                        QueryTriggerInteraction.Ignore))
                {
                    at = hit.point;
                }
                Items.PenguinItem.HostSpawnAt(at, p.isInsideFactory);
            }
            if (kb.f5Key.wasPressedThisFrame && Net.IsHost)
            {
                // Créditos pra testar a loja (sincroniza com todos pelo RPC vanilla)
                var terminal = Object.FindObjectOfType<Terminal>();
                if (terminal != null)
                {
                    terminal.groupCredits += 1000;
                    terminal.SyncGroupCreditsClientRpc(terminal.groupCredits, terminal.numberOfItemsInDropship);
                    HUDManager.Instance.DisplayTip("BowserMod", "+1000 credits (" + terminal.groupCredits + ")");
                }
            }
            if (kb.f6Key.wasPressedThisFrame)
            {
                // Mario sem precisar do chapéu (teste)
                if (Mario.MarioPlayer.Local != null)
                {
                    Mario.MarioPlayer.Local.End();
                }
                else if (!p.isPlayerDead)
                {
                    Mario.MarioPlayer.Begin(p);
                }
            }
            if (kb.f7Key.wasPressedThisFrame && Net.IsHost)
            {
                // Isaac dançando na sua frente
                var flat = p.transform.forward;
                flat.y = 0f;
                var at = p.transform.position + flat.normalized * 1.5f;
                if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                        QueryTriggerInteraction.Ignore))
                {
                    at = hit.point;
                }
                Items.IsaacFigure.HostSpawnAt(at, p.isInsideFactory);
            }
            if (kb.f8Key.wasPressedThisFrame && Net.IsHost)
            {
                var next = Stage == BowserStage.Sky ? BowserStage.DarkWorld : Stage + 1;
                HostSetStage(next, reset: true);
                HUDManager.Instance.DisplayTip("BowserMod", "Fight: " + StageInfo.Get(next).Title);
            }
            if (kb.f9Key.wasPressedThisFrame && !kb.shiftKey.isPressed && Net.IsHost)
            {
                var flat = p.transform.forward;
                flat.y = 0f;
                var at = p.transform.position + flat.normalized * 3f;
                if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                        QueryTriggerInteraction.Ignore))
                {
                    at = hit.point;
                }
                FacilityPipe.HostSpawnAt(at, p.transform.eulerAngles.y + 180f, p.isInsideFactory);
            }
            if (kb.f10Key.wasPressedThisFrame && !kb.shiftKey.isPressed && !p.isPlayerDead && !StartOfRound.Instance.inShipPhase)
            {
                EnterArena();
            }
            if (kb.f11Key.wasPressedThisFrame && !kb.shiftKey.isPressed && Net.IsHost)
            {
                HostSetStage(Stage, reset: true);
            }
            if (kb.f12Key.wasPressedThisFrame && Net.IsHost && !StartOfRound.Instance.inShipPhase)
            {
                // teste: o Abyss Watcher 12 m à frente (de novo: some)
                if (DarkSouls.AbyssWatcher.Instance != null)
                {
                    DarkSouls.AbyssWatcher.HostRemoveAll();
                }
                else
                {
                    // no NavMesh do chão (o teto da nave é uma ilha de NavMesh)
                    var at = DarkSouls.AbyssWatcher.GroundSpot(p.transform.position + p.transform.forward * 12f);
                    Plugin.Log.LogInfo("Abyss Watcher: debug spawn (F12).");
                    DarkSouls.AbyssWatcher.HostSpawn(at, p.transform.eulerAngles.y + 180f);
                }
            }
            if (kb.endKey.wasPressedThisFrame)
            {
                DebugGodMode.Toggle(p);
            }
            if (kb.homeKey.wasPressedThisFrame && Net.IsHost)
            {
                // teste: o próximo monstro das Backrooms vem agora
                BackroomsManager.Instance?.DebugMonster();
            }
            if (kb.insertKey.wasPressedThisFrame)
            {
                // teste: mostra o monitor da nave na tela (para ver a planta das Backrooms sem segundo jogador)
                BackroomsSignal.Preview = !BackroomsSignal.Preview;
            }
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            // na Company, Delete é da broca (Company/DrillRig)
            bool drillOwnsDelete = Company.DrillRig.Instance != null;
            if (!drillOwnsDelete && shift && kb.deleteKey.wasPressedThisFrame && Net.IsHost && !p.isPlayerDead && !StartOfRound.Instance.inShipPhase)
            {
                // teste: uma sucata da lua, já amaldiçoada, 2 m à frente
                Midas.MidasCurse.DebugSpawnCursed(p);
            }
            else if (!drillOwnsDelete && kb.deleteKey.wasPressedThisFrame && !p.isPlayerDead && !StartOfRound.Instance.inShipPhase)
            {
                // teste: vai até o templo do Midas (se o mapa das minas tiver um)
                var temple = Midas.MidasTempleRoom.Current;
                if (temple != null && temple.Built)
                {
                    var to = temple.HandPoint + temple.Front * 4f;
                    if (UnityEngine.AI.NavMesh.SamplePosition(to, out var nh, 3f, UnityEngine.AI.NavMesh.AllAreas))
                    {
                        to = nh.position;
                    }
                    var look = -temple.Front;
                    PlayerWarp.WarpLocal(to, Quaternion.LookRotation(new Vector3(look.x, 0f, look.z)).eulerAngles.y, toArena: false, inside: true);
                }
                else
                {
                    HUDManager.Instance.DisplayTip("Midas", "No temple on this map (only in the mines).");
                }
            }
            if (kb.pageDownKey.wasPressedThisFrame && Net.IsHost && !StartOfRound.Instance.inShipPhase && p.isInsideFactory)
            {
                // teste: a Kitasan Black chama e vem atrás de você (atropela -> treino -> passa correndo, em sequência; de novo: para)
                Umamusume.KitasanDirector.DebugStart(p);
            }
            if (kb.f2Key.wasPressedThisFrame && Net.IsHost && !StartOfRound.Instance.inShipPhase)
            {
                // teste: o Reaper vem atrás de você agora (de novo: some)
                if (Persona.Reaper.Instance != null)
                {
                    Net.ToAll("RGone", w => { });
                }
                else if (p.isInsideFactory)
                {
                    Persona.ReaperDirector.ForceOverdue(p);
                    Persona.Reaper.HostSpawnFor(p);
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }

    /// <summary>Mantém o objeto virado para a câmera, como os billboards do N64.</summary>
    internal class Billboard : MonoBehaviour
    {
        public static void AddTo(Transform model)
        {
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.StartsWith("billboard"))
                {
                    t.gameObject.AddComponent<Billboard>();
                }
            }
        }

        private void LateUpdate()
        {
            var cam = StartOfRound.Instance != null ? StartOfRound.Instance.activeCamera : Camera.main;
            if (cam != null)
            {
                transform.rotation = Quaternion.LookRotation(-cam.transform.forward, cam.transform.up);
            }
        }
    }
}
