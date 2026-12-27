using BowserMod.Assets;
using BowserMod.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace BowserMod.Items
{
    /// <summary>
    /// O pinguim bebê do SM64 (Tuxie), como scrap de duas mãos que precisa de colo, como o bebê do Maneater:
    /// sozinho ele fica carente e chora (o choro atrai monstros) e anda por aí como no SM64 (pode sumir pela
    /// instalação ou ir para perto de monstros); no colo ele acalma, mas se estiver chorando só para depois de
    /// embalado ([LMB] segurado). Levar um golpe com ele no colo o assusta. Na nave fica quieto e parado.
    /// O host decide o humor e o passeio e manda a todos (mensagens PState); quem segura avisa embalar e susto.
    /// Mario segura como no SM64 (é um NPC: não dá para arremessar, só pôr no chão).
    /// </summary>
    internal class PenguinItem : GrabbableObject, ITrophy
    {
        public static Item ItemDef;

        private const float WalkSpeed = 0.9f;
        private const float RunSpeed = 1.8f;
        // chorando, para depois de embalado por este tempo
        private const float RockSeconds = 2.5f;
        private const float CryInterval = 1.4f;
        private const float SendInterval = 0.1f;

        public GlbModel Model => ModAssets.Penguin;
        public float Height => 0.7f;
        public string Jingle => null;
        public bool SpinsOnFloor => false;

        // humor (só o host mexe): segundos sem atenção (só embalar é atenção) e embalo seguido
        private float neglect;
        private float rockStreak;
        private float rockTimer;
        private bool rocking;
        private float turnTimer;
        // preso (ilha de NavMesh num lugar alto, só de pulo): pula para um chão mais baixo e ligado ao resto
        private Vector3 stuckAnchor;
        private float stuckTime;
        private bool hopping;
        private Vector3 hopFrom, hopTo;
        private float hopT;
        private float yaw;
        private float lastSend;
        private bool sentCrying;
        private bool sentWalking;

        // o que todos sabem (vem do host)
        private bool crying;
        private bool walking;

        // efeitos locais
        private float nextCry;
        private float nextStep;
        private int timesCried;
        private int lastHealth = -1;
        private int lastWedges = -1;
        private Animation anim;
        private string playing;
        private GameObject[] eyes;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.Penguin");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.5f, 0.7f, 0.45f);
            box.center = new Vector3(0f, 0.35f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.Penguin";
            item.itemName = "Baby penguin";
            item.isScrap = true;
            // mesma escala dos itens do jogo: o valor sorteado é multiplicado por ~0,4 ao aparecer
            item.minValue = Mathf.Max(1, ModConfig.PenguinValueMin.Value);
            item.maxValue = Mathf.Max(item.minValue + 1, ModConfig.PenguinValueMax.Value);
            item.weight = 1.1f;
            item.twoHanded = true;
            item.itemSpawnsOnGround = true;
            item.requiresBattery = false;
            // [LMB] embala: precisa do aviso de soltar o botão
            item.holdButtonUse = true;
            item.syncUseFunction = false;
            item.toolTips = new[] { "Rock : [LMB]" };
            item.canBeInspected = false;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.05f;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];

            var penguin = prefab.AddComponent<PenguinItem>();
            penguin.itemProperties = item;
            penguin.grabbable = true;
            penguin.grabbableToEnemies = true;
            prefab.AddComponent<TrophyModel>();

            ScanNode.Create(prefab.transform, new Vector3(0f, 0.35f, 0f), "Baby penguin", "Value: ???", 2, 1, 13);

            LethalLib.Modules.Items.RegisterScrap(item, Mathf.Max(0, ModConfig.PenguinRarity.Value), LethalLib.Modules.Levels.LevelTypes.All);
            ItemDef = item;
        }

        public static void RegisterMessages()
        {
            Net.On("PRockUp", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out bool on);
                var p = Find(id);
                if (p != null)
                {
                    p.rocking = on;
                }
            });
            Net.On("PScareUp", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                Find(id)?.HostScare();
            });
            Net.On("PState", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out bool cry);
                r.ReadValueSafe(out bool walk);
                r.ReadValueSafe(out Vector3 pos);
                r.ReadValueSafe(out float y);
                Find(id)?.OnState(cry, walk, pos, y);
            });
        }

        private static PenguinItem Find(ulong id)
        {
            var spawned = Net.Manager != null ? Net.Manager.SpawnManager : null;
            return spawned != null && spawned.SpawnedObjects.TryGetValue(id, out var obj) && obj != null ? obj.GetComponent<PenguinItem>() : null;
        }

        /// <summary>Host (tecla de teste F4): um pinguim no chão, com valor sorteado como um scrap normal.</summary>
        public static void HostSpawnAt(Vector3 position, bool inside)
        {
            if (!Net.IsHost || ItemDef == null || RoundManager.Instance == null)
            {
                return;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, position + Vector3.up * ItemDef.verticalOffset, Quaternion.identity,
                RoundManager.Instance.spawnedScrapContainer);
            var grabbable = go.GetComponent<GrabbableObject>();
            grabbable.fallTime = 1f;
            grabbable.hasHitGround = true;
            grabbable.isInFactory = inside;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            int value = (int)(Random.Range(ItemDef.minValue, ItemDef.maxValue) * RoundManager.Instance.scrapValueMultiplier);
            ScrapValue.HostSet(net, Mathf.Max(1, value));
        }

        public override void Start()
        {
            BowserRewards.FillFromVanilla(itemProperties, "Toilet paper");
            PaperHold.Copy(itemProperties, "Baby penguin");
            base.Start();
            SpawnFloor.Settle(this);
            yaw = transform.eulerAngles.y;
            turnTimer = Random.Range(1f, 3f);
            neglect = 0f;
        }

        public bool HeldPose(Bounds model, out Vector3 position, out Quaternion rotation, out float scale)
        {
            return PaperHold.Pose(model, 1.3f, out position, out rotation, out scale);
        }

        public Mesh HeldMesh(Mesh mesh) => null;

        /// <summary>[LMB] segurado embala (quem segura é dono do item e avisa o host).</summary>
        public override void ItemActivate(bool used, bool buttonDown = true)
        {
            base.ItemActivate(used, buttonDown);
            if (!IsOwner)
            {
                return;
            }
            if (playerHeldBy != null)
            {
                // a animação de embalar o bebê do Maneater
                playerHeldBy.playerBodyAnimator.SetInteger("RockBaby", buttonDown ? 1 : 0);
            }
            ulong id = NetworkObjectId;
            Net.ToHost("PRockUp", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(buttonDown);
            });
        }

        public override void DiscardItem()
        {
            if (playerHeldBy != null && IsOwner)
            {
                playerHeldBy.playerBodyAnimator.SetInteger("RockBaby", 0);
            }
            base.DiscardItem();
        }

        public override void Update()
        {
            base.Update();
            WatchHolder();
            if (Net.IsHost)
            {
                HostMood();
                HostWander();
                HostSend();
            }
            Effects();
        }

        // ------------------------------------------------------------------
        // Quem segura: susto quando leva um golpe
        // ------------------------------------------------------------------

        private void WatchHolder()
        {
            var local = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (!isHeld || playerHeldBy == null || playerHeldBy != local)
            {
                lastHealth = -1;
                lastWedges = -1;
                return;
            }
            int health = local.health;
            var mario = Mario.MarioPlayer.Local;
            int wedges = mario != null && mario.Player == local ? mario.Wedges : -1;
            bool hurt = (lastHealth >= 0 && health < lastHealth) || (lastWedges >= 0 && wedges >= 0 && wedges < lastWedges);
            lastHealth = health;
            lastWedges = wedges;
            if (hurt)
            {
                ulong id = NetworkObjectId;
                Net.ToHost("PScareUp", w => w.WriteValueSafe(id));
            }
        }

        // ------------------------------------------------------------------
        // Host: humor e passeio
        // ------------------------------------------------------------------

        private bool InShip => isInShipRoom || isInElevator;

        private void HostScare()
        {
            StartCrying("scared: its holder was hurt");
        }

        private void StartCrying(string why)
        {
            if (!crying)
            {
                Plugin.Log.LogInfo($"Penguin starts crying ({why}).");
            }
            crying = true;
            rockTimer = 0f;
        }

        /// <summary>
        /// Um bebê que exige atenção (qualquer lugar, nave inclusive): só embalar ([LMB] no colo) conta. Passou
        /// PatienceSeconds sem embalo, no chão ou no colo, chora. Chorando, para depois de RockSeconds de embalo.
        /// Embalar sem parar por mais de OverRockSeconds também faz chorar (enjoou): embale aos pouquinhos.
        /// </summary>
        private void HostMood()
        {
            float dt = Time.deltaTime;
            bool rockingNow = rocking && isHeld && playerHeldBy != null && !isPocketed;
            if (!rockingNow)
            {
                rocking = false;
                rockTimer = 0f;
                rockStreak = 0f;
                neglect += dt;
                if (neglect >= Mathf.Max(0.5f, ModConfig.PenguinPatienceSeconds.Value))
                {
                    StartCrying(isPocketed ? "put away and ignored" : isHeld ? "held but not rocked" : "left alone");
                }
                return;
            }
            neglect = 0f;
            rockStreak += dt;
            if (crying)
            {
                rockTimer += dt;
                if (rockTimer >= RockSeconds)
                {
                    crying = false;
                    rockTimer = 0f;
                    Plugin.Log.LogInfo("Penguin calmed down (rocked).");
                }
                return;
            }
            if (rockStreak > Mathf.Max(RockSeconds + 0.5f, ModConfig.PenguinOverRockSeconds.Value))
            {
                StartCrying("rocked too much");
                rockStreak = 0f;
            }
        }

        /// <summary>
        /// Solto no chão (na nave também), anda como o Tuxie: vira de vez em quando, desvia de parede e de beirada. Só anda
        /// pelo NavMesh (como os monstros): um raio só deixava passar por porta, fresta e parede de uma face,
        /// e ele ia parar no vão entre as salas. O scrap da instalação nasce sem pai (posição no mundo).
        /// </summary>
        private void HostWander()
        {
            bool free = !isHeld && !isHeldByEnemy && hasHitGround && fallTime >= 1f && parentObject == null;
            if (!free || !ModConfig.PenguinWanders.Value)
            {
                walking = false;
                return;
            }
            walking = true;
            float dt = Time.deltaTime;
            if (hopping)
            {
                Hop(dt);
                return;
            }
            var feetNow = transform.position - Vector3.up * itemProperties.verticalOffset;
            if (Vector3.Distance(feetNow, stuckAnchor) > 0.6f)
            {
                stuckAnchor = feetNow;
                stuckTime = 0f;
            }
            stuckTime += dt;
            if (stuckTime > 3f)
            {
                stuckTime = 0f;
                stuckAnchor = feetNow;
                TryHopDown(feetNow);
                if (hopping)
                {
                    return;
                }
            }
            turnTimer -= dt;
            if (turnTimer <= 0f)
            {
                yaw += Random.Range(-100f, 100f);
                turnTimer = Random.Range(2f, 5f);
            }
            var forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var pos = transform.position;
            var feet = pos - Vector3.up * itemProperties.verticalOffset;
            if (!NavMesh.SamplePosition(feet, out var here, 1f, NavMesh.AllAreas))
            {
                // fora do NavMesh (prateleira, lugar de pulo): o "preso" acima faz ele pular para baixo
                return;
            }
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            if (Physics.Raycast(feet + Vector3.up * 0.3f, forward, 0.45f, mask, QueryTriggerInteraction.Ignore) ||
                NavMesh.Raycast(here.position, here.position + forward * 0.45f, out _, NavMesh.AllAreas))
            {
                yaw += Random.Range(120f, 240f);
                return;
            }
            var next = feet + forward * ((crying ? RunSpeed : WalkSpeed) * dt);
            if (!Physics.Raycast(next + Vector3.up * 0.5f, Vector3.down, out var hit, 1.1f, mask, QueryTriggerInteraction.Ignore) ||
                hit.point.y < feet.y - 0.5f)
            {
                // beirada: volta
                yaw += Random.Range(150f, 210f);
                return;
            }
            targetFloorPosition = ToLocal(hit.point + Vector3.up * itemProperties.verticalOffset);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        /// <summary>
        /// Procura, até 5 m em volta, um chão de NavMesh mais baixo (ou qualquer um, se ele está fora do NavMesh) que
        /// chegue a um nó de IA da fase (não outra ilha) e sem parede no meio; achou, pula.
        /// </summary>
        private void TryHopDown(Vector3 feet)
        {
            bool onMesh = NavMesh.SamplePosition(feet, out _, 1f, NavMesh.AllAreas);
            var anchor = MainNode(feet);
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            Vector3? best = null;
            float bestScore = float.MaxValue;
            for (int ring = 1; ring <= 4; ring++)
            {
                float radius = ring * 1.25f;
                for (int i = 0; i < 16; i++)
                {
                    var probe = feet + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward * radius + Vector3.down * 1.5f;
                    if (!NavMesh.SamplePosition(probe, out var hit, 2.5f, NavMesh.AllAreas))
                    {
                        continue;
                    }
                    var p = hit.position;
                    if ((onMesh && p.y > feet.y - 0.8f) || p.y < feet.y - 6f)
                    {
                        continue;
                    }
                    if (Physics.Linecast(feet + Vector3.up * 0.4f, p + Vector3.up * 0.4f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    if (anchor.HasValue)
                    {
                        var path = new NavMeshPath();
                        if (!NavMesh.CalculatePath(p, anchor.Value, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                        {
                            continue;
                        }
                    }
                    float score = Vector3.Distance(Flat(p), Flat(feet));
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = p;
                    }
                }
            }
            if (!best.HasValue)
            {
                return;
            }
            hopping = true;
            hopT = 0f;
            hopFrom = feet;
            hopTo = best.Value;
            var dir = Flat(hopTo - hopFrom);
            if (dir.sqrMagnitude > 0.01f)
            {
                yaw = Quaternion.LookRotation(dir).eulerAngles.y;
            }
            Plugin.Log.LogInfo($"Penguin was stuck at {feet}; hopping down to {hopTo}.");
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>O nó de IA (dentro ou fora) mais perto: a parte "de verdade" do NavMesh da fase.</summary>
        private Vector3? MainNode(Vector3 from)
        {
            var rm = RoundManager.Instance;
            if (rm == null || InShip)
            {
                return null;
            }
            var nodes = isInFactory ? rm.insideAINodes : rm.outsideAINodes;
            if (nodes == null || nodes.Length == 0)
            {
                return null;
            }
            GameObject best = null;
            float bd = float.MaxValue;
            foreach (var n in nodes)
            {
                if (n == null)
                {
                    continue;
                }
                float d = Vector3.Distance(n.transform.position, from);
                if (d < bd)
                {
                    bd = d;
                    best = n;
                }
            }
            if (best == null || !NavMesh.SamplePosition(best.transform.position, out var h, 3f, NavMesh.AllAreas))
            {
                return null;
            }
            return h.position;
        }

        /// <summary>O pulinho: um arco de 0,7 s (sobe um pouco e cai no chão escolhido).</summary>
        private void Hop(float dt)
        {
            hopT = Mathf.Min(1f, hopT + dt / 0.7f);
            var p = Vector3.Lerp(hopFrom, hopTo, hopT) + Vector3.up * (Mathf.Sin(hopT * Mathf.PI) * 0.6f);
            targetFloorPosition = ToLocal(p + Vector3.up * itemProperties.verticalOffset);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (hopT >= 1f)
            {
                hopping = false;
                stuckAnchor = hopTo;
                stuckTime = 0f;
            }
        }

        // orientação no colo em relação ao corpo de quem segura (o embalo mantém esta)
        private Quaternion? holdRelative;

        /// <summary>
        /// Embalar ([LMB]) toca a animação do bebê do Maneater, que gira a mão: o pinguim, preso à mão com a
        /// pegada do papel higiênico, ficava de cabeça para baixo. Embalando, ele mantém a orientação que tinha
        /// no colo (relativa ao corpo), balançando um pouco.
        /// </summary>
        public override void LateUpdate()
        {
            base.LateUpdate();
            if (!isHeld || isPocketed || playerHeldBy == null)
            {
                holdRelative = null;
                return;
            }
            var body = playerHeldBy.transform;
            if (playerHeldBy.playerBodyAnimator.GetInteger("RockBaby") != 1)
            {
                holdRelative = Quaternion.Inverse(body.rotation) * transform.rotation;
                return;
            }
            if (holdRelative.HasValue)
            {
                transform.rotation = body.rotation * holdRelative.Value * Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 5f) * 10f);
            }
        }

        private Vector3 ToLocal(Vector3 world) => transform.parent != null ? transform.parent.InverseTransformPoint(world) : world;

        private void HostSend()
        {
            bool changed = crying != sentCrying || walking != sentWalking;
            if (!changed && !(walking && Time.time - lastSend >= SendInterval))
            {
                return;
            }
            lastSend = Time.time;
            sentCrying = crying;
            sentWalking = walking;
            ulong id = NetworkObjectId;
            bool cry = crying, walk = walking;
            var pos = transform.position;
            float y = yaw;
            Net.ToAll("PState", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(cry);
                w.WriteValueSafe(walk);
                w.WriteValueSafe(pos);
                w.WriteValueSafe(y);
            }, changed ? NetworkDelivery.Reliable : NetworkDelivery.UnreliableSequenced);
        }

        private void OnState(bool cry, bool walk, Vector3 pos, float y)
        {
            crying = cry;
            walking = walk;
            if (Net.IsHost)
            {
                return;
            }
            yaw = y;
            if (walk && !isHeld && !isHeldByEnemy && fallTime >= 1f)
            {
                targetFloorPosition = ToLocal(pos);
                transform.rotation = Quaternion.Euler(0f, y, 0f);
            }
        }

        // ------------------------------------------------------------------
        // Todos: choro, passinhos, animação e olhos
        // ------------------------------------------------------------------

        private void Effects()
        {
            if (crying && Time.time >= nextCry)
            {
                nextCry = Time.time + CryInterval * Random.Range(0.85f, 1.15f);
                ModAudio.PlayAt("penguin_cry", transform.position + Vector3.up * 0.4f, 0.9f, 3f, 35f);
                // como o choro do bebê do Maneater: os monstros escutam
                if (RoundManager.Instance != null)
                {
                    timesCried++;
                    RoundManager.Instance.PlayAudibleNoise(transform.position, 22f, 0.9f, timesCried, InShip && StartOfRound.Instance.hangarDoorsClosed, 0);
                }
            }
            bool moving = walking && !isHeld;
            if (moving && Time.time >= nextStep)
            {
                nextStep = Time.time + (crying ? 0.2f : 0.33f);
                ModAudio.PlayAt("penguin_walk", transform.position, 0.5f, 2f, 15f);
            }
            UpdateModel(moving);
        }

        private void UpdateModel(bool moving)
        {
            var root = GetComponent<TrophyModel>()?.ModelRoot;
            if (root == null)
            {
                return;
            }
            if (anim == null)
            {
                anim = root.GetComponentInChildren<Animation>();
                var cases = new GameObject[5];
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    int i = t.name.LastIndexOf("_case");
                    if (i >= 0 && int.TryParse(t.name.Substring(i + 5), out int n) && n >= 0 && n < cases.Length)
                    {
                        cases[n] = t.gameObject;
                    }
                }
                eyes = cases;
            }
            // chorando no colo ele se debate (as perninhas do andar)
            string want = moving || (crying && isHeld) ? "walk" : "idle";
            if (anim != null && want != playing && anim.GetClip(want) != null)
            {
                playing = want;
                anim[want].wrapMode = WrapMode.Loop;
                anim.CrossFade(want, 0.15f);
            }
            if (anim != null && playing == "walk")
            {
                anim["walk"].speed = crying ? 1.8f : 1f;
            }
            // olhos: abertos (caso 0) ou fechados chorando (caso 2)
            if (eyes != null && eyes[0] != null && eyes[2] != null)
            {
                eyes[0].SetActive(!crying);
                eyes[2].SetActive(crying);
            }
        }
    }
}
