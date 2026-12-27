using System.Collections;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// O bombchu do Ocarina of Time (ovl_En_Bom_Chu, z_en_bom_chu.c), na loja. [LMB] solta no chão à frente: ele corre
    /// reto, sobe paredes, anda no teto e contorna quinas (o mesmo teste de linhas do jogo), e explode no fim do pavio
    /// (OoT: 120 frames = 6 s), quando encosta num monstro ou num jogador, ou quando fica sem chão nenhum por perto.
    ///
    /// Bom e ruim ao mesmo tempo: vai sozinho até o monstro (e passa por cima de obstáculos e pelo teto), mas não
    /// escolhe lado: encosta em qualquer jogador (o dono também, depois de um instante), pode dar a volta pelo teto e
    /// cair de volta em cima da equipe, e a explosão chama os monstros. Também abre a persiana Q-2 (qualquer explosão).
    ///
    /// Física no passo do OoT (20 frames/s), em unidades do jogo convertidas pela velocidade: 1 unidade =
    /// Speed / 160 m. Por frame: linha de 2 un. acima a 4 un. abaixo da superfície (o chão do bombchu); achou, testa
    /// 16 un. para a frente: parede = gruda nela (vira o chão novo); sem chão: a partir do ponto de baixo, testa 48 un.
    /// para trás, esquerda e direita (desce pela quina); nada = explode. "Chão" é qualquer superfície (parede, teto).
    ///
    /// Rede: o dono simula, manda posição/orientação 10 vezes por segundo e o ponto da explosão; os outros só
    /// interpolam o visual e explodem no ponto recebido. O dano é o da mina do jogo (Landmine.SpawnExplosion).
    /// </summary>
    internal class BombchuItem : GrabbableObject, ITrophy
    {
        public static Item ItemDef { get; private set; }

        private const float Frame = 1f / 20f;
        private const float SendEvery = 0.1f;
        private const float OwnerSafeSeconds = 1.5f;
        private const float TouchRadius = 0.35f;
        private const float TurnDegPerFrame = 11.25f;   // Math_ScaledStepToS(rot, target, 0x800)

        public GlbModel Model => ModAssets.OotBombchu;
        public float Height => 0.14f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        private bool crawling, exploded, remote;
        private float fuseLeft, age, clock, sendClock, unit;
        private Vector3 pos, fwd, up;
        private Vector3 shownPos;
        private Quaternion shownRot;
        private Vector3 netPos, netFwd = Vector3.forward, netUp = Vector3.up;
        private PlayerControllerB thrower;
        private Material bodyMat;
        private Color bodyDark;
        private AudioSource moveLoop;

        private static readonly Collider[] touch = new Collider[16];

        // ------------------------------------------------------------------
        // Registro
        // ------------------------------------------------------------------

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.Bombchu");
            prefab.layer = 6; // Props
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.3f, 0.15f, 0.5f);
            box.center = new Vector3(0f, 0.075f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.Bombchu";
            item.itemName = "Bombchu";
            item.isScrap = false;
            item.creditsWorth = Mathf.Max(1, ModConfig.BombchuPrice.Value);
            item.weight = 1.05f;
            item.twoHanded = false;
            item.itemSpawnsOnGround = true;
            item.holdButtonUse = false;
            item.syncUseFunction = false;
            item.requiresBattery = false;
            item.canBeInspected = false;
            item.toolTips = new[] { "Release : [LMB]" };
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var b = prefab.AddComponent<BombchuItem>();
            b.itemProperties = item;
            b.grabbable = true;
            b.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();

            ScanNode.Create(prefab.transform, new Vector3(0f, 0.08f, 0f), "Bombchu", "Crawling bomb", ScanNode.Danger, 1, 13);

            var info = ScriptableObject.CreateInstance<TerminalNode>();
            info.name = "BowserMod.BombchuInfo";
            info.clearPreviousText = true;
            info.displayText = "BOMBCHU\n\n" +
                               "A mouse-shaped bomb from Hyrule. Press [LMB] to let it go: it runs straight ahead on its own, " +
                               "climbs walls, crawls across ceilings and turns around corners.\n\n" +
                               "It blows up when it touches a creature or a person (you too, if it comes back), when it runs " +
                               "out of surface, or after 6 seconds. Kills anyone close to the blast, hurts anyone within 5 meters, " +
                               "and every creature nearby will hear it.\n\n" +
                               "Blasts open weak doors and shutters.\n\n";
            LethalLib.Modules.Items.RegisterShopItem(item, null, null, info, item.creditsWorth);
            ItemDef = item;

            Net.On("ChuUp", OnUp);
            Net.On("Chu", (s, r) => OnDown(r));
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Stun grenade");
            base.Start();
        }

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            rotation = Quaternion.identity;
            scale = 1f;
            position = -model.center;
            return true;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        private static int Mask => Mario.MarioSurfaces.CollisionMask();

        // ------------------------------------------------------------------
        // Soltar
        // ------------------------------------------------------------------

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!buttonDown || !IsOwner || crawling || exploded)
            {
                return;
            }
            var p = playerHeldBy;
            if (p == null || p.isPlayerDead)
            {
                return;
            }
            var flat = Vector3.ProjectOnPlane(p.transform.forward, Vector3.up);
            if (flat.sqrMagnitude < 0.01f)
            {
                flat = Vector3.forward;
            }
            flat.Normalize();
            // no chão logo à frente dos pés (no OoT, na posição do Link); sem chão ali, nos pés
            var start = p.transform.position;
            var n = Vector3.up;
            var ahead = p.transform.position + flat * 0.6f + Vector3.up * 0.6f;
            if (!Physics.Linecast(p.transform.position + Vector3.up * 0.6f, ahead, Mask, QueryTriggerInteraction.Ignore)
                && Physics.Raycast(ahead, Vector3.down, out var floor, 1.6f, Mask, QueryTriggerInteraction.Ignore))
            {
                start = floor.point;
                n = floor.normal;
            }
            else if (Physics.Raycast(p.transform.position + Vector3.up * 0.3f, Vector3.down, out var feet, 1f, Mask, QueryTriggerInteraction.Ignore))
            {
                start = feet.point;
                n = feet.normal;
            }
            var f = Vector3.ProjectOnPlane(flat, n).normalized;
            float fuse = Mathf.Clamp(ModConfig.BombchuFuse.Value, 0.5f, 30f);

            p.DiscardHeldObject(placeObject: true, parentObjectTo: null, placePosition: start, matchRotationOfParent: false);
            Begin(start, f, n, fuse, p, simulate: true);
            int index = (int)p.playerClientId;
            ulong id = NetworkObjectId;
            Net.ToHost("ChuUp", w =>
            {
                w.WriteValueSafe((byte)0);
                w.WriteValueSafe(id);
                w.WriteValueSafe((byte)index);
                w.WriteValueSafe(start);
                w.WriteValueSafe(f);
                w.WriteValueSafe(n);
                w.WriteValueSafe(fuse);
            });
            Plugin.Log.LogInfo($"{p.playerUsername} released a bombchu ({fuse:0.0} s fuse).");
        }

        private void Begin(Vector3 start, Vector3 forward, Vector3 normal, float fuse, PlayerControllerB by, bool simulate)
        {
            crawling = true;
            remote = !simulate;
            grabbable = false;
            thrower = by;
            fuseLeft = fuse;
            age = 0f;
            clock = 0f;
            sendClock = 0f;
            unit = Mathf.Clamp(ModConfig.BombchuSpeed.Value, 0.3f, 12f) / 160f;
            pos = netPos = shownPos = start;
            fwd = netFwd = forward;
            up = netUp = normal;
            shownRot = Quaternion.LookRotation(forward, normal);
            EnableItemMeshes(true);
            FindBody();
            if (moveLoop == null)
            {
                var go = new GameObject("BombchuMove");
                go.transform.SetParent(transform, false);
                moveLoop = ModAudio.AddSource(go, 1.5f, 18f);
                moveLoop.clip = ModAudio.Clip("oot_bombchu_move");
                moveLoop.loop = true;
                moveLoop.volume = 0.45f * ModAudio.SfxVolume;
            }
            if (moveLoop.clip != null)
            {
                moveLoop.Play();
            }
        }

        private void FindBody()
        {
            if (bodyMat != null)
            {
                return;
            }
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.materials)
                {
                    if (m != null && m.name.StartsWith("Bombchu_Body"))
                    {
                        bodyMat = m;
                        bodyDark = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color;
                        return;
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        // 0 = soltou (índice do jogador, início, frente, normal, pavio); 1 = posição; 2 = explodiu (ponto)
        private static void OnUp(ulong sender, FastBufferReader r)
        {
            if (!Net.IsHost)
            {
                return;
            }
            r.ReadValueSafe(out byte kind);
            r.ReadValueSafe(out ulong id);
            var b = Find(id);
            if (b == null)
            {
                return;
            }
            if (kind == 0)
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out Vector3 start);
                r.ReadValueSafe(out Vector3 f);
                r.ReadValueSafe(out Vector3 n);
                r.ReadValueSafe(out float fuse);
                if (!Net.Owns(sender, index))
                {
                    return;
                }
                Net.ToAll("Chu", w =>
                {
                    w.WriteValueSafe(kind);
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(index);
                    w.WriteValueSafe(start);
                    w.WriteValueSafe(f);
                    w.WriteValueSafe(n);
                    w.WriteValueSafe(fuse);
                }, except: sender);
                // rede de segurança: o dono saiu ou a mensagem da explosão se perdeu
                b.StartCoroutine(b.HostDespawnLater(fuse + 6f));
                return;
            }
            if (b.OwnerClientId != sender)
            {
                return;
            }
            r.ReadValueSafe(out Vector3 p);
            Vector3 fw = Vector3.forward, nu = Vector3.up;
            if (kind == 1)
            {
                r.ReadValueSafe(out fw);
                r.ReadValueSafe(out nu);
            }
            Net.ToAll("Chu", w =>
            {
                w.WriteValueSafe(kind);
                w.WriteValueSafe(id);
                w.WriteValueSafe(p);
                if (kind == 1)
                {
                    w.WriteValueSafe(fw);
                    w.WriteValueSafe(nu);
                }
            }, except: sender);
            if (kind == 2)
            {
                b.StartCoroutine(b.HostDespawnLater(2.5f));
            }
        }

        private static void OnDown(FastBufferReader r)
        {
            r.ReadValueSafe(out byte kind);
            r.ReadValueSafe(out ulong id);
            var b = Find(id);
            if (b == null)
            {
                return;
            }
            if (kind == 0)
            {
                r.ReadValueSafe(out byte index);
                r.ReadValueSafe(out Vector3 start);
                r.ReadValueSafe(out Vector3 f);
                r.ReadValueSafe(out Vector3 n);
                r.ReadValueSafe(out float fuse);
                if (!b.crawling && !b.exploded)
                {
                    var all = StartOfRound.Instance.allPlayerScripts;
                    b.Begin(start, f, n, fuse, index < all.Length ? all[index] : null, simulate: false);
                }
                return;
            }
            r.ReadValueSafe(out Vector3 p);
            if (kind == 1)
            {
                r.ReadValueSafe(out Vector3 fw);
                r.ReadValueSafe(out Vector3 nu);
                b.netPos = p;
                b.netFwd = fw;
                b.netUp = nu;
            }
            else if (kind == 2)
            {
                b.pos = p;
                b.Explode();
            }
        }

        private static BombchuItem Find(ulong id)
        {
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return null;
            }
            return obj.GetComponent<BombchuItem>();
        }

        private IEnumerator HostDespawnLater(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (Net.IsHost && NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
        }

        private void SendPos()
        {
            ulong id = NetworkObjectId;
            var p = pos;
            var f = fwd;
            var n = up;
            Net.ToHost("ChuUp", w =>
            {
                w.WriteValueSafe((byte)1);
                w.WriteValueSafe(id);
                w.WriteValueSafe(p);
                w.WriteValueSafe(f);
                w.WriteValueSafe(n);
            });
        }

        // ------------------------------------------------------------------
        // Movimento (EnBomChu_Move)
        // ------------------------------------------------------------------

        /// <summary>Um frame do OoT. false = explodiu (sem superfície ou encostou em alguém).</summary>
        private bool StepCrawl()
        {
            float lineLength = 8f * 2f * unit;
            float speed = 8f * unit;
            var posA = pos + up * (2f * unit);
            var posB = pos - up * (4f * unit);
            if (Physics.Linecast(posA, posB, out var under, Mask, QueryTriggerInteraction.Ignore))
            {
                if (Physics.Linecast(posA, posA + fwd * lineLength, out var side, Mask, QueryTriggerInteraction.Ignore))
                {
                    // parede à frente: ela vira o chão
                    if (!SetFloor(side.normal))
                    {
                        return false;
                    }
                    pos = side.point;
                    speed = 0f;
                }
                else
                {
                    SetFloor(under.normal);
                    pos = under.point;
                }
            }
            else
            {
                // acabou o chão: procura a face da quina a partir do ponto de baixo (trás, esquerda, direita)
                speed = 0f;
                lineLength *= 3f;
                posA = posB;
                var left = Vector3.Cross(fwd, up);
                Vector3[] dirs = { -fwd, left, -left };
                bool found = false;
                foreach (var d in dirs)
                {
                    if (Physics.Linecast(posA, posA + d * lineLength, out var edge, Mask, QueryTriggerInteraction.Ignore))
                    {
                        if (!SetFloor(edge.normal))
                        {
                            return false;
                        }
                        pos = edge.point;
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    return false;
                }
            }
            pos += fwd * speed;
            return !Touching();
        }

        /// <summary>EnBomChu_UpdateFloorPoly: gira os eixos para a normal nova; false se a frente sumir (explode).</summary>
        private bool SetFloor(Vector3 normal)
        {
            if (Vector3.Angle(up, normal) < 0.05f)
            {
                return true;
            }
            var turned = Quaternion.FromToRotation(up, normal) * fwd;
            turned = Vector3.ProjectOnPlane(turned, normal);
            if (turned.sqrMagnitude < 1e-6f)
            {
                return false;
            }
            fwd = turned.normalized;
            up = normal;
            return true;
        }

        /// <summary>Encostou num monstro ou num jogador (o dono só depois de um instante)?</summary>
        private bool Touching()
        {
            var c = pos + up * 0.08f;
            int n = Physics.OverlapSphereNonAlloc(c, TouchRadius, touch, (1 << 3) | (1 << 19), QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var col = touch[i];
                if (col == null)
                {
                    continue;
                }
                var enemy = col.GetComponentInParent<EnemyAICollisionDetect>();
                if (enemy != null && enemy.mainScript != null && !enemy.mainScript.isEnemyDead)
                {
                    Plugin.Log.LogInfo($"Bombchu touched {enemy.mainScript.enemyType?.enemyName}.");
                    return true;
                }
                var player = col.GetComponentInParent<PlayerControllerB>();
                if (player != null && !player.isPlayerDead && player.isPlayerControlled && (player != thrower || age > OwnerSafeSeconds))
                {
                    Plugin.Log.LogInfo($"Bombchu touched {player.playerUsername}.");
                    return true;
                }
            }
            return false;
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (!crawling)
            {
                return;
            }
            float dt = Time.deltaTime;
            age += dt;
            fuseLeft -= dt;
            if (!remote)
            {
                clock += dt;
                while (clock >= Frame && crawling)
                {
                    clock -= Frame;
                    if (fuseLeft <= 0f || !StepCrawl())
                    {
                        BoomAndTell();
                        return;
                    }
                }
                sendClock += dt;
                if (sendClock >= SendEvery)
                {
                    sendClock = 0f;
                    SendPos();
                }
                shownPos = pos;
                var target = Quaternion.LookRotation(fwd, up);
                shownRot = Quaternion.RotateTowards(shownRot, target, TurnDegPerFrame / Frame * dt);
            }
            else
            {
                // visual: segue o dono; sem notícia muito depois do pavio, explode onde está
                shownPos = Vector3.Lerp(shownPos, netPos, 1f - Mathf.Exp(-12f * dt));
                if (netFwd.sqrMagnitude > 0.5f && netUp.sqrMagnitude > 0.5f)
                {
                    shownRot = Quaternion.Slerp(shownRot, Quaternion.LookRotation(netFwd, netUp), 1f - Mathf.Exp(-10f * dt));
                }
                pos = shownPos;
                if (fuseLeft < -2f)
                {
                    Explode();
                    return;
                }
            }
            // tremidinha de lado (visualJitter do OoT: 5 a 8 unidades)
            float jitter = (5f + Random.value * 3f) * unit * Mathf.Sin(age * 40f);
            transform.position = shownPos + shownRot * Vector3.right * jitter;
            transform.rotation = shownRot;
            Blink();
        }

        /// <summary>
        /// EnBomChu_Draw pisca o corpo (azul-escuro -> vermelho). Aqui a onda é suave e no máximo 2 vezes por segundo
        /// (o OoT pisca a cada frame no fim, rápido demais), e dá para desligar na config.
        /// </summary>
        private void Blink()
        {
            if (bodyMat == null)
            {
                return;
            }
            float t = 0f;
            if (ModConfig.BombchuBlink.Value)
            {
                float period = fuseLeft >= 2f ? 1f : 0.5f;
                float phase = Mathf.Repeat(age, period) / period;
                t = 1f - Mathf.Abs(phase * 2f - 1f);
            }
            var red = new Color(218f / 255f, 43f / 255f, 0f, bodyDark.a);
            var c = Color.Lerp(bodyDark, red, t);
            if (bodyMat.HasProperty("_BaseColor"))
            {
                bodyMat.SetColor("_BaseColor", c);
            }
            else
            {
                bodyMat.color = c;
            }
        }

        // ------------------------------------------------------------------
        // Explosão
        // ------------------------------------------------------------------

        private void BoomAndTell()
        {
            var at = pos;
            ulong id = NetworkObjectId;
            Net.ToHost("ChuUp", w =>
            {
                w.WriteValueSafe((byte)2);
                w.WriteValueSafe(id);
                w.WriteValueSafe(at);
            });
            Explode();
        }

        private void Explode()
        {
            if (exploded)
            {
                return;
            }
            exploded = true;
            crawling = false;
            grabbable = false;
            if (moveLoop != null)
            {
                moveLoop.Stop();
            }
            EnableItemMeshes(false);
            var visual = GetComponent<TrophyModel>();
            if (visual != null)
            {
                visual.enabled = false;
            }
            var scan = GetComponentInChildren<ScanNodeProperties>(true);
            if (scan != null)
            {
                scan.gameObject.SetActive(false);
            }
            var at = pos + up * 0.2f;
            transform.position = pos;
            ExplosionVisual(at);
            ModAudio.PlayAt("oot_bomb_explosion", at, 1f, 10f, 100f);
            float kill = Mathf.Max(0f, ModConfig.BombchuKillRadius.Value);
            float hurt = Mathf.Max(kill, ModConfig.BombchuDamageRadius.Value);
            Landmine.SpawnExplosion(at, spawnExplosionEffect: false, kill, hurt, Mathf.Max(0, ModConfig.BombchuDamage.Value), 40f);
            if (RoundManager.Instance != null)
            {
                bool closedShip = isInElevator && StartOfRound.Instance.hangarDoorsClosed;
                RoundManager.Instance.PlayAudibleNoise(at, 45f, 1f, 0, closedShip, 0);
            }
            Plugin.Log.LogInfo($"Bombchu exploded at {at} after {age:0.0} s (kill {kill:0.0} m, damage {hurt:0.0} m).");
        }

        private static void ExplosionVisual(Vector3 at)
        {
            var prefab = StartOfRound.Instance != null ? StartOfRound.Instance.explosionPrefab : null;
            if (prefab == null || RoundManager.Instance == null)
            {
                return;
            }
            bool wasActive = prefab.activeSelf;
            prefab.SetActive(false);
            var fx = Instantiate(prefab, at, Quaternion.Euler(-90f, 0f, 0f), RoundManager.Instance.mapPropsContainer.transform);
            prefab.SetActive(wasActive);
            foreach (var src in fx.GetComponentsInChildren<AudioSource>(true))
            {
                src.mute = true;
            }
            fx.SetActive(true);
            Destroy(fx, 10f);
        }

        public override void OnNetworkDespawn()
        {
            if (crawling && !exploded)
            {
                Explode();
            }
            base.OnNetworkDespawn();
        }

        // ------------------------------------------------------------------
        // Teste
        // ------------------------------------------------------------------

        /// <summary>Host (teste): bombchus na frente do jogador.</summary>
        public static void HostSpawn(PlayerControllerB p, int count = 1)
        {
            if (ItemDef == null || RoundManager.Instance == null || p == null)
            {
                return;
            }
            for (int i = 0; i < count; i++)
            {
                var flat = Quaternion.Euler(0f, (i - (count - 1) / 2f) * 20f, 0f) * p.transform.forward;
                flat.y = 0f;
                var at = p.transform.position + flat.normalized * 1.4f;
                if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    at = hit.point;
                }
                var go = Instantiate(ItemDef.spawnPrefab, at + Vector3.up * ItemDef.verticalOffset, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
                var g = go.GetComponent<GrabbableObject>();
                g.fallTime = 1f;
                g.hasHitGround = true;
                g.isInFactory = p.isInsideFactory;
                go.GetComponent<NetworkObject>().Spawn();
            }
            Plugin.Log.LogInfo($"Debug: {count} bombchu(s) spawned.");
        }
    }
}
