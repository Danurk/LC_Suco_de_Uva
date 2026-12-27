using System.Collections;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// A granada de mão do Resident Evil 4, na loja, para qualquer jogador. [LMB] arremessa na direção da câmera
    /// (um pouco para cima, como o h_ang de 15° do RE4); o pavio conta do arremesso (RE4: 45 frames = 1,5 s), a
    /// granada quica pelas paredes devolvendo metade da velocidade (cSubWep::bounce) e explode no tempo, onde estiver.
    ///
    /// Bom e ruim ao mesmo tempo: a explosão do RE4 tem 6 m de raio e não escolhe lado (o próprio jogador e a equipe
    /// morrem perto dela), quica de volta numa parede próxima e o estrondo chama os monstros de longe. É também o
    /// jeito "oficial" de arrombar a persiana Q-2 da instalação atrás da parede da Company (qualquer explosão serve).
    ///
    /// Rede: quem arremessa calcula a trajetória inteira (física determinística em passos de 1/30 s) e manda início,
    /// velocidade e o ponto da explosão; os outros repetem a mesma física só para o visual e explodem no ponto
    /// recebido. O dano é o da mina do jogo (Landmine.SpawnExplosion), que cada cliente aplica no seu jogador e nos
    /// monstros de que é dono, como o jogo faz. O host remove o objeto de rede depois.
    /// </summary>
    internal class Re4GrenadeItem : GrabbableObject, ITrophy
    {
        public static Item ItemDef { get; private set; }

        // física do RE4 (objSubWep.cpp; 1 unidade = 1 mm, 30 frames/s): gravidade 20/frame² = 18 m/s², raio 50
        private const float Gravity = 18f;
        private const float Radius = 0.05f;
        private const float Step = 1f / 30f;
        private const float UpTilt = 12f;
        private const int MaxBounceSounds = 4;

        public GlbModel Model => ModAssets.Re4Grenade;
        public float Height => 0.15f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        private bool flying, exploded;
        private float flightTime, fuse;
        private Vector3 simPos, simVel, boomAt, spinAxis;
        private float simClock, spin;
        private int bounceSounds;
        private Quaternion flightRot;

        // ------------------------------------------------------------------
        // Registro
        // ------------------------------------------------------------------

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.Re4Grenade");
            prefab.layer = 6; // Props
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.14f, 0.17f, 0.14f);
            box.center = new Vector3(0f, 0.085f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.Re4Grenade";
            // uma palavra só: o terminal aceita "grenade" exato (a do jogo é "stun-grenade")
            item.itemName = "Grenade";
            item.isScrap = false;
            item.creditsWorth = Mathf.Max(1, ModConfig.GrenadePrice.Value);
            item.weight = 1.04f;
            item.twoHanded = false;
            item.itemSpawnsOnGround = true;
            item.holdButtonUse = false;
            item.syncUseFunction = false;
            item.requiresBattery = false;
            item.canBeInspected = false;
            item.toolTips = new[] { "Throw : [LMB]" };
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var g = prefab.AddComponent<Re4GrenadeItem>();
            g.itemProperties = item;
            g.grabbable = true;
            g.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();

            ScanNode.Create(prefab.transform, new Vector3(0f, 0.09f, 0f), "Grenade", "Hand grenade", ScanNode.Danger, 1, 13);

            var info = ScriptableObject.CreateInstance<TerminalNode>();
            info.name = "BowserMod.Re4GrenadeInfo";
            info.clearPreviousText = true;
            info.displayText = "HAND GRENADE\n\n" +
                               "A fragmentation grenade, straight from rural Spain. Press [LMB] to throw it where you look; " +
                               "aim higher to throw it farther.\n\n" +
                               "The fuse runs for 1.5 seconds from the throw, wherever it ends up. It bounces off walls " +
                               "(sometimes right back at you), kills anyone close to the blast, hurts anyone within 6 meters, " +
                               "and every creature nearby will hear it.\n\n" +
                               "Blasts open weak doors and shutters.\n\n";
            LethalLib.Modules.Items.RegisterShopItem(item, null, null, info, item.creditsWorth);
            ItemDef = item;

            Net.On("GrenThrowUp", OnThrowUp);
            Net.On("GrenThrow", (s, r) => OnThrow(r));
        }

        // ------------------------------------------------------------------
        // Item
        // ------------------------------------------------------------------

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Stun grenade");
            base.Start();
        }

        /// <summary>Na mão: o centro da granada na palma.</summary>
        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            rotation = Quaternion.identity;
            scale = 1f;
            position = -model.center;
            return true;
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!buttonDown || !IsOwner || flying || exploded)
            {
                return;
            }
            var p = playerHeldBy;
            if (p == null || p.isPlayerDead || p.gameplayCamera == null)
            {
                return;
            }
            var cam = p.gameplayCamera.transform;
            var dir = Quaternion.AngleAxis(-UpTilt, cam.right) * cam.forward;
            var start = cam.position + cam.forward * 0.35f + cam.right * 0.15f - cam.up * 0.12f;
            // sem atravessar a parede logo à frente (o RE4 puxa a granada 50 cm para trás nesse caso)
            if (Physics.Linecast(cam.position, start, out var wall, Mask, QueryTriggerInteraction.Ignore))
            {
                start = wall.point + wall.normal * (Radius + 0.02f);
            }
            var vel = dir * Mathf.Clamp(ModConfig.GrenadeThrowSpeed.Value, 2f, 40f);
            float fuseSeconds = Mathf.Clamp(ModConfig.GrenadeFuse.Value, 0.3f, 10f);
            var boom = Simulate(start, vel, fuseSeconds);

            // tira da mão do jeito do jogo (animação de arremesso, slot vazio, rede); o voo é nosso
            p.DiscardHeldObject(placeObject: true, parentObjectTo: null, placePosition: boom, matchRotationOfParent: false);
            Launch(start, vel, boom, fuseSeconds);
            int index = (int)p.playerClientId;
            ulong id = NetworkObjectId;
            Net.ToHost("GrenThrowUp", w =>
            {
                w.WriteValueSafe((byte)index);
                w.WriteValueSafe(id);
                w.WriteValueSafe(start);
                w.WriteValueSafe(vel);
                w.WriteValueSafe(boom);
                w.WriteValueSafe(fuseSeconds);
            });
            Plugin.Log.LogInfo($"{p.playerUsername} threw a grenade ({vel.magnitude:0.0} m/s); it will blow {Vector3.Distance(start, boom):0.0} m away in {fuseSeconds:0.0} s.");
        }

        private static int Mask => Mario.MarioSurfaces.CollisionMask();

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        private static void OnThrowUp(ulong sender, FastBufferReader r)
        {
            if (!Net.IsHost)
            {
                return;
            }
            r.ReadValueSafe(out byte index);
            r.ReadValueSafe(out ulong id);
            r.ReadValueSafe(out Vector3 start);
            r.ReadValueSafe(out Vector3 vel);
            r.ReadValueSafe(out Vector3 boom);
            r.ReadValueSafe(out float fuseSeconds);
            if (!Net.Owns(sender, index) || Find(id) == null)
            {
                return;
            }
            Net.ToAll("GrenThrow", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(start);
                w.WriteValueSafe(vel);
                w.WriteValueSafe(boom);
                w.WriteValueSafe(fuseSeconds);
            }, except: sender);
            var g = Find(id);
            if (g != null)
            {
                g.StartCoroutine(g.HostDespawnLater(fuseSeconds + 2.5f));
            }
        }

        private static void OnThrow(FastBufferReader r)
        {
            r.ReadValueSafe(out ulong id);
            r.ReadValueSafe(out Vector3 start);
            r.ReadValueSafe(out Vector3 vel);
            r.ReadValueSafe(out Vector3 boom);
            r.ReadValueSafe(out float fuseSeconds);
            var g = Find(id);
            if (g != null && !g.flying && !g.exploded)
            {
                g.Launch(start, vel, boom, fuseSeconds);
            }
        }

        private static Re4GrenadeItem Find(ulong id)
        {
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return null;
            }
            return obj.GetComponent<Re4GrenadeItem>();
        }

        private IEnumerator HostDespawnLater(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (Net.IsHost && NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
        }

        // ------------------------------------------------------------------
        // Voo
        // ------------------------------------------------------------------

        private void Launch(Vector3 start, Vector3 vel, Vector3 boom, float fuseSeconds)
        {
            flying = true;
            grabbable = false;
            flightTime = 0f;
            simClock = 0f;
            fuse = fuseSeconds;
            simPos = start;
            simVel = vel;
            boomAt = boom;
            bounceSounds = 0;
            spin = 0f;
            // gira em volta de um eixo de lado, como o rot_spd aleatório do RE4
            spinAxis = Vector3.Cross(Vector3.up, vel.sqrMagnitude > 0.01f ? vel.normalized : Vector3.forward);
            if (spinAxis.sqrMagnitude < 0.01f)
            {
                spinAxis = Vector3.right;
            }
            spinAxis.Normalize();
            flightRot = Quaternion.LookRotation(Vector3.ProjectOnPlane(vel, Vector3.up).sqrMagnitude > 0.01f ? Vector3.ProjectOnPlane(vel, Vector3.up) : Vector3.forward);
            EnableItemMeshes(true);
            ModAudio.PlayAt("re4_grenade_throw", start, 0.9f, 2f, 25f);
        }

        /// <summary>A trajetória inteira até o pavio acabar; devolve o ponto da explosão.</summary>
        private static Vector3 Simulate(Vector3 pos, Vector3 vel, float seconds)
        {
            int steps = Mathf.CeilToInt(seconds / Step);
            for (int i = 0; i < steps; i++)
            {
                StepPhysics(ref pos, ref vel, out _);
            }
            return pos;
        }

        /// <summary>
        /// Um passo de 1/30 s: gravidade, movimento por SphereCast e, na batida, reflexo com metade da velocidade
        /// (cSubWep::bounce). No chão, quando já quase não quica, rola com atrito até parar.
        /// </summary>
        private static void StepPhysics(ref Vector3 pos, ref Vector3 vel, out float hitSpeed)
        {
            hitSpeed = 0f;
            vel.y -= Gravity * Step;
            var move = vel * Step;
            float dist = move.magnitude;
            if (dist < 1e-5f)
            {
                return;
            }
            var dir = move / dist;
            if (Physics.SphereCast(pos, Radius, dir, out var hit, dist, Mask, QueryTriggerInteraction.Ignore))
            {
                pos += dir * Mathf.Max(0f, hit.distance - 0.002f);
                var n = hit.normal;
                float into = -Vector3.Dot(vel, n);
                if (into <= 0f)
                {
                    pos += move;
                    return;
                }
                hitSpeed = into;
                if (n.y > 0.7f && into < 1.2f)
                {
                    // parado no chão: tira a parte que entra no piso e rola
                    vel += n * into;
                    vel *= 0.82f;
                    if (vel.sqrMagnitude < 0.0025f)
                    {
                        vel = Vector3.zero;
                    }
                    hitSpeed = 0f;
                }
                else
                {
                    vel = Vector3.Reflect(vel, n) * 0.5f;
                }
                pos += n * 0.002f;
            }
            else
            {
                pos += move;
            }
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (!flying)
            {
                return;
            }
            float dt = Time.deltaTime;
            flightTime += dt;
            simClock += dt;
            while (simClock >= Step)
            {
                simClock -= Step;
                StepPhysics(ref simPos, ref simVel, out float hitSpeed);
                if (hitSpeed > 1.2f && bounceSounds < MaxBounceSounds)
                {
                    bounceSounds++;
                    ModAudio.PlayAt("re4_grenade_bounce", simPos, Mathf.Clamp01(hitSpeed / 6f) * 0.9f + 0.1f, 2f, 20f);
                }
            }
            float roll = simVel.magnitude;
            spin += roll * dt * 360f / (2f * Mathf.PI * 0.045f) * 0.35f;
            transform.position = simPos - Vector3.up * Radius;
            transform.rotation = Quaternion.AngleAxis(spin, spinAxis) * flightRot;
            if (flightTime >= fuse)
            {
                Explode();
            }
        }

        // ------------------------------------------------------------------
        // Explosão
        // ------------------------------------------------------------------

        private void Explode()
        {
            if (exploded)
            {
                return;
            }
            exploded = true;
            flying = false;
            grabbable = false;
            EnableItemMeshes(false);
            // o TrophyModel religaria as malhas "escondidas sem motivo" depois de meio segundo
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
            var at = boomAt + Vector3.up * 0.2f;
            transform.position = boomAt;
            ExplosionVisual(at);
            ModAudio.PlayAt("re4_grenade_blast", at, 1f, 10f, 110f);
            float kill = Mathf.Max(0f, ModConfig.GrenadeKillRadius.Value);
            float hurt = Mathf.Max(kill, ModConfig.GrenadeDamageRadius.Value);
            Landmine.SpawnExplosion(at, spawnExplosionEffect: false, kill, hurt, Mathf.Max(0, ModConfig.GrenadeDamage.Value), 45f);
            if (RoundManager.Instance != null)
            {
                bool closedShip = isInElevator && StartOfRound.Instance.hangarDoorsClosed;
                RoundManager.Instance.PlayAudibleNoise(at, 50f, 1f, 0, closedShip, 0);
            }
            Plugin.Log.LogInfo($"Grenade exploded at {at} (kill {kill:0.0} m, damage {hurt:0.0} m).");
        }

        /// <summary>A explosão visual do jogo (a da mina), sem o som dela: o som é o do RE4.</summary>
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

        /// <summary>O host tirou da rede antes do pavio acabar aqui (atraso): explode agora, para ninguém ficar sem.</summary>
        public override void OnNetworkDespawn()
        {
            if (flying && !exploded)
            {
                Explode();
            }
            base.OnNetworkDespawn();
        }

        // ------------------------------------------------------------------
        // Teste
        // ------------------------------------------------------------------

        /// <summary>Host (teste): uma granada na frente do jogador.</summary>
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
            Plugin.Log.LogInfo($"Debug: {count} grenade(s) spawned.");
        }
    }
}
