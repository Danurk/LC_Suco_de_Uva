using BowserMod.Assets;
using BowserMod.Leon;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Boss
{
    /// <summary>
    /// Leon contra o Bowser, como o El Gigante do RE4: tiros (e faca/chute) enchem o "atordoamento"; cheio,
    /// o Bowser desaba de barriga, tremendo (BowserAct.LeonStun). Perto dele, [E] sobe no casco e o Leon
    /// esfaqueia com [LMB]; com as facadas certas o Bowser perde 1 de vida (como uma bomba) e joga o Leon
    /// longe. Se o tempo acabar antes, ele se levanta e derruba o Leon com dano.
    /// O host decide tudo; o Leon local só mira, pede para subir e manda as facadas.
    /// </summary>
    internal partial class BowserController
    {
        // corpo do Bowser para os tiros (bhvBowserBodyAnchor: raio 100, altura 300; um pouco maior para a mira)
        private const float BodyRadius = 125f;
        private const float BodyHeight = 330f;
        private const float HeadFrom = 0.72f;      // acima disso (fração da altura) é tiro na cabeça: vale o dobro
        private const float ClimbRange = 3.2f;      // metros do centro do Bowser para o [E] aparecer
        private const float StabInterval = 0.35f;

        // host
        private float poise;
        private int rider = -1;
        private int stabs;
        private int stunEndTick;
        private bool softFlip;

        // todos (snapshot)
        private int drawRider = -1;
        private int drawStabs;

        // Leon local
        private float leonHitAccum;
        private float leonHitSendAt;
        private float nextStab;
        private float lastHitSound;

        private static int StabsNeeded => Mathf.Max(1, ModConfig.LeonBowserStabs.Value);

        public static void RegisterLeon()
        {
            Net.On("BLeonHit", (s, r) => { r.ReadValueSafe(out float amount); if (Net.IsHost) Instance?.HostLeonHit(amount); });
            Net.On("BClimb", (s, r) => { r.ReadValueSafe(out int p); if (Net.IsHost && Net.Owns(s, p)) Instance?.HostClimb(p); });
            Net.On("BStab", (s, r) => { r.ReadValueSafe(out int p); if (Net.IsHost && Net.Owns(s, p)) Instance?.HostStab(p); });
        }

        // ------------------------------------------------------------------
        // Host
        // ------------------------------------------------------------------

        private void LeonReset(bool keepProgress)
        {
            poise = 0f;
            rider = -1;
            stabs = 0;
            softFlip = false;
        }

        /// <summary>Ações em que os tiros derrubam o Bowser (no ar, sumindo, segurado ou já caído, não).</summary>
        private bool LeonStunnable()
        {
            if (hidden || opacity < 255 || holder >= 0)
            {
                return false;
            }
            switch (act)
            {
                case BowserAct.Wait:
                case BowserAct.IntroWalk:
                case BowserAct.Default:
                case BowserAct.WalkToMario:
                case BowserAct.BreathFire:
                case BowserAct.Dance:
                case BowserAct.SpitFireIntoSky:
                case BowserAct.SpitFireOntoFloor:
                case BowserAct.Charge:
                case BowserAct.HitEdge:
                case BowserAct.TurnFromEdge:
                    return onGround;
                default:
                    return false;
            }
        }

        private void HostLeonHit(float amount)
        {
            if (act == BowserAct.Dead || act == BowserAct.LeonStun || amount <= 0f)
            {
                return;
            }
            poise += amount;
            float need = Mathf.Max(1f, ModConfig.LeonBowserStunHits.Value);
            if (poise >= need && LeonStunnable())
            {
                poise = 0f;
                act = BowserAct.LeonStun;
                sendNow = true;
                SendEvent(BowserEvent.LeonStunned, pos, 0);
            }
        }

        private void HostClimb(int player)
        {
            if (act != BowserAct.LeonStun || subAction != 0 || rider >= 0)
            {
                return;
            }
            rider = player;
            stabs = 0;
            // em cima do casco, o Leon tem pelo menos este tempo para as facadas
            stunEndTick = Mathf.Max(stunEndTick, actTimer + Mathf.RoundToInt(Mathf.Max(1f, ModConfig.LeonBowserRideSeconds.Value) * Sm64Space.FrameRate));
            sendNow = true;
        }

        private void HostStab(int player)
        {
            if (act != BowserAct.LeonStun || subAction != 0 || rider != player)
            {
                return;
            }
            stabs++;
            sendNow = true;
            SendEvent(BowserEvent.Stab, pos, stabs);
        }

        /// <summary>Por tick: o atordoamento baixa sozinho (1 tiro a cada 1,5 s) e o Leon de cima precisa continuar na arena.</summary>
        private void LeonHostTick()
        {
            if (poise > 0f && act != BowserAct.LeonStun)
            {
                poise = Mathf.Max(0f, poise - 1f / (1.5f * Sm64Space.FrameRate));
            }
            if (rider >= 0)
            {
                var players = StartOfRound.Instance.allPlayerScripts;
                if (rider >= players.Length || players[rider] == null || players[rider].isPlayerDead || !players[rider].isPlayerControlled
                    || act != BowserAct.LeonStun)
                {
                    rider = -1;
                    sendNow = true;
                }
            }
        }

        private void ActLeonStun()
        {
            if (actTimer == 0)
            {
                forwardVel = 0f;
                velY = 0f;
                eyesShut = true;
                rider = -1;
                stabs = 0;
                stunEndTick = Mathf.RoundToInt(Mathf.Max(1f, ModConfig.LeonBowserStunSeconds.Value) * Sm64Space.FrameRate);
            }
            forwardVel = 0f;
            if (subAction == 0)
            {
                // de barriga, tremendo (a mesma animação de quando cai depois de arremessado)
                SetAnim("shaking");
                if (rider >= 0 && stabs >= StabsNeeded)
                {
                    SendEvent(BowserEvent.RiderOff, pos, rider);
                    rider = -1;
                    health--;
                    eyesShut = true;
                    if (health <= 0)
                    {
                        act = BowserAct.Dead;
                    }
                    else
                    {
                        softFlip = true;
                        act = BowserAct.HitMine;
                    }
                    sendNow = true;
                    return;
                }
                if (actTimer >= stunEndTick)
                {
                    if (rider >= 0)
                    {
                        // levantou antes: o Leon cai com dano
                        SendEvent(BowserEvent.RiderOff, pos, rider | 0x100);
                        rider = -1;
                    }
                    subAction = 1;
                    SetAnim("stand_up");
                    sendNow = true;
                }
            }
            else if (NearAnimEnd())
            {
                eyesShut = false;
                act = BowserAct.Default;
            }
        }

        // ------------------------------------------------------------------
        // Leon local
        // ------------------------------------------------------------------

        private static int LocalIndex => PlayerWarp.Local != null ? (int)PlayerWarp.Local.playerClientId : -1;

        /// <summary>O Leon local está em cima do casco (o host confirmou).</summary>
        public bool IsLocalRider => drawAct == BowserAct.LeonStun && drawRider >= 0 && drawRider == LocalIndex;

        public int StabsDone => drawStabs;

        public static int StabsTotal => StabsNeeded;

        /// <summary>Onde o Leon fica em cima do Bowser caído (no casco, um pouco atrás do meio).</summary>
        public Vector3 RidePoint => transform.position + transform.rotation * new Vector3(0f, ModConfig.LeonBowserRideHeight.Value, -0.35f);

        public float RideYaw => drawYawDeg;

        /// <summary>[E] aparece: Bowser caído, ninguém em cima e o Leon perto.</summary>
        public bool LeonCanClimb(Vector3 leonPos)
        {
            if (drawAct != BowserAct.LeonStun || drawRider >= 0 || drawHidden)
            {
                return false;
            }
            var d = leonPos - transform.position;
            d.y = 0f;
            return d.magnitude <= ClimbRange;
        }

        public void RequestClimb()
        {
            int me = LocalIndex;
            if (me >= 0)
            {
                Net.ToHost("BClimb", w => w.WriteValueSafe(me));
            }
        }

        /// <summary>Facada lá de cima (o Leon chama no quadro em que a faca encontra o casco).</summary>
        public void LeonStab(Vector3 at)
        {
            if (!IsLocalRider || Time.time < nextStab)
            {
                return;
            }
            nextStab = Time.time + StabInterval * 0.8f;
            int me = LocalIndex;
            Net.ToHost("BStab", w => w.WriteValueSafe(me));
        }

        /// <summary>
        /// O tiro (de origin na direção dir, até maxDist) acerta o corpo do Bowser? Cilindro em pé com o raio do
        /// corpo; caído (LeonStun) ele fica mais baixo. head = acima de HeadFrom da altura.
        /// </summary>
        public bool RayHitsBody(Vector3 origin, Vector3 dir, float maxDist, out bool head, out Vector3 point)
        {
            head = false;
            point = Vector3.zero;
            if (drawHidden || drawScaleY < 0.5f || drawAct == BowserAct.Dead)
            {
                return false;
            }
            float r = BodyRadius * Sm64Space.Scale * drawScaleXZ;
            float h = BodyHeight * Sm64Space.Scale * drawScaleY * (drawAct == BowserAct.LeonStun ? 0.55f : 1f);
            var c = transform.position;
            // interseção raio x círculo no plano XZ, depois checa a altura
            var o = new Vector2(origin.x - c.x, origin.z - c.z);
            var d = new Vector2(dir.x, dir.z);
            float a = Vector2.Dot(d, d);
            if (a < 1e-6f)
            {
                return false;
            }
            float b = Vector2.Dot(o, d);
            float cc = Vector2.Dot(o, o) - r * r;
            float disc = b * b - a * cc;
            if (disc < 0f)
            {
                return false;
            }
            float sq = Mathf.Sqrt(disc);
            foreach (float t in new[] { (-b - sq) / a, (-b + sq) / a })
            {
                if (t < 0f || t > maxDist)
                {
                    continue;
                }
                var p = origin + dir * t;
                float y = p.y - c.y;
                if (y >= 0f && y <= h)
                {
                    head = y >= h * HeadFrom;
                    point = p;
                    return true;
                }
            }
            // por cima ou por baixo (atirando do alto): tampa do cilindro
            if (Mathf.Abs(dir.y) > 1e-4f)
            {
                foreach (float capY in new[] { h, 0f })
                {
                    float t = (c.y + capY - origin.y) / dir.y;
                    if (t < 0f || t > maxDist)
                    {
                        continue;
                    }
                    var p = origin + dir * t;
                    if (new Vector2(p.x - c.x, p.z - c.z).sqrMagnitude <= r * r)
                    {
                        head = capY > 0f;
                        point = p;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Golpe de perto no Bowser (faca, chute): no cone à frente e dentro do alcance + o raio do corpo.</summary>
        public bool MeleeReaches(Vector3 from, Vector3 fwd, float range, float coneDeg)
        {
            if (drawHidden || drawAct == BowserAct.Dead)
            {
                return false;
            }
            var to = transform.position - from;
            to.y = 0f;
            float body = BodyRadius * Sm64Space.Scale;
            if (to.magnitude > range + body)
            {
                return false;
            }
            return to.magnitude < body || Vector3.Dot(fwd, to.normalized) >= Mathf.Cos(coneDeg * Mathf.Deg2Rad);
        }

        /// <summary>
        /// O Leon local acertou o Bowser (amount em "tiros da Punisher"). Junta os acertos de um quadro e
        /// manda para o host no máximo 10 vezes por segundo.
        /// </summary>
        public void LeonDamage(float amount, Vector3 at)
        {
            if (amount <= 0f)
            {
                return;
            }
            leonHitAccum += amount;
            if (Time.time - lastHitSound > 0.12f)
            {
                lastHitSound = Time.time;
                ModAudio.PlayAt("enemy_hit_large", at, 0.8f, 4f, 40f);
            }
        }

        private void FlushLeonHits()
        {
            if (leonHitAccum <= 0f || Time.time < leonHitSendAt)
            {
                return;
            }
            leonHitSendAt = Time.time + 0.1f;
            float amount = leonHitAccum;
            leonHitAccum = 0f;
            Net.ToHost("BLeonHit", w => w.WriteValueSafe(amount));
        }

        /// <summary>Eventos do Leon (todos os clientes).</summary>
        private void OnLeonEvent(BowserEvent e, Vector3 at, int arg)
        {
            var world = Sm64Space.ToWorld(at);
            switch (e)
            {
                case BowserEvent.LeonStunned:
                    ModAudio.PlayAt("bowser_roar", world, 1f, 8f, 120f);
                    break;
                case BowserEvent.Stab:
                    ModAudio.PlayAt("enemy_hit", world + Vector3.up * 1.5f, 1f, 4f, 50f);
                    break;
                case BowserEvent.RiderOff:
                {
                    int who = arg & 0xFF;
                    bool hurt = (arg & 0x100) != 0;
                    var p = PlayerWarp.Local;
                    if (p == null || (int)p.playerClientId != who || p.isPlayerDead)
                    {
                        break;
                    }
                    // jogado para longe do Bowser (para trás e para cima)
                    var away = p.transform.position - transform.position;
                    away.y = 0f;
                    if (away.sqrMagnitude < 0.01f)
                    {
                        away = -transform.forward;
                    }
                    LeonPlayer.Local?.ThrownOffBowser();
                    p.externalForceAutoFade += away.normalized * 16f + Vector3.up * 9f;
                    if (hurt)
                    {
                        p.DamagePlayer(Mathf.Max(0, ModConfig.LeonBowserShakeOffDamage.Value), causeOfDeath: CauseOfDeath.Gravity);
                    }
                    break;
                }
            }
        }
    }
}
