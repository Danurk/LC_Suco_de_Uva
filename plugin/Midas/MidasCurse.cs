using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Midas
{
    /// <summary>
    /// Itens amaldiçoados do Midas, em qualquer lua: com [Midas] CurseChance (35%) por lua, o host escolhe uma sucata
    /// dentro da facility. Quem tenta pegar vira estátua de ouro e morre; a estátua é sucata cara e pesada que os
    /// outros podem levar. A maldição não acaba: o item mata quem mais encostar. Duas pistas: no monitor da nave o
    /// ponto desse item é dourado em vez da cor normal da sucata, e de perto sai dele um pó de ouro bem fraco (MidasGlint). Um bicho que o pegue
    /// (Hoarding Bug, Baboon Hawk) também vira estátua (MidasCreature).
    /// </summary>
    [HarmonyPatch]
    internal static class MidasCurse
    {
        private static readonly Color RadarGold = new Color(1f, 0.86f, 0.1f, 1f);
        private static readonly Dictionary<int, (Mesh mesh, float time)> baked = new Dictionary<int, (Mesh, float)>();

        public static void Register()
        {
            MidasCreature.Register();
            Net.On("MidasCurse", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                StartOfRound.Instance?.StartCoroutine(MarkWhenReady(id));
            });
            Net.On("MidasTouchUp", (s, r) =>
            {
                r.ReadValueSafe(out int player);
                r.ReadValueSafe(out Vector3 pos);
                r.ReadValueSafe(out float yaw);
                if (Net.IsHost && Net.Owns(s, player))
                {
                    Net.ToAll("MidasTouch", w => WriteTouch(w, player, pos, yaw));
                }
            });
            Net.On("MidasTouch", (s, r) =>
            {
                r.ReadValueSafe(out int player);
                r.ReadValueSafe(out Vector3 pos);
                r.ReadValueSafe(out float yaw);
                OnTouch(player, pos, yaw);
            });
            Net.On("MidasStatueName", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out string name);
                if (Net.Manager != null && Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj != null)
                {
                    obj.GetComponent<MidasStatueItem>()?.SetName(name);
                }
            });
            Net.On("MidasStatue", (s, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out int player);
                StartOfRound.Instance?.StartCoroutine(DressStatue(id, player));
            });
        }

        public static bool IsCursed(GrabbableObject g) => g != null && g.GetComponent<MidasCurseTag>() != null;

        // ------------------------------------------------------------------
        // Host: escolhe o item da lua
        // ------------------------------------------------------------------

        [HarmonyPostfix]
        [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.SpawnScrapInLevel))]
        private static void AfterScrap(RoundManager __instance)
        {
            if (Net.IsHost)
            {
                __instance.StartCoroutine(HostPick());
            }
        }

        private static IEnumerator HostPick()
        {
            yield return new WaitForSeconds(3f);
            var sor = StartOfRound.Instance;
            var rng = new System.Random(sor.randomMapSeed ^ 0x6D1DA5);
            float chance = Mathf.Clamp01(ModConfig.MidasCurseChance.Value);
            if (rng.NextDouble() >= chance)
            {
                Plugin.Log.LogInfo($"Midas: no cursed item on this moon (chance {chance:0.00}).");
                yield break;
            }
            var pool = Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID)
                .Where(g => g != null && g.itemProperties != null && g.itemProperties.isScrap && g.isInFactory && g.transform.position.y < -80f && !g.isInShipRoom && !g.isHeld
                            && !(g is RagdollGrabbableObject) && !(g is LungProp) && !(g is MidasStatueItem) && !IsCursed(g)
                            && g.NetworkObject != null && g.NetworkObject.IsSpawned)
                .ToList();
            if (pool.Count == 0)
            {
                yield break;
            }
            var pick = pool[rng.Next(pool.Count)];
            ulong id = pick.NetworkObject.NetworkObjectId;
            Net.ToAll("MidasCurse", w => w.WriteValueSafe(id));
            Plugin.Log.LogInfo($"Midas: cursed {pick.itemProperties.itemName} at {pick.transform.position}.");
        }

        private static IEnumerator MarkWhenReady(ulong id)
        {
            GrabbableObject g = null;
            for (float t = 0f; t < 10f; t += 0.25f)
            {
                if (Net.Manager != null && Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj != null)
                {
                    g = obj.GetComponentInChildren<GrabbableObject>();
                    if (g != null)
                    {
                        break;
                    }
                }
                yield return new WaitForSeconds(0.25f);
            }
            if (g == null || IsCursed(g))
            {
                yield break;
            }
            MidasGlint.Create(g.gameObject.AddComponent<MidasCurseTag>());
            // o ícone do radar nasce no Start do item: espera ele existir para pintar de dourado
            for (float t = 0f; t < 10f && g != null && g.radarIcon == null; t += 0.25f)
            {
                yield return new WaitForSeconds(0.25f);
            }
            if (g != null && g.radarIcon != null)
            {
                PaintRadar(g.radarIcon);
            }
        }

        private static bool radarLogged;

        /// <summary>
        /// O ponto do item no monitor fica dourado. Mantém a intensidade de cada cor do ícone original (o primeiro
        /// teste pôs um dourado forte demais e no monitor ele estourou para vermelho); só troca o tom.
        /// </summary>
        private static void PaintRadar(Transform icon)
        {
            foreach (var r in icon.GetComponentsInChildren<Renderer>(true))
            {
                if (r is SpriteRenderer sprite)
                {
                    // o sprite já é magenta na imagem e a cor multiplica: magenta x ouro = vermelho. Uma cópia branca
                    // do mesmo formato, pintada de ouro, fica dourada de verdade.
                    var white = WhiteSprite(sprite.sprite);
                    if (white != null)
                    {
                        sprite.sprite = white;
                    }
                    sprite.color = RadarGold;
                    if (!radarLogged)
                    {
                        radarLogged = true;
                        Plugin.Log.LogInfo($"Midas: radar icon {r.name} is a sprite ({(white != null ? "white copy made" : "no copy")}) -> gold.");
                    }
                    continue;
                }
                var m = r.material;
                var log = new List<string>();
                foreach (var prop in new[] { "_UnlitColor", "_BaseColor", "_Color", "_EmissiveColor", "_EmissionColor" })
                {
                    if (m.HasProperty(prop))
                    {
                        var c = m.GetColor(prop);
                        log.Add($"{prop}={c}");
                        m.SetColor(prop, Retint(c));
                    }
                }
                if (!radarLogged)
                {
                    radarLogged = true;
                    Plugin.Log.LogInfo($"Midas: radar icon {r.name} ({m.shader.name}): {string.Join(", ", log)} -> gold.");
                }
            }
        }

        private static readonly Dictionary<Sprite, Sprite> whiteSprites = new Dictionary<Sprite, Sprite>();

        /// <summary>O mesmo sprite em branco (mantém o recorte pelo alfa). Lido por uma RenderTexture: a textura do
        /// jogo não é legível direto.</summary>
        private static Sprite WhiteSprite(Sprite s)
        {
            if (s == null || s.texture == null)
            {
                return null;
            }
            if (whiteSprites.TryGetValue(s, out var cached))
            {
                return cached;
            }
            Sprite result = null;
            try
            {
                var src = s.texture;
                var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
                var prev = RenderTexture.active;
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false) { filterMode = src.filterMode, wrapMode = TextureWrapMode.Clamp };
                tex.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                var px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    px[i] = new Color32(255, 255, 255, px[i].a);
                }
                tex.SetPixels32(px);
                tex.Apply();
                result = Sprite.Create(tex, s.rect, new Vector2(s.pivot.x / s.rect.width, s.pivot.y / s.rect.height), s.pixelsPerUnit);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Midas: could not copy the radar sprite: " + e.Message);
            }
            whiteSprites[s] = result;
            return result;
        }

        private static Color Retint(Color c)
        {
            float k = Mathf.Max(c.r, c.g, c.b);
            if (k <= 0.0001f)
            {
                return c;
            }
            return new Color(RadarGold.r * k, RadarGold.g * k, RadarGold.b * k, c.a);
        }

        /// <summary>Teste (host, Shift+Delete): uma sucata aleatória da lua, 2 m à frente, já amaldiçoada.</summary>
        public static void DebugSpawnCursed(PlayerControllerB p, Item what = null)
        {
            var level = RoundManager.Instance != null ? RoundManager.Instance.currentLevel : null;
            var options = level != null ? level.spawnableScrap.Where(s => s != null && s.spawnableItem != null && s.spawnableItem.spawnPrefab != null).ToList() : null;
            if (options == null || options.Count == 0)
            {
                HUDManager.Instance.DisplayTip("Midas", "No scrap list on this moon.");
                return;
            }
            var item = what != null ? what : options[Random.Range(0, options.Count)].spawnableItem;
            var flat = p.transform.forward;
            flat.y = 0f;
            var at = p.transform.position + flat.normalized * 2f + Vector3.up * 0.5f;
            if (Physics.Raycast(at + Vector3.up, Vector3.down, out var hit, 6f, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
            {
                at = hit.point + Vector3.up * item.verticalOffset;
            }
            var go = Object.Instantiate(item.spawnPrefab, at, Quaternion.identity, RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<GrabbableObject>();
            g.fallTime = 0f;
            g.isInFactory = p.isInsideFactory;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            ScrapValue.HostSet(net, Random.Range(item.minValue, item.maxValue + 1) * 2 / 5);
            ulong id = net.NetworkObjectId;
            Net.ToAll("MidasCurse", w => w.WriteValueSafe(id));
            Plugin.Log.LogInfo($"Midas: debug, cursed {item.itemName} spawned at {at}.");
            HUDManager.Instance.DisplayTip("Midas", $"Cursed {item.itemName} in front of you. Don't touch it.");
        }

        /// <summary>Host: quem acabou de entrar recebe o nome de cada estátua.</summary>
        public static int SendStatueNamesTo(ulong client)
        {
            int n = 0;
            foreach (var s in Object.FindObjectsByType<MidasStatueItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (string.IsNullOrEmpty(s.PlayerName) || s.NetworkObject == null || !s.NetworkObject.IsSpawned)
                {
                    continue;
                }
                ulong id = s.NetworkObject.NetworkObjectId;
                string name = s.PlayerName;
                Net.ToClient("MidasStatueName", client, w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(name);
                });
                n++;
            }
            return n;
        }

        /// <summary>Host: quem acabou de entrar recebe os itens amaldiçoados.</summary>
        public static int SendStateTo(ulong client)
        {
            int n = 0;
            foreach (var tag in Object.FindObjectsByType<MidasCurseTag>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var g = tag.GetComponent<GrabbableObject>();
                if (g == null || g.NetworkObject == null || !g.NetworkObject.IsSpawned)
                {
                    continue;
                }
                ulong id = g.NetworkObject.NetworkObjectId;
                Net.ToClient("MidasCurse", client, w => w.WriteValueSafe(id));
                n++;
            }
            return n;
        }

        // ------------------------------------------------------------------
        // Encostar: o jogador local tenta pegar o item amaldiçoado
        // ------------------------------------------------------------------

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerControllerB), "BeginGrabObject")]
        private static bool BeforeGrab(PlayerControllerB __instance)
        {
            var p = __instance;
            if (p != PlayerWarp.Local || p.isPlayerDead || p.inSpecialInteractAnimation || p.gameplayCamera == null)
            {
                return true;
            }
            var ray = new Ray(p.gameplayCamera.transform.position, p.gameplayCamera.transform.forward);
            if (!Physics.Raycast(ray, out var hit, p.grabDistance, 1073742656) || hit.collider.gameObject.layer == 8 || !hit.collider.CompareTag("PhysicsProp"))
            {
                return true;
            }
            var g = hit.collider.GetComponent<GrabbableObject>();
            if (!IsCursed(g) || g.isHeld)
            {
                return true;
            }
            TurnToGold(p, "touched the cursed " + g.itemProperties.itemName);
            return false;
        }

        /// <summary>O jogador local vira estátua de ouro (item amaldiçoado ou a mão do templo de mãos vazias).</summary>
        public static void TurnToGold(PlayerControllerB p, string why)
        {
            if (p == null || p != PlayerWarp.Local || p.isPlayerDead)
            {
                return;
            }
            int index = (int)p.playerClientId;
            var pos = p.transform.position;
            float yaw = p.transform.eulerAngles.y;
            // a pose de agora, antes do corpo sumir
            Bake(p);
            Net.ToHost("MidasTouchUp", w => WriteTouch(w, index, pos, yaw));
            Plugin.Log.LogInfo($"Midas: {p.playerUsername} {why} and turned to gold.");
            World.Hints.Tip("Midas", "Everything you touch turns to gold. Including you.", isWarning: true);
            p.KillPlayer(Vector3.zero, spawnBody: false, CauseOfDeath.Unknown);
        }

        private static void WriteTouch(FastBufferWriter w, int player, Vector3 pos, float yaw)
        {
            w.WriteValueSafe(player);
            w.WriteValueSafe(pos);
            w.WriteValueSafe(yaw);
        }

        /// <summary>Todos: guarda a pose do jogador (para a estátua), brilho e som; o host cria a estátua.</summary>
        private static void OnTouch(int player, Vector3 pos, float yaw)
        {
            var players = StartOfRound.Instance.allPlayerScripts;
            if (player >= 0 && player < players.Length && (!baked.TryGetValue(player, out var b) || Time.time - b.time > 2f))
            {
                Bake(players[player]);
            }
            ModAudio.PlayAt("midas_chime", pos + Vector3.up, 1f, 3f, 35f);
            var flash = new GameObject("BowserMod.MidasFlash");
            flash.transform.position = pos + Vector3.up;
            flash.AddComponent<MidasFlash>();
            if (Net.IsHost)
            {
                HostStatueOf(player, pos, yaw);
            }
        }

        public static void HostStatueOf(int player, Vector3 pos, float yaw)
        {
            ulong id = MidasStatueItem.HostSpawn(pos, yaw, StartOfRound.Instance.allPlayerScripts[player].isInsideFactory, ModConfig.MidasStatueValueMin.Value, ModConfig.MidasStatueValueMax.Value);
            if (id != 0)
            {
                Net.ToAll("MidasStatue", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(player);
                });
            }
        }

        /// <summary>
        /// A malha do corpo do jogador na pose atual, no espaço do jogador (pés na origem, olhando para +Z).
        /// </summary>
        private static void Bake(PlayerControllerB p)
        {
            var smr = p != null ? p.thisPlayerModel : null;
            if (smr == null || smr.sharedMesh == null)
            {
                return;
            }
            var mesh = new Mesh { name = "MidasStatue_" + p.playerUsername };
            smr.BakeMesh(mesh, true);
            var toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            var toPlayer = Matrix4x4.TRS(p.transform.position, Quaternion.Euler(0f, p.transform.eulerAngles.y, 0f), Vector3.one).inverse * toWorld;
            var v = mesh.vertices;
            var n = mesh.normals;
            for (int i = 0; i < v.Length; i++)
            {
                v[i] = toPlayer.MultiplyPoint3x4(v[i]);
                if (i < n.Length)
                {
                    n[i] = toPlayer.MultiplyVector(n[i]).normalized;
                }
            }
            mesh.vertices = v;
            mesh.normals = n;
            mesh.RecalculateBounds();
            var b = mesh.bounds;
            Plugin.Log.LogInfo($"Midas: baked {p.playerUsername}'s pose: {v.Length} vertices, {mesh.subMeshCount} parts, bounds center {b.center} size {b.size} (model '{smr.name}', enabled {smr.enabled}, lossy scale {smr.transform.lossyScale}).");
            // a captura do corpo do jogador local sai fora de escala e deslocada (no teste: 3,4 m de altura, 5,7 m
            // para o lado): mantém a pose, mas põe os pés na origem e a altura de um funcionário (1,75 m)
            if (v.Length >= 50 && b.size.y > 0.2f && (b.size.y < 1.4f || b.size.y > 2.2f || new Vector2(b.center.x, b.center.z).magnitude > 0.5f || b.min.y < -0.3f || b.min.y > 0.3f))
            {
                float k = Mathf.Clamp(1.75f / b.size.y, 0.2f, 5f);
                var foot = new Vector3(b.center.x, b.min.y, b.center.z);
                for (int i = 0; i < v.Length; i++)
                {
                    v[i] = (v[i] - foot) * k;
                }
                mesh.vertices = v;
                mesh.RecalculateBounds();
                Plugin.Log.LogInfo($"Midas: pose re-centred and scaled x{k:0.00} (now {mesh.bounds.center} size {mesh.bounds.size}).");
            }
            else if (v.Length < 50)
            {
                var plain = PlainModel(smr, p);
                if (plain != null)
                {
                    mesh = plain;
                }
            }
            baked[(int)p.playerClientId] = (mesh, Time.time);
        }

        /// <summary>A malha do funcionário sem pose, de pé, com os pés na origem e a altura de um jogador (1,75 m).</summary>
        private static Mesh PlainModel(SkinnedMeshRenderer smr, PlayerControllerB p)
        {
            var src = smr.sharedMesh;
            if (src == null || src.vertexCount < 50)
            {
                return null;
            }
            var mesh = Object.Instantiate(src);
            mesh.name = "MidasStatuePlain";
            var v = mesh.vertices;
            var b = src.bounds;
            // eixo mais comprido = altura (o modelo pode vir deitado)
            int up = b.size.y >= b.size.x && b.size.y >= b.size.z ? 1 : (b.size.z >= b.size.x ? 2 : 0);
            float k = 1.75f / Mathf.Max(0.01f, b.size[up]);
            for (int i = 0; i < v.Length; i++)
            {
                var d = v[i] - b.center;
                var q = up == 1 ? d : up == 2 ? new Vector3(d.x, d.z, -d.y) : new Vector3(-d.y, d.x, d.z);
                v[i] = q * k + Vector3.up * 0.875f;
            }
            mesh.vertices = v;
            mesh.boneWeights = new BoneWeight[0];
            mesh.bindposes = new Matrix4x4[0];
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static IEnumerator DressStatue(ulong id, int player)
        {
            MidasStatueItem statue = null;
            // no host a mensagem chega no mesmo quadro em que a estátua nasce, antes do Start dela: sem esperar, a roupa se
            // perdia e ela ficava com a pose do próprio host
            for (float t = 0f; t < 5f && (statue == null || !statue.Ready); t += 0.2f)
            {
                if (Net.Manager != null && Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj != null)
                {
                    statue = obj.GetComponent<MidasStatueItem>();
                }
                if (statue == null || !statue.Ready)
                {
                    yield return new WaitForSeconds(0.2f);
                }
            }
            if (statue == null)
            {
                yield break;
            }
            var players = StartOfRound.Instance.allPlayerScripts;
            if (player >= 0 && player < players.Length && players[player] != null)
            {
                statue.SetName(players[player].playerUsername);
            }
            if (baked.TryGetValue(player, out var b))
            {
                statue.SetMesh(b.mesh);
            }
        }

        /// <summary>Sem pose guardada (save carregado, quem entrou depois): a pose de agora do jogador local.</summary>
        public static Mesh FallbackMesh()
        {
            var local = PlayerWarp.Local;
            if (local == null)
            {
                return null;
            }
            int index = (int)local.playerClientId;
            if (!baked.TryGetValue(index, out var b))
            {
                Bake(local);
            }
            return baked.TryGetValue(index, out b) ? b.mesh : null;
        }
    }

    internal class MidasCurseTag : MonoBehaviour
    {
        private GrabbableObject item;
        private Transform hand;

        private void Start() => item = GetComponent<GrabbableObject>();

        /// <summary>Host: um bicho pegou o item (o Hoarding Bug, o Baboon Hawk) e vira estátua como um jogador (MidasCreature).</summary>
        private void Update()
        {
            if (!Net.IsHost || item == null || item.parentObject == hand)
            {
                return;
            }
            hand = item.parentObject;
            if (hand != null && !item.isHeld)
            {
                MidasCreature.HostTouch(hand.GetComponentInParent<EnemyAI>(), item);
            }
        }
    }

    /// <summary>
    /// A estátua de ouro de quem encostou num item amaldiçoado: o corpo do jogador na pose em que estava, em ouro.
    /// Sucata pesada de duas mãos; o valor sai de [Midas] StatueValueMin/Max.
    /// </summary>
    [HarmonyPatch]
    internal class MidasStatueItem : PhysicsProp
    {
        public static Item ItemDef;

        private const float HeldScale = 0.42f;
        private Transform visual;
        private MeshFilter filter;
        private bool dressed;
        private float born, held = HeldScale;

        public static void Register()
        {
            var prefab = ShipSave.CreateItemPrefab("BowserMod.MidasStatue");
            prefab.layer = 6;
            prefab.tag = "PhysicsProp";
            var box = prefab.AddComponent<BoxCollider>();
            box.size = new Vector3(0.7f, 1.9f, 0.5f);
            box.center = new Vector3(0f, 0.95f, 0f);

            var item = ScriptableObject.CreateInstance<Item>();
            item.name = "BowserMod.MidasStatue";
            item.itemName = "Golden statue";
            item.isScrap = true;
            item.weight = 1.9f;
            item.twoHanded = true;
            item.twoHandedAnimation = true;
            item.itemSpawnsOnGround = false;
            item.minValue = 1;
            item.maxValue = 2;
            item.spawnPrefab = prefab;
            item.meshVariants = new Mesh[0];
            item.materialVariants = new Material[0];
            item.toolTips = new string[0];
            item.canBeInspected = false;
            item.restingRotation = Vector3.zero;
            item.verticalOffset = 0.02f;
            item.highestSalePercentage = 80;

            var statue = prefab.AddComponent<MidasStatueItem>();
            statue.itemProperties = item;
            statue.grabbable = true;
            statue.grabbableToEnemies = false;

            ScanNode.Create(prefab.transform, new Vector3(0f, 1.2f, 0f), "Golden statue", "Value: ???", 2, 1, 13);
            LethalLib.Modules.Items.RegisterItem(item);
            ItemDef = item;
        }

        private static Material statueGold;

        /// <summary>Ouro mais saturado e polido que o do Gold bar (que fica pálido num corpo inteiro).</summary>
        private static Material StatueGold()
        {
            if (statueGold == null)
            {
                statueGold = Assets.MaterialFactory.CreateLit("MidasStatueGold", null, new Color(1f, 0.64f, 0.12f), "OPAQUE", 0.5f, false);
                // a câmera do jogo não tem reflexo do céu: metal puro fica preto ao ar livre
                statueGold.SetFloat("_Metallic", 0.6f);
                statueGold.SetFloat("_Smoothness", 0.82f);
            }
            return statueGold;
        }

        /// <summary>O número da estátua na rede (0 = não deu).</summary>
        public static ulong HostSpawn(Vector3 pos, float yaw, bool inside, int min, int max)
        {
            if (!Net.IsHost || ItemDef == null || RoundManager.Instance == null)
            {
                return 0;
            }
            // no chão de verdade logo abaixo (o jogador podia estar voando no god mode, até embaixo do piso)
            var mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            if (Physics.Raycast(pos + Vector3.up * 1.6f, Vector3.down, out var floor, 8f, mask, QueryTriggerInteraction.Ignore))
            {
                pos = floor.point;
            }
            var go = Object.Instantiate(ItemDef.spawnPrefab, pos + Vector3.up * ItemDef.verticalOffset, Quaternion.Euler(0f, yaw, 0f),
                RoundManager.Instance.spawnedScrapContainer);
            var g = go.GetComponent<GrabbableObject>();
            g.fallTime = 1f;
            g.hasHitGround = true;
            g.isInFactory = inside;
            var net = go.GetComponent<NetworkObject>();
            net.Spawn();
            int value = Random.Range(min, Mathf.Max(min, max) + 1);
            ScrapValue.HostSet(net, value);
            Plugin.Log.LogInfo($"Midas: golden statue at {pos}, worth {value}.");
            return net.NetworkObjectId;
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
            BowserRewards.FillFromVanilla(itemProperties, "Large axle");
            base.Start();
            var go = new GameObject("Statue");
            go.transform.SetParent(transform, false);
            go.layer = gameObject.layer;
            visual = go.transform;
            filter = go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = StatueGold();
            mainObjectRenderer = r;
            born = Time.time;
            if (!string.IsNullOrEmpty(pendingName))
            {
                SetName(pendingName);
            }
        }

        /// <summary>De quem era: aparece no scan como "Golden Fulano". De um bicho: MidasCreature.Mark + a espécie.</summary>
        public string PlayerName { get; private set; }

        private bool posed;

        private string Kind => PlayerName != null && PlayerName.StartsWith(MidasCreature.Mark) ? PlayerName.Substring(MidasCreature.Mark.Length) : null;

        public void SetName(string player)
        {
            if (string.IsNullOrEmpty(player))
            {
                return;
            }
            PlayerName = player;
            var scan = GetComponentInChildren<ScanNodeProperties>();
            if (scan != null)
            {
                scan.headerText = "Golden " + (Kind != null ? Kind.ToLowerInvariant() : player);
            }
            if (Kind != null && !posed && filter != null)
            {
                SetMesh(MidasCreature.Plain(Kind));
            }
        }

        private const string NamesKey = "BowserMod.MidasStatueNames";

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void SaveNames()
        {
            try
            {
                string file = GameNetworkManager.Instance.currentSaveFileName;
                var entries = FindObjectsByType<MidasStatueItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                    .Where(s => !string.IsNullOrEmpty(s.PlayerName))
                    .Select(s => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:R};{1:R};{2:R};{3}",
                        s.transform.position.x, s.transform.position.y, s.transform.position.z, s.PlayerName))
                    .ToArray();
                if (entries.Length > 0)
                {
                    ES3.Save(NamesKey, entries, file);
                }
                else if (ES3.KeyExists(NamesKey, file))
                {
                    ES3.DeleteKey(NamesKey, file);
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Midas: could not save the statue names: " + e.Message);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void LoadNames()
        {
            try
            {
                string file = GameNetworkManager.Instance.currentSaveFileName;
                if (!ES3.KeyExists(NamesKey, file))
                {
                    return;
                }
                var statues = FindObjectsByType<MidasStatueItem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).ToList();
                foreach (var e in ES3.Load<string[]>(NamesKey, file))
                {
                    var parts = e.Split(new[] { ';' }, 4);
                    if (parts.Length < 4)
                    {
                        continue;
                    }
                    var pos = new Vector3(float.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture));
                    var s = statues.Where(x => Vector3.Distance(x.transform.position, pos) < 0.05f).OrderBy(x => Vector3.Distance(x.transform.position, pos)).FirstOrDefault();
                    if (s == null)
                    {
                        continue;
                    }
                    statues.Remove(s);
                    s.pendingName = parts[3];
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Midas: could not load the statue names: " + e.Message);
            }
        }

        /// <summary>Nome vindo do save: aplicado no Start (o scan ainda não existe no load) e mandado aos outros.</summary>
        private string pendingName;

        /// <summary>O Start já montou o modelo (dá para vestir).</summary>
        public bool Ready => filter != null;

        public void SetMesh(Mesh mesh)
        {
            if (mesh == null || filter == null)
            {
                return;
            }
            filter.sharedMesh = mesh;
            dressed = posed = true;
            // um bicho largo não pode tapar a vista de quem o carrega
            var trunk = mesh.bounds;
            if (Kind != null || mesh.name.StartsWith("MidasCreature"))
            {
                trunk = MidasCreature.Trunk(mesh);
                held = Mathf.Min(0.7f, 0.75f / Mathf.Max(0.3f, trunk.size.x, trunk.size.y, trunk.size.z));
            }
            var mr = filter.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.enabled = true;
                if (mesh.subMeshCount > 1)
                {
                    mr.sharedMaterials = Enumerable.Repeat(StatueGold(), mesh.subMeshCount).ToArray();
                }
            }
            Plugin.Log.LogInfo($"Midas: statue dressed with {mesh.name} ({mesh.vertexCount} vertices, {mesh.subMeshCount} parts, bounds {mesh.bounds.center} {mesh.bounds.size}) at {transform.position}, layer {filter.gameObject.layer}.");
            var box = GetComponent<BoxCollider>();
            if (box != null)
            {
                box.center = trunk.center;
                box.size = Vector3.Max(trunk.size, new Vector3(0.4f, 0.4f, 0.3f));
            }
        }

        internal string Report() => $"{PlayerName} ${scrapValue} at {transform.position} mesh {(filter != null && filter.sharedMesh != null ? filter.sharedMesh.name + " " + filter.sharedMesh.vertexCount + " " + filter.sharedMesh.bounds.size : "-")} box {GetComponent<BoxCollider>().size} held {held:0.00}";

        public override void Update()
        {
            base.Update();
            if (!dressed && filter != null && Time.time - born > 2f)
            {
                // sem a pose do momento (save, entrou depois): uma estátua do funcionário na pose de agora
                SetMesh(Kind != null ? MidasCreature.Plain(Kind) : MidasCurse.FallbackMesh());
                dressed = true;
                posed = Kind != null;
            }
        }

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (visual == null)
            {
                return;
            }
            var holder = isHeld ? playerHeldBy : null;
            if (holder != null)
            {
                // abraçada na frente do peito, de costas para quem carrega (olhando para onde ele anda)
                var fwd = holder.transform.forward;
                fwd.y = 0f;
                fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
                visual.SetPositionAndRotation(holder.transform.position + Vector3.up * 0.75f + fwd * 0.6f, Quaternion.LookRotation(fwd, Vector3.up));
                visual.localScale = Vector3.one * held;
            }
            else
            {
                visual.localPosition = Vector3.zero;
                visual.localRotation = Quaternion.identity;
                visual.localScale = Vector3.one;
            }
        }
    }
}
