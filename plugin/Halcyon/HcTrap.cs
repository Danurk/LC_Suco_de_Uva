using System.Linq;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// A sala da oferenda. Quem chega perto do altar faz a laje cair atrás de si, e a água começa a subir. Nada ali mata:
    /// é o tempo que mata. Saídas: alguém gira a roda no corredor, ou quem está dentro acha a pedra solta entre seis
    /// iguais (a certa só brilha, e só cede, depois que a água a cobre). As duas levantam a laje, e a água sai pelo ralo do corredor.
    /// Uma vez por dia. O host decide; o nível da água sai do tempo desde a mensagem, igual em todas as telas.
    /// </summary>
    internal class HcTrap : MonoBehaviour
    {
        private enum State : byte { Waiting, Closed, Open }

        // medidas de unity/Assets/Editor/Deep.Trap.cs, no espaço da sala
        private const float DoorX = 6.6f, Dry = 0.6f, Radius = 6.3f, Lift = 4.3f, Bottom = 0.25f, Top = 11.2f, FallTime = 0.62f, RaiseTime = 3.2f, DrainTime = 13f;
        private static readonly Vector3 Center = new Vector3(14.1f, 0f, 0f), Away = new Vector3(14.1f, -3f, 0f);

        private HcDeep deep;
        private Transform room, slab, water, gauge, wheel, drain;
        private GameObject stream;
        private BoxCollider waterBox;
        private NavMeshObstacle block;
        private AudioSource rush, gurgle, grind;
        private InteractTrigger wheelTrigger;
        private Renderer[] falls;
        private Transform[] mist;
        private MaterialPropertyBlock cut;
        private readonly Transform[] stones = new Transform[6];
        private readonly Vector3[] stoneRest = new Vector3[6];
        private readonly float[] stonePush = new float[6];
        private readonly InteractTrigger[] stoneTriggers = new InteractTrigger[6];

        private State state;
        private float since, level = -3f, levelAtOpen, asked, wheelTurn;
        private int loose = -1;
        private bool byStone, landed;

        public bool Closed => state == State.Closed;

        /// <summary>O jogador desta tela está do lado de dentro.</summary>
        public bool LocalInside { get; private set; }

        public float Level => level;

        public string Debug() => $"trap {state} for {since:0.0}s, water {level:0.00}, slab {slab.localPosition.y:0.00}, loose stone {loose}, inside {LocalInside}, box {waterBox.bounds.max.y - room.position.y:0.00}";

        public void DebugReset()
        {
            state = State.Waiting;
            level = -3f;
            loose = -1;
            byStone = false;
            System.Array.Clear(stonePush, 0, stonePush.Length);
        }

        public static void RegisterMessages()
        {
            Net.On("HcTrapAsk", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                var t = HcDeep.Instance != null ? HcDeep.Instance.Trap : null;
                if (Net.IsHost && t != null)
                {
                    t.HostAsk(what);
                }
            });
            Net.On("HcTrap", (sender, r) =>
            {
                r.ReadValueSafe(out byte what);
                r.ReadValueSafe(out sbyte stone);
                var t = HcDeep.Instance != null ? HcDeep.Instance.Trap : null;
                t?.Apply(what, stone);
            });
        }

        public void Setup(HcDeep owner, Transform tile)
        {
            deep = owner;
            room = tile;
            Transform F(string n) => tile.GetComponentsInChildren<Transform>(true).First(t => t.name == n);
            slab = F("DP_TrapSlab");
            water = F("DP_TrapWater");
            gauge = F("DP_TrapGauge");
            wheel = F("DP_TrapWheel");
            drain = F("DP_Drain");
            stream = F("DP_TrapStream").gameObject;
            var parts = tile.GetComponentsInChildren<Transform>(true);
            falls = parts.Where(t => t.name.StartsWith("DP_TrapInflow")).Select(t => t.GetComponent<Renderer>()).Where(r => r != null).ToArray();
            mist = parts.Where(t => t.name == "DP_TrapMist").ToArray();
            cut = new MaterialPropertyBlock();

            var go = new GameObject("DpTrapWaterTrigger") { layer = 13 };
            go.transform.SetParent(tile, false);
            waterBox = go.AddComponent<BoxCollider>();
            waterBox.isTrigger = true;
            waterBox.center = Away;
            waterBox.size = Vector3.one * 0.05f;
            var q = go.AddComponent<QuicksandTrigger>();
            q.isWater = true;
            q.isInsideWater = true;
            q.audioClipIndex = 1;
            q.movementHinderance = 0.6f;
            q.sinkingSpeedMultiplier = 0.08f;
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            deep.AddPool(waterBox);

            var solid = slab.GetComponentInChildren<BoxCollider>(true);
            block = solid.gameObject.AddComponent<NavMeshObstacle>();
            block.shape = NavMeshObstacleShape.Box;
            block.size = solid.size;
            block.center = solid.center;
            block.carving = true;
            block.enabled = false;

            rush = Place("water_rush", tile.TransformPoint(Center + Vector3.up * 4f), 4f, 26f);
            gurgle = Place("drain", drain.position, 2f, 24f);
            grind = Place("d_stone_grind", tile.TransformPoint(new Vector3(DoorX, 2.5f, 0f)), 4f, 40f);
            grind.loop = false;

            wheelTrigger = DrillFx.Trigger(tile, "DpTrapWheelTrigger", tile.InverseTransformPoint(wheel.position), new Vector3(1.5f, 1.5f, 1.5f), 2.4f, p => Ask(1));
            wheelTrigger.hoverTip = "Turn the wheel : [LMB]";
            wheelTrigger.disabledHoverTip = "[The wheel won't turn]";
            for (int i = 0; i < stones.Length; i++)
            {
                byte what = (byte)(2 + i);
                stones[i] = F("DP_Stone" + i);
                stoneRest[i] = stones[i].localPosition;
                stoneTriggers[i] = DrillFx.Trigger(stones[i], "DpStoneTrigger", new Vector3(0f, 0f, 0.2f), new Vector3(1f, 1f, 0.7f), 1.5f, p => Ask(what));
                stoneTriggers[i].hoverTip = "Push the stone : [LMB]";
                stoneTriggers[i].disabledHoverTip = "";
            }
            slab.localPosition = new Vector3(slab.localPosition.x, Dry + Lift, slab.localPosition.z);
        }

        private AudioSource Place(string clip, Vector3 at, float min, float max)
        {
            var s = deep.Loop(clip);
            s.transform.position = at;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = min;
            s.maxDistance = max;
            s.dopplerLevel = 0f;
            return s;
        }

        private static void Ask(byte what) => Net.ToHost("HcTrapAsk", w => w.WriteValueSafe(what));

        // ------------------------------------------------------------------ host

        private void HostAsk(byte what)
        {
            if (what == 0)
            {
                if (state != State.Waiting || !ModConfig.HalcyonTrap.Value || StartOfRound.Instance.shipIsLeaving)
                {
                    return;
                }
                // ninguém embaixo da laje: ela espera a pessoa passar
                foreach (var p in StartOfRound.Instance.allPlayerScripts)
                {
                    if (p != null && p.isPlayerControlled && !p.isPlayerDead)
                    {
                        var at = room.InverseTransformPoint(p.transform.position);
                        if (Mathf.Abs(at.x - DoorX) < 1.5f && Mathf.Abs(at.z) < 2.4f && at.y > -1f && at.y < 5f)
                        {
                            return;
                        }
                    }
                }
                Send(0, Random.Range(0, 5));
            }
            else if (state == State.Closed && since > FallTime + 0.4f)
            {
                if (what == 1)
                {
                    Send(1, -1);
                }
                else
                {
                    int i = what - 2;
                    // antes da água a pedra certa parece igual às outras: tentar todas correndo não resolve
                    Plugin.Log.LogInfo($"Halcyon interior: stone {i} pushed {since:0} s after the slab fell, water at {level:0.0} m, the right one {i == loose}, under water {Covered(i)}.");
                    Send((byte)(i == loose && Covered(i) ? 2 : 3), i);
                }
            }
        }

        private static void Send(byte what, int stone)
        {
            Net.ToAll("HcTrap", w =>
            {
                w.WriteValueSafe(what);
                w.WriteValueSafe((sbyte)stone);
            });
        }

        // ------------------------------------------------------------------ todos

        /// <summary>0 fecha (stone = a solta), 1 a roda abre, 2 a pedra certa abre, 3 a pedra errada só arranha.</summary>
        private void Apply(byte what, int stone)
        {
            switch (what)
            {
                case 0:
                    if (state != State.Waiting)
                    {
                        return;
                    }
                    state = State.Closed;
                    since = 0f;
                    loose = stone;
                    landed = false;
                    deep.PlayAt("slab_fall", room.TransformPoint(new Vector3(DoorX, 2f, 0f)), 8f, 70f, 1f);
                    Plugin.Log.LogInfo($"Halcyon interior: the slab fell (loose stone {loose}).");
                    break;
                case 1:
                case 2:
                    if (state != State.Closed)
                    {
                        return;
                    }
                    byStone = what == 2;
                    state = State.Open;
                    since = 0f;
                    levelAtOpen = level;
                    if (byStone)
                    {
                        stonePush[loose] = 0.001f;
                        deep.PlayAt("stone_give", stones[loose].position, 4f, 45f, 1f);
                    }
                    else
                    {
                        deep.PlayAt("wheel", wheel.position, 3f, 30f, 1f);
                    }
                    grind.volume = Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
                    grind.PlayDelayed(byStone ? 0.9f : 0.3f);
                    Plugin.Log.LogInfo($"Halcyon interior: the slab opened {(byStone ? "from inside" : "with the wheel")}, water at {level:0.0} m.");
                    break;
                case 3:
                    if (stone >= 0 && stone < stones.Length)
                    {
                        stonePush[stone] = -0.35f;
                        deep.PlayAt("stone_push", stones[stone].position, 2f, 20f, 0.9f);
                    }
                    break;
            }
        }

        private void Update()
        {
            if (room == null)
            {
                return;
            }
            since += Time.deltaTime;
            float total = Mathf.Clamp(ModConfig.HalcyonTrapSeconds.Value, 40f, 600f);
            float up = Lift;
            if (state == State.Closed)
            {
                float f = Mathf.Clamp01(since / FallTime);
                up = Lift * (1f - f * f);
                level = Mathf.Lerp(Bottom, Top, Mathf.Clamp01((since - 2.5f) / total));
                if (f >= 1f && !landed)
                {
                    landed = true;
                    Shake();
                }
            }
            else if (state == State.Open)
            {
                float delay = byStone ? 0.9f : 0.3f;
                up = Lift * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((since - delay) / RaiseTime));
                level = Mathf.Lerp(levelAtOpen, Bottom - 0.4f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((since - delay - 0.5f) / DrainTime)));
            }
            slab.localPosition = new Vector3(slab.localPosition.x, Dry + up, slab.localPosition.z);
            bool shut = state == State.Closed;
            if (block.enabled != shut)
            {
                block.enabled = shut;
            }
            UpdateWater(up);
            UpdateParts();
            UpdateLocal();
        }

        private void Shake()
        {
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && (p.transform.position - slab.position).sqrMagnitude < 18f * 18f)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            }
        }

        private void UpdateWater(float up)
        {
            bool any = state != State.Waiting && level > Dry - 0.05f;
            if (water.gameObject.activeSelf != any)
            {
                water.gameObject.SetActive(any);
            }
            if (any)
            {
                var at = water.localPosition;
                water.localPosition = new Vector3(at.x, level, at.z);
            }
            // as quedas acabam onde a água está, e a espuma sobe com ela
            float foot = any ? level : -999f;
            cut.SetFloat("_Cut", foot);
            foreach (var f in falls)
            {
                f.SetPropertyBlock(cut);
            }
            foreach (var m in mist)
            {
                m.localPosition = new Vector3(0f, Mathf.Max(0f, level - Dry), 0f);
            }
            bool deepEnough = any && level > Dry + 0.35f;
            // seca, a caixa vai para dentro da rocha em vez de ser desligada: só assim o jogo percebe que a pessoa saiu da água
            if (!deepEnough)
            {
                waterBox.center = Away;
                waterBox.size = Vector3.one * 0.05f;
            }
            else
            {
                float x0 = DoorX + 0.35f, x1 = Center.x + Radius + 1.4f, y0 = -1.5f;
                waterBox.center = new Vector3((x0 + x1) / 2f, (y0 + level - 0.03f) / 2f, 0f);
                waterBox.size = new Vector3(x1 - x0, level - 0.03f - y0, Radius * 2f + 2.6f);
            }
            bool running = state == State.Open && up > 0.4f && level > Dry - 0.05f;
            if (stream.activeSelf != running)
            {
                stream.SetActive(running);
            }
            float amb = Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            HcDeep.Fade(rush, state == State.Closed && since > 1.6f ? amb * 0.8f : 0f, 0.6f);
            HcDeep.Fade(gurgle, running ? amb : 0f, 0.9f);
        }

        /// <summary>A água já passou desta pedra: se for a solta, ela brilha e cede.</summary>
        private bool Covered(int i) => level > stoneRest[i].y + 0.25f;

        private void UpdateParts()
        {
            float full = state == State.Waiting ? 0f : Mathf.InverseLerp(Bottom, Top, level);
            gauge.localScale = new Vector3(1f, Mathf.Lerp(0.03f, 1f, full), 1f);
            // a roda termina a volta depois que alguém a gira
            float to = state == State.Open && !byStone ? 430f : 0f;
            wheelTurn = Mathf.MoveTowards(wheelTurn, to, Time.deltaTime * 190f);
            wheel.localRotation = Quaternion.Euler(0f, -62f, 0f) * Quaternion.Euler(0f, 0f, wheelTurn);
            wheelTrigger.interactable = state == State.Closed && since > 1f;
            for (int i = 0; i < stones.Length; i++)
            {
                stoneTriggers[i].interactable = state == State.Closed && since > 1f;
                float back = 0f;
                if (stonePush[i] < 0f)
                {
                    // a errada treme e volta
                    stonePush[i] = Mathf.Min(0f, stonePush[i] + Time.deltaTime);
                    back = 0.03f * Mathf.Sin(-stonePush[i] / 0.35f * Mathf.PI);
                }
                else if (stonePush[i] > 0f)
                {
                    stonePush[i] = Mathf.Min(1f, stonePush[i] + Time.deltaTime / 0.7f);
                    back = 0.15f * Mathf.SmoothStep(0f, 1f, stonePush[i]);
                }
                stones[i].localPosition = stoneRest[i] - stones[i].localRotation * Vector3.forward * back;
                bool shine = i == loose && state != State.Waiting && (stonePush[i] > 0f || (state == State.Closed && Covered(i)));
                var glow = stones[i].Find("Shine");
                if (glow != null && glow.gameObject.activeSelf != shine)
                {
                    glow.gameObject.SetActive(shine);
                }
            }
        }

        private void UpdateLocal()
        {
            var p = PlayerWarp.Local;
            LocalInside = false;
            if (p == null || p.isPlayerDead || !p.isInsideFactory)
            {
                return;
            }
            var at = room.InverseTransformPoint(p.transform.position);
            bool chamber = new Vector2(at.x - Center.x, at.z - Center.z).magnitude < Radius + 1f && at.x > DoorX + 0.3f && at.y > -2f && at.y < 15f;
            LocalInside = chamber;
            asked -= Time.deltaTime;
            // no meio da sala, já com a mão quase no altar
            if (chamber && state == State.Waiting && at.x > Center.x - 1.6f && asked <= 0f)
            {
                asked = 0.4f;
                Ask(0);
            }
            // a água que sai empurra quem está na porta para o corredor
            if (state == State.Open && since > 1.5f && level > Dry + 0.7f && at.x > DoorX - 1.5f && at.x < DoorX + 3.5f && Mathf.Abs(at.z) < 2.2f && at.y < 4.5f)
            {
                p.externalForces += room.TransformDirection(Vector3.left) * 7f;
            }
        }
    }
}
