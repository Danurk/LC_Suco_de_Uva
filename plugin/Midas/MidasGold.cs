using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.World;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Midas
{
    /// <summary>
    /// Ouro do Midas: a sucata oferecida na mão do templo vira a versão de ouro dela, valendo o dobro e pesando o
    /// dobro (o peso acima do mínimo do jogo: 20 lb vira 40 lb), uma vez só por item.
    ///
    /// O peso é por item: o jogo guarda o peso na ficha do tipo (Item, compartilhada), então cada item dourado ganha
    /// uma cópia própria da ficha ("Golden X", peso dobrado). O save do jogo só aceita fichas da lista oficial: ao
    /// salvar, a ficha original volta por um instante e a posição de cada item dourado vai numa chave nossa; ao
    /// carregar, quem estiver nessas posições volta a ser de ouro. Host decide; todos pintam o item com o ouro do
    /// Gold bar do jogo. Quem entra no meio da partida recebe a lista (LateJoinSync).
    /// </summary>
    [HarmonyPatch]
    internal static class MidasGold
    {
        private const string SaveKey = "BowserMod.MidasGoldPositions";
        private const float OfferRange = 6f;
        private const string Suffix = " (gold)";

        private static Material goldMaterial;

        public static void Register()
        {
            Net.On("MidasOffer", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                if (Net.IsHost)
                {
                    HostOffer(sender, id);
                }
            });
            Net.On("MidasGold", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out bool effect);
                if (!Apply(id, effect) && StartOfRound.Instance != null)
                {
                    // pode chegar antes do objeto existir neste cliente
                    StartOfRound.Instance.StartCoroutine(Retry(id, effect));
                }
            });
        }

        public static bool IsGold(GrabbableObject g) => g != null && g.GetComponent<MidasGoldTag>() != null;

        /// <summary>The sheet the item had before it was gilded (the golden one is a copy of its own): for whoever recognises an item by its sheet.</summary>
        public static Item Sheet(GrabbableObject g)
        {
            var tag = g != null ? g.GetComponent<MidasGoldTag>() : null;
            return tag != null && tag.Original != null ? tag.Original : g != null ? g.itemProperties : null;
        }

        /// <summary>Sucata de verdade (não corpo, não ferramenta) e ainda não dourada.</summary>
        public static bool CanOffer(GrabbableObject g) =>
            g != null && g.itemProperties != null && g.itemProperties.isScrap && !(g is RagdollGrabbableObject) && !(g is MidasStatueItem) && !IsGold(g);

        /// <summary>Cliente: o jogador local oferece o que tem na mão.</summary>
        public static void Offer(PlayerControllerB p)
        {
            var g = p != null ? p.currentlyHeldObjectServer : null;
            if (!CanOffer(g) || g.NetworkObject == null)
            {
                return;
            }
            ulong id = g.NetworkObject.NetworkObjectId;
            Net.ToHost("MidasOffer", w => w.WriteValueSafe(id));
        }

        private static void HostOffer(ulong sender, ulong id)
        {
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return;
            }
            var g = obj.GetComponentInChildren<GrabbableObject>();
            var holder = g != null ? g.playerHeldBy : null;
            var temple = MidasTempleRoom.Current;
            if (!CanOffer(g) || holder == null || !Net.Owns(sender, (int)holder.playerClientId) || temple == null
                || Vector3.Distance(holder.transform.position, temple.HandPoint) > OfferRange)
            {
                return;
            }
            int value = HostGild(obj, g);
            Plugin.Log.LogInfo($"Midas: {holder.playerUsername} turned {g.itemProperties.itemName} into gold (worth {value} now).");
        }

        /// <summary>Host: gold in every copy, worth twice as much.</summary>
        internal static int HostGild(Unity.Netcode.NetworkObject obj, GrabbableObject g)
        {
            int value = Mathf.Max(1, g.scrapValue) * 2;
            Items.ScrapValue.HostSet(obj, value);
            ulong id = obj.NetworkObjectId;
            Net.ToAll("MidasGold", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(true);
            });
            return value;
        }

        private static IEnumerator Retry(ulong id, bool effect)
        {
            for (float t = 0f; t < 3f; t += Time.deltaTime)
            {
                yield return null;
                if (Apply(id, effect))
                {
                    yield break;
                }
            }
        }

        private static bool Apply(ulong id, bool effect)
        {
            if (Net.Manager == null || !Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj == null)
            {
                return false;
            }
            var g = obj.GetComponentInChildren<GrabbableObject>();
            if (g == null || IsGold(g))
            {
                return true;
            }
            MakeGold(g);
            if (effect)
            {
                Effect(g.transform.position);
            }
            return true;
        }

        private static void MakeGold(GrabbableObject g)
        {
            var original = g.itemProperties;
            var clone = Object.Instantiate(original);
            clone.name = original.name;
            clone.itemName = "Golden " + original.itemName;
            clone.weight = 1f + (original.weight - 1f) * 2f;
            g.gameObject.AddComponent<MidasGoldTag>().Original = original;
            // quem está segurando sente o peso novo na hora (o jogo soma weight - 1 ao pegar e tira ao soltar)
            var holder = g.playerHeldBy;
            if (holder != null && g.isHeld)
            {
                holder.carryWeight = Mathf.Clamp(holder.carryWeight + (clone.weight - original.weight), 1f, 10f);
                // o jogo só recalcula o peso na tela (e o passo) com este aviso, como ao pegar um item
                if (holder == PlayerWarp.Local)
                {
                    StartOfRound.Instance.SendChangedWeightEvent();
                }
            }
            g.itemProperties = clone;
            var scan = g.GetComponentInChildren<ScanNodeProperties>();
            if (scan != null)
            {
                scan.headerText = clone.itemName;
            }
            Paint(g.gameObject);
        }

        private static readonly Dictionary<Material, Material> layers = new Dictionary<Material, Material>();

        /// <summary>
        /// Camada de ouro em tempo real, em qualquer item (inclusive de outros mods, sem modelo pronto): cada material
        /// do item ganha uma cópia que mantém as texturas (desenho, relevo) e vira metal dourado brilhante. Material
        /// fora do Lit do HDRP (shader próprio de mod) recebe o ouro liso do Gold bar. Marcador do scan, partículas e
        /// sprites ficam como estão.
        /// </summary>
        public static void Paint(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r.gameObject.layer == 22 || r.gameObject.layer == 14 || r.sharedMaterials.Length == 0)
                {
                    continue;
                }
                var mats = r.sharedMaterials;
                if (mats.Length == 1 && mats[0] != null && mats[0].name == "BackroomsTube")
                {
                    if (!layers.TryGetValue(mats[0], out var tube) || tube == null)
                    {
                        layers[mats[0]] = tube = new Material(mats[0]) { name = mats[0].name + Suffix };
                        tube.SetColor("_UnlitColor", new Color(1.5f, 0.92f, 0.22f));
                    }
                    r.sharedMaterial = tube;
                    continue;
                }
                if (mats.Any(m => m != null && m.shader != null && m.shader.name.Contains("Unlit")) || mats.All(m => m != null && (m == goldMaterial || m.name.EndsWith(Suffix))))
                {
                    continue;
                }
                for (int i = 0; i < mats.Length; i++)
                {
                    mats[i] = GoldLayer(mats[i]);
                }
                r.sharedMaterials = mats;
            }
        }

        public static Material GoldLayer(Material source)
        {
            if (source == null || source.shader == null || !source.shader.name.Contains("HDRP/Lit") || !source.HasProperty("_BaseColor"))
            {
                return GoldMaterial();
            }
            if (layers.TryGetValue(source, out var cached) && cached != null)
            {
                return cached;
            }
            var m = new Material(source) { name = source.name + Suffix };
            // a textura de cor fica (tingida de ouro): o desenho do item continua aparecendo
            m.SetColor("_BaseColor", new Color(1f, 0.72f, 0.28f, 1f));
            // a câmera do jogo não tem reflexo do céu: metal puro fica preto ao ar livre
            m.SetFloat("_Metallic", 0.6f);
            m.SetFloat("_Smoothness", 0.78f);
            // com mapa de máscara o HDRP tira metal/brilho dele: força pelos limites
            if (m.HasProperty("_MetallicRemapMin"))
            {
                m.SetFloat("_MetallicRemapMin", 0.6f);
                m.SetFloat("_MetallicRemapMax", 0.6f);
            }
            if (m.HasProperty("_SmoothnessRemapMin"))
            {
                m.SetFloat("_SmoothnessRemapMin", 0.65f);
                m.SetFloat("_SmoothnessRemapMax", 0.85f);
            }
            if (m.HasProperty("_EmissiveColor"))
            {
                m.SetColor("_EmissiveColor", Color.black);
            }
            layers[source] = m;
            return m;
        }

        /// <summary>O ouro do Gold bar do jogo (o mesmo do templo).</summary>
        public static Material GoldMaterial()
        {
            if (goldMaterial != null)
            {
                return goldMaterial;
            }
            var bar = StartOfRound.Instance != null ? StartOfRound.Instance.allItemsList.itemsList.FirstOrDefault(it => it != null && it.itemName == "Gold bar") : null;
            var r = bar != null && bar.spawnPrefab != null ? bar.spawnPrefab.GetComponentInChildren<MeshRenderer>() : null;
            if (r != null && r.sharedMaterial != null)
            {
                goldMaterial = new Material(r.sharedMaterial) { name = "MidasGoldItem" };
            }
            else
            {
                goldMaterial = MaterialFactory.CreateLit("MidasGoldItem", null, new Color(1f, 0.74f, 0.3f), "OPAQUE", 0.5f, false);
                goldMaterial.SetFloat("_Metallic", 1f);
                goldMaterial.SetFloat("_Smoothness", 0.72f);
            }
            return goldMaterial;
        }

        private static void Effect(Vector3 at)
        {
            ModAudio.PlayAt("midas_chime", at, 1f, 3f, 35f);
            var go = new GameObject("BowserMod.MidasFlash");
            go.transform.position = at + Vector3.up * 0.3f;
            go.AddComponent<MidasFlash>();
        }

        // ------------------------------------------------------------------
        // Save: a ficha original volta por um instante; as posições dos dourados vão numa chave nossa
        // ------------------------------------------------------------------

        private static readonly List<(GrabbableObject item, Item clone)> swapped = new List<(GrabbableObject, Item)>();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void BeforeSave()
        {
            swapped.Clear();
            var positions = new List<Vector3>();
            foreach (var tag in Object.FindObjectsByType<MidasGoldTag>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var g = tag.GetComponent<GrabbableObject>();
                if (g == null || tag.Original == null)
                {
                    continue;
                }
                swapped.Add((g, g.itemProperties));
                g.itemProperties = tag.Original;
                positions.Add(g.transform.position);
            }
            try
            {
                string file = GameNetworkManager.Instance.currentSaveFileName;
                if (positions.Count > 0)
                {
                    ES3.Save(SaveKey, positions.ToArray(), file);
                }
                else if (ES3.KeyExists(SaveKey, file))
                {
                    ES3.DeleteKey(SaveKey, file);
                }
                if (positions.Count > 0)
                {
                    Plugin.Log.LogInfo($"Midas: saved {positions.Count} golden item(s).");
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Midas: could not save the golden items: " + e.Message);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void AfterSave()
        {
            foreach (var (item, clone) in swapped)
            {
                if (item != null)
                {
                    item.itemProperties = clone;
                }
            }
            swapped.Clear();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void AfterLoad()
        {
            Vector3[] positions;
            try
            {
                string file = GameNetworkManager.Instance.currentSaveFileName;
                if (!ES3.KeyExists(SaveKey, file))
                {
                    return;
                }
                positions = ES3.Load<Vector3[]>(SaveKey, file);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Midas: could not load the golden items: " + e.Message);
                return;
            }
            // from the network's list: Unity's own search does not see things of a mod before their first frame
            var items = Net.Manager.SpawnManager.SpawnedObjects.Values.Select(o => o != null ? o.GetComponentInChildren<GrabbableObject>() : null).Where(g => g != null)
                .Where(g => g.itemProperties != null && g.itemProperties.isScrap && !IsGold(g)).ToList();
            int found = 0;
            foreach (var p in positions)
            {
                var g = items.Where(x => Vector3.Distance(x.transform.position, p) < 0.05f).OrderBy(x => Vector3.Distance(x.transform.position, p)).FirstOrDefault();
                if (g == null)
                {
                    var closest = items.OrderBy(x => Vector3.Distance(x.transform.position, p)).FirstOrDefault();
                    Plugin.Log.LogWarning($"Midas: no item where a golden one was saved, {p.ToString("F3")}; closest {closest?.itemProperties.itemName} at {closest?.transform.position.ToString("F3")}.");
                    continue;
                }
                items.Remove(g);
                MakeGold(g);
                found++;
                if (g.NetworkObject != null && g.NetworkObject.IsSpawned)
                {
                    ulong id = g.NetworkObject.NetworkObjectId;
                    Net.ToAll("MidasGold", w =>
                    {
                        w.WriteValueSafe(id);
                        w.WriteValueSafe(false);
                    });
                }
            }
            Plugin.Log.LogInfo($"Midas: {found} of {positions.Length} golden item(s) restored from the save.");
        }

        /// <summary>Host: quem acabou de entrar recebe os itens dourados que já existem.</summary>
        public static int SendStateTo(ulong client)
        {
            int n = 0;
            foreach (var tag in Object.FindObjectsByType<MidasGoldTag>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var g = tag.GetComponent<GrabbableObject>();
                if (g == null || g.NetworkObject == null || !g.NetworkObject.IsSpawned)
                {
                    continue;
                }
                ulong id = g.NetworkObject.NetworkObjectId;
                Net.ToClient("MidasGold", client, w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(false);
                });
                n++;
            }
            return n;
        }
    }

    /// <summary>Marca o item como dourado e guarda a ficha original (para o save).</summary>
    internal class MidasGoldTag : MonoBehaviour
    {
        public Item Original;

        private static readonly float[] Again = { 0.1f, 1f, 4f, 12f };
        private float age;
        private int next;

        /// <summary>Out of a save, or for somebody who joins, the item is gilded before our own things have built their model: paint what came later.</summary>
        private void Update()
        {
            age += Time.deltaTime;
            if (next < Again.Length && age > Again[next])
            {
                next++;
                MidasGold.Paint(gameObject);
            }
        }
    }

    /// <summary>Um brilho dourado que sobe e some devagar (sem piscar).</summary>
    internal class MidasFlash : MonoBehaviour
    {
        private HDAdditionalLightData light;
        private float age;

        private void Start()
        {
            light = gameObject.AddHDLight(HDLightTypeAndShape.Point);
            light.SetColor(new Color(1f, 0.8f, 0.4f));
            light.SetRange(7f);
            light.affectsVolumetric = true;
        }

        private void Update()
        {
            age += Time.deltaTime;
            float k = age < 0.25f ? age / 0.25f : Mathf.Clamp01(1f - (age - 0.25f) / 1.4f);
            light.SetIntensity(1800f * k * k, LightUnit.Lumen);
            if (age > 1.7f)
            {
                Destroy(gameObject);
            }
        }
    }

    /// <summary>
    /// O ponto de oferenda na palma da mão: mostra o que acontece com o item da mão e manda a oferta ao host.
    /// Cada cliente tem o seu (o templo é montado em todos).
    /// </summary>
    internal class MidasOfferPoint : MonoBehaviour
    {
        private InteractTrigger trigger;

        public static void Create(Transform parent, Vector3 at, Vector3 size)
        {
            var t = new GameObject("MidasOfferTrigger");
            t.transform.SetParent(parent, false);
            t.transform.position = at;
            t.layer = 9;
            t.tag = "InteractTrigger";
            var box = t.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            var trigger = t.AddComponent<InteractTrigger>();
            trigger.hoverTip = "Offer : [E]";
            trigger.disabledHoverTip = "Hold scrap to offer it";
            trigger.hoverIcon = WarpPipe.HoverIcon();
            trigger.interactable = false;
            trigger.oneHandedItemAllowed = true;
            trigger.twoHandedItemAllowed = true;
            trigger.holdInteraction = true;
            trigger.timeToHold = 1.2f;
            trigger.interactCooldown = true;
            trigger.cooldownTime = 1.5f;
            trigger.onInteract = new InteractEvent();
            trigger.onInteractEarly = new InteractEvent();
            trigger.onInteractEarlyOtherClients = new InteractEvent();
            trigger.onStopInteract = new InteractEvent();
            trigger.onCancelAnimation = new InteractEvent();
            trigger.holdingInteractEvent = new InteractEventFloat();
            trigger.onInteract.AddListener(Use);
            t.AddComponent<MidasOfferPoint>().trigger = trigger;
        }

        /// <summary>Com sucata: oferece. De mãos vazias: quem toca a mão vira ouro (como no Tomb Raider).</summary>
        private static void Use(PlayerControllerB p)
        {
            if (p == null)
            {
                return;
            }
            if (p.currentlyHeldObjectServer == null)
            {
                MidasCurse.TurnToGold(p, "touched the Midas hand");
                return;
            }
            MidasGold.Offer(p);
        }

        private void Update()
        {
            var p = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            var held = p != null ? p.currentlyHeldObjectServer : null;
            if (held == null)
            {
                trigger.interactable = true;
                trigger.hoverTip = "Touch the hand : [E]";
            }
            else if (MidasGold.IsGold(held))
            {
                trigger.interactable = false;
                trigger.disabledHoverTip = "It is already gold";
            }
            else if (!MidasGold.CanOffer(held))
            {
                trigger.interactable = false;
                trigger.disabledHoverTip = "The hand only takes scrap";
            }
            else
            {
                trigger.interactable = true;
                trigger.hoverTip = $"Offer {held.itemProperties.itemName} : [E]";
            }
        }
    }
}
