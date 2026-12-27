using UnityEngine;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Decon Hall vestido com modelos prontos (CC0, Poly Haven): tambores, carrinho de carga, sacos de lixo, botas e
    /// máscara de gás sujas na chegada; estante de produtos químicos de verdade (frascos em cima das prateleiras,
    /// achadas por raio), extintor, alarme de incêndio e placas de piso molhado na área dos chuveiros; carrinho com
    /// maleta médica e prancheta, banquinhos e lixeira no setor limpo; holofotes de parede na chegada.
    /// Tudo encostado em algo (chão, parede, prateleira) e reservando o chão; se não couber, fica de fora.
    /// </summary>
    internal partial class DepthsManager
    {
        private static readonly string[] Chemicals = { "multi_cleaner_5_litre", "plastic_jerrycan", "drain_cleaner", "cleaner_tin_01", "plastic_bottle_gallon" };

        /// <summary>Tenta o modelo em cada ponto da lista até um caber.</summary>
        private GameObject TryModel(FacilityKit k, string name, Vector3[] at, Vector3 facing, Anchor anchor = Anchor.Floor, float yaw = 0f, string[] nodes = null)
        {
            foreach (var p in at)
            {
                var go = Model(k, name, p, facing, anchor, Prop, nodes, yawOffset: yaw);
                if (go != null)
                {
                    return go;
                }
            }
            return null;
        }

        /// <summary>Coisas pequenas em cima das superfícies de um móvel (pontos ao longo de "across", em volta do centro).</summary>
        private int StockSurfaces(FacilityKit k, GameObject furniture, Vector3 center, Vector3 across, float halfWidth, Vector3 facing, string[] pool, Random rng, int skipLowest = 0, int perShelf = 3)
        {
            int placed = 0;
            for (int i = 0; i < perShelf; i++)
            {
                float t = perShelf == 1 ? 0f : Mathf.Lerp(-halfWidth, halfWidth, i / (float)(perShelf - 1));
                var xz = center + across * t;
                var ys = Surfaces(k, furniture, xz);
                for (int s = 0; s < ys.Count - skipLowest; s++)
                {
                    if (rng.NextDouble() < 0.25)
                    {
                        continue;   // buraco na prateleira (alguém levou)
                    }
                    var at = new Vector3(xz.x, ys[s] + 0.002f, xz.z);
                    var go = Model(k, pool[rng.Next(pool.Length)], at, facing, Anchor.Floor, Prop, collider: false, claim: false,
                        yawOffset: (float)(rng.NextDouble() * 40.0 - 20.0));
                    if (go != null)
                    {
                        placed++;
                    }
                }
            }
            return placed;
        }

        private void DeconDressing(FacilityKit k, DepthsNode n, int back, float L, float P, float vb, float vf, float s0, float zc, float height, float half, Random rng)
        {
            var inn = DirVec(back);
            var along = AlongU(back);
            int placed = 0;
            float za = (P + L) / 2f;
            int Count(GameObject g)
            {
                if (g != null)
                {
                    placed++;
                }
                return g != null ? 1 : 0;
            }

            // ---- chegada (contaminada)
            Count(Model(k, "barrel_03", S(back, L - 1.0f, 0f, vb - 0.9f), -inn, yawOffset: rng.Next(360)));
            Count(Model(k, "barrel_03", S(back, L - 2.1f, 0f, vb - 0.75f), -inn, yawOffset: rng.Next(360)));
            Count(Model(k, "hand_truck", S(back, L - 3.4f, 0f, vb - 0.7f), -along, yawOffset: 12f));
            Count(Model(k, "trashbag", S(back, za + 0.6f, 0f, -vf + 0.7f), inn, yawOffset: rng.Next(360)));
            Count(Model(k, "trashbag", S(back, za + 1.4f, 0f, -vf + 0.9f), inn, yawOffset: rng.Next(360)));
            Count(Model(k, "WetFloorSign_01", S(back, P + 1.1f, 0f, 2.3f), along, yawOffset: 20f));
            Count(Model(k, "rubber_boots", S(back, L - 2.8f, 0f, -vf + 0.45f), inn, nodes: new[] { "rubber_boots_dirty_l", "rubber_boots_dirt_r" }));
            Count(Model(k, "old_gas_mask", S(back, L - 3.4f, 2.4f, -vf + 0.22f), inn, Anchor.Ceiling, claim: false));
            k.Cylinder(steel, S(back, L - 3.4f, 2.4f, -vf), S(back, L - 3.4f, 2.42f, -vf + 0.25f), 0.02f, 6, caps: true);
            foreach (float du in new[] { -2.2f, 2.2f })
            {
                var lamp = Model(k, "security_light", S(back, za + du, 4.4f, vb - 0.02f), -inn, Anchor.Wall, claim: false, collider: false);
                if (Count(lamp) > 0)
                {
                    k.Spot(S(back, za + du, 4.1f, vb - 0.5f), (-inn + Vector3.down * 0.9f).normalized, new Color(1f, 0.78f, 0.45f), 1500f, 14f, 70f, true);
                }
            }

            // ---- área dos chuveiros: estante de químicos de verdade na parede da frente
            float ru = s0 - 0.2f;
            var rack = Model(k, "worn_metal_rack", S(back, ru, 0f, -vf + 0.03f), inn, Anchor.Wall);
            if (rack != null)
            {
                placed++;
                placed += StockSurfaces(k, rack, S(back, ru, 0f, -vf + 0.42f), along, 0.38f, inn, Chemicals, rng);
                Count(Model(k, "industrial_pastic_container", S(back, ru - 1.25f, 0f, -vf + 0.5f), inn, yawOffset: 8f));
            }
            else
            {
                ShelfJars(k, n, (back + 2) % 4, half, -ru, rng);
            }
            Count(Model(k, "WetFloorSign_01", S(back, s0 - 2.4f, 0f, 2.25f), -along, yawOffset: -15f));
            Count(Model(k, "korean_fire_extinguisher_01", S(back, -P + 2.0f, 0f, -vf + 0.3f), inn));
            Count(Model(k, "fire_alarm", S(back, -P + 2.0f, 1.55f, -vf + 0.01f), inn, Anchor.Wall, claim: false));
            Count(Model(k, "drain_cleaner", S(back, s0 - 4.8f, 0f, vb - 2.45f), -inn, claim: false, collider: false, yawOffset: 30f));

            // ---- setor limpo: carrinho com maleta e prancheta, banquinhos, lixeira, caixas
            var cart = TryModel(k, "industrial_storage_cart", new[]
            {
                S(back, -L + 1.6f, 0f, 3.2f), S(back, -L + 1.6f, 0f, -3.2f), S(back, zc, 0f, 3.4f), S(back, zc, 0f, -3.4f),
            }, along);
            if (Count(cart) > 0)
            {
                var top = Surfaces(k, cart, cart.transform.localPosition);
                if (top.Count > 0)
                {
                    var c = cart.transform.localPosition;
                    Count(Model(k, "medical_box", new Vector3(c.x, top[0] + 0.002f, c.z) + along * 0.35f, inn, claim: false, collider: false, yawOffset: 8f));
                    Count(Model(k, "clipboard", new Vector3(c.x, top[0] + 0.002f, c.z) - along * 0.4f, inn, claim: false, collider: false, yawOffset: -14f));
                }
            }
            Count(TryModel(k, "metal_stool_01", new[] { S(back, zc - 1.2f, 0f, vb - 2.0f), S(back, zc + 1.6f, 0f, vb - 2.1f) }, inn));
            Count(TryModel(k, "metal_stool_01", new[] { S(back, zc + 2.2f, 0f, vb - 1.6f), S(back, zc - 2.4f, 0f, vb - 1.8f) }, inn, yaw: 25f));
            Count(TryModel(k, "metal_trash_can", new[] { S(back, -L + 0.7f, 0f, -vf + 0.7f), S(back, -L + 0.7f, 0f, vb - 0.7f) }, inn,
                nodes: new[] { "metal_trash_can", "metal_trash_can_lid", "metal_trash_can_handle_left", "metal_trash_can_handle_right" }));
            Count(TryModel(k, "plastic_crate_03", new[] { S(back, -L + 0.8f, 0f, 2.5f), S(back, -L + 0.8f, 0f, -2.6f) }, along));
            Plugin.Log.LogInfo($"Company depths: Decon models placed: {placed}");
        }
    }
}
