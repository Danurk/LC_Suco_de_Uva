using System.Collections.Generic;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Company
{
    /// <summary>
    /// Interruptores de luz das salas das profundezas: cada sala tem um grupo de "luzes de trabalho" (holofotes fortes,
    /// tubos acesos) que começa desligado; a alavanca na parede, perto das portas, liga e desliga o grupo. O host
    /// decide ("DSwitchUp" -> "DSwitch" para todos); os grupos são numerados na ordem de montagem, igual em todos os
    /// clientes (a planta é a mesma). A luz de base continua (fraca), então a sala nunca fica um breu total.
    /// </summary>
    internal partial class DepthsManager
    {
        private class SwitchGroup
        {
            public GameObject Lights;
            public readonly List<(Transform, Quaternion)> Levers = new List<(Transform, Quaternion)>();
            public readonly List<InteractTrigger> Triggers = new List<InteractTrigger>();
            public readonly List<AudioSource> Clicks = new List<AudioSource>();
            public bool On;
        }

        private readonly List<SwitchGroup> switchGroups = new List<SwitchGroup>();
        private static AudioClip switchClip;

        public static void RegisterSwitches()
        {
            Net.On("DSwitchUp", (s, r) =>
            {
                r.ReadValueSafe(out int index);
                if (!Net.IsHost)
                {
                    return;
                }
                HostWhenBuilt(m =>
                {
                    if (index < 0 || index >= m.switchGroups.Count)
                    {
                        return;
                    }
                    bool want = !m.switchGroups[index].On;
                    Net.ToAll("DSwitch", w =>
                    {
                        w.WriteValueSafe(index);
                        w.WriteValueSafe(want);
                    });
                });
            });
            Net.On("DSwitch", (s, r) =>
            {
                r.ReadValueSafe(out int index);
                r.ReadValueSafe(out bool on);
                Instance?.SetSwitch(index, on, sound: true);
            });
        }

        /// <summary>Começa um grupo de luzes de trabalho da sala (desligado): ponha as luzes e os tubos acesos nele e depois chame <see cref="EndWorkLights"/>.</summary>
        private FacilityKit BeginWorkLights(FacilityKit k) => k.Part("WorkLights", Vector3.zero);

        /// <summary>Fecha o grupo e devolve o número dele (para os interruptores).</summary>
        private int EndWorkLights(FacilityKit group)
        {
            group.Flush("WorkLights");
            var g = new SwitchGroup { Lights = group.Root.gameObject };
            g.Lights.SetActive(false);
            switchGroups.Add(g);
            return switchGroups.Count - 1;
        }

        /// <summary>Holofote de trabalho no teto (caixa com o tubo, que só acende junto com a luz), num grupo de luzes de trabalho.</summary>
        private void WorkLamp(FacilityKit k, FacilityKit group, Vector3 ceiling, Color color, float candela, float range, float angle = 120f)
        {
            k.Box(steel, ceiling + V(-0.7f, -0.28f, -0.35f), ceiling + V(0.7f, 0f, 0.35f));
            k.Box(black, ceiling + V(-0.62f, -0.29f, -0.27f), ceiling + V(0.62f, -0.28f, 0.27f), FacilityKit.Faces.NY);
            group.Box(tube, ceiling + V(-0.6f, -0.3f, -0.25f), ceiling + V(0.6f, -0.285f, 0.25f), FacilityKit.Faces.NY);
            group.Spot(ceiling + V(0f, -0.4f, 0f), Vector3.down, color, candela, range, angle, false);
        }

        /// <summary>Interruptor de alavanca na parede d (u ao longo, na altura da mão), ligado ao grupo <paramref name="group"/>.</summary>
        private void LightSwitch(FacilityKit k, int group, int d, float u, float y = 1.55f, string label = "WORK LIGHTS")
        {
            if (group < 0 || group >= switchGroups.Count)
            {
                return;
            }
            var g = switchGroups[group];
            var inward = -DirVec(d);
            var c = S(d, u, y, H(d) - 0.03f);
            var rot = Quaternion.LookRotation(inward);
            k.RotBox(steel, c + inward * 0.04f, rot, V(0.34f, 0.5f, 0.08f));
            k.RotBox(black, c + inward * 0.085f, rot, V(0.22f, 0.34f, 0.01f));
            k.RotBox(hazard, c + inward * 0.04f + Vector3.up * 0.33f, rot, V(0.34f, 0.12f, 0.08f));
            k.Label(label, c + inward * 0.081f + Vector3.up * 0.33f, inward, 0.3f, new Color(0.1f, 0.08f, 0.04f), 3100 + group * 7 + switchGroups.Count);
            k.Label("ON", c + inward * 0.091f + Vector3.up * 0.2f, inward, 0.12f, new Color(0.8f, 0.9f, 0.8f), 3101 + group * 7);
            k.Label("OFF", c + inward * 0.091f - Vector3.up * 0.2f, inward, 0.14f, new Color(0.9f, 0.5f, 0.4f), 3102 + group * 7);
            // alavanca: peça separada com o pivô no meio da placa (gira em volta do eixo ao longo da parede)
            var lever = k.Part("SwitchLever", c + inward * 0.09f);
            lever.Root.localRotation = rot;
            lever.Box(steel, V(-0.025f, -0.02f, 0f), V(0.025f, 0.16f, 0.05f));
            lever.Box(redGlass, V(-0.05f, 0.14f, 0.02f), V(0.05f, 0.2f, 0.09f));
            lever.Flush("SwitchLever");
            g.Levers.Add((lever.Root, rot));
            lever.Root.localRotation = rot * Quaternion.Euler(g.On ? 10f : 150f, 0f, 0f);
            // gatilho "[E]" (camada dos interagíveis do jogo)
            var go = new GameObject("InteractTrigger");
            go.transform.SetParent(k.Root, false);
            go.transform.localPosition = c + inward * 0.12f;
            go.transform.localRotation = rot;
            go.layer = 9;
            go.tag = "InteractTrigger";
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = V(0.5f, 0.65f, 0.3f);
            var trigger = go.AddComponent<InteractTrigger>();
            trigger.hoverTip = g.On ? "Lights off : [E]" : "Lights on : [E]";
            trigger.disabledHoverTip = "";
            trigger.hoverIcon = WarpPipe.HoverIcon();
            trigger.interactable = true;
            trigger.oneHandedItemAllowed = true;
            trigger.twoHandedItemAllowed = true;
            trigger.holdInteraction = false;
            trigger.interactCooldown = true;
            trigger.cooldownTime = 0.5f;
            trigger.onInteract = new InteractEvent();
            trigger.onInteractEarly = new InteractEvent();
            trigger.onInteractEarlyOtherClients = new InteractEvent();
            trigger.onStopInteract = new InteractEvent();
            trigger.onCancelAnimation = new InteractEvent();
            trigger.holdingInteractEvent = new InteractEventFloat();
            int index = group;
            trigger.onInteract.AddListener(p => Net.ToHost("DSwitchUp", w => w.WriteValueSafe(index)));
            g.Triggers.Add(trigger);
            if (switchClip == null)
            {
                switchClip = DrillFx.FirstClip("LightSwitch", "FlashlightClick", "ButtonPress");
            }
            g.Clicks.Add(DrillFx.Source(k.Root, k.Root.TransformPoint(c), 12f, false));
        }

        /// <summary>O ponto (x, z) da sala cai num canto cortado (chanfro/recorte), com folga <paramref name="margin"/>?</summary>
        private bool InCutCorner(DepthsNode n, float x, float z, float margin)
        {
            if (n.CutMask == 0 || n.Cut <= 0f)
            {
                return false;
            }
            var p = V(x, 0f, z);
            for (int a = 0; a < 4; a++)
            {
                if ((n.CutMask & (1 << a)) == 0)
                {
                    continue;
                }
                int b = (a + 1) % 4;
                var corner = DirVec(a) * H(a) + DirVec(b) * H(b);
                float da = Vector3.Dot(corner - p, DirVec(a)), db = Vector3.Dot(corner - p, DirVec(b));
                if (n.Notch ? da < n.Cut + margin && db < n.Cut + margin : da + db < n.Cut + margin * 1.5f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Luzes de trabalho da sala inteira (desligadas) + um interruptor ao lado de cada porta: holofotes numa grade
        /// (passo <paramref name="spacing"/>, deslocada de <paramref name="offset"/>) presos no teto ou pendurados por
        /// hastes em <paramref name="y"/>; pulam cantos cortados, a faixa junto das paredes e os círculos de
        /// <paramref name="avoid"/> (peças que sobem até o teto). Só as primeiras <paramref name="maxSpots"/> têm luz de
        /// verdade; a intensidade cresce com a altura. Devolve o grupo (para outros interruptores).
        /// </summary>
        private int RoomWorkLights(FacilityKit k, DepthsNode n, float height, Color color, float spacing = 6.5f, float offset = 0f, float y = -1f,
            (Vector3 c, float r)[] avoid = null, int maxSpots = 10)
        {
            if (y < 0f)
            {
                y = height;
            }
            float candela = Mathf.Min(3600f, TubeCandela * 1.3f * (y / 9f) * (y / 9f));
            var group = BeginWorkLights(k);
            var spots = new List<Vector3>();
            int lamps = 0;
            // grade centrada no meio da sala (+ deslocamento), só dentro da faixa útil
            int ix = Mathf.FloorToInt((rhx - 2.2f - offset) / spacing), iz = Mathf.FloorToInt((rhz - 2.2f - offset) / spacing);
            for (int i = -ix - 1; i <= ix + 1; i++)
            {
                for (int j = -iz - 1; j <= iz + 1; j++)
                {
                    float x = i * spacing + offset, z = j * spacing + offset;
                    if (Mathf.Abs(x) > rhx - 2.2f || Mathf.Abs(z) > rhz - 2.2f || InCutCorner(n, x, z, 1.8f))
                    {
                        continue;
                    }
                    bool blocked = false;
                    if (avoid != null)
                    {
                        foreach (var (c, r) in avoid)
                        {
                            blocked |= new Vector2(x - c.x, z - c.z).magnitude < r;
                        }
                    }
                    if (blocked)
                    {
                        continue;
                    }
                    var p = V(x, y, z);
                    if (y < height - 0.05f)
                    {
                        // pendurado: duas hastes até o teto
                        foreach (float dx in new[] { -0.55f, 0.55f })
                        {
                            k.Box(steel, p + V(dx - 0.02f, 0f, -0.02f), V(p.x + dx + 0.02f, height, p.z + 0.02f));
                        }
                    }
                    k.Box(steel, p + V(-0.7f, -0.28f, -0.35f), p + V(0.7f, 0f, 0.35f));
                    k.Box(black, p + V(-0.62f, -0.29f, -0.27f), p + V(0.62f, -0.28f, 0.27f), FacilityKit.Faces.NY);
                    k.Box(hazard, p + V(-0.72f, -0.3f, -0.37f), p + V(-0.6f, -0.02f, 0.37f));
                    group.Box(tube, p + V(-0.6f, -0.3f, -0.25f), p + V(0.6f, -0.285f, 0.25f), FacilityKit.Faces.NY);
                    spots.Add(p + V(0f, -0.4f, 0f));
                    lamps++;
                }
            }
            // luz de verdade espalhada: as mais longe umas das outras primeiro (não só um canto)
            var chosen = new List<Vector3>();
            while (chosen.Count < maxSpots && spots.Count > 0)
            {
                int best = 0;
                float bestD = -1f;
                for (int i = 0; i < spots.Count; i++)
                {
                    float d = chosen.Count == 0 ? -spots[i].sqrMagnitude : float.MaxValue;
                    foreach (var c in chosen)
                    {
                        d = Mathf.Min(d, (spots[i] - c).sqrMagnitude);
                    }
                    if (d > bestD)
                    {
                        bestD = d;
                        best = i;
                    }
                }
                chosen.Add(spots[best]);
                spots.RemoveAt(best);
            }
            float boost = lamps > chosen.Count && chosen.Count > 0 ? Mathf.Min(1.8f, Mathf.Sqrt((float)lamps / chosen.Count)) : 1f;
            foreach (var c in chosen)
            {
                group.Spot(c, Vector3.down, color, candela * boost, y + 6f, 140f, false);
            }
            int g = EndWorkLights(group);
            // interruptor ao lado de cada porta (lado direito; se não couber, o esquerdo)
            for (int d = 0; d < 4; d++)
            {
                if (!n.Open[d])
                {
                    continue;
                }
                float du = n.DoorU[d];
                float u = du + DoorHalf + 0.95f;
                if (u > HU(d) - 0.6f || InCutCorner(n, S(d, u, 0f, H(d)).x, S(d, u, 0f, H(d)).z, 0.3f))
                {
                    u = du - DoorHalf - 0.95f;
                }
                Claim(Vector3.Min(S(d, u - 0.45f, 0f, H(d) - 0.9f), S(d, u + 0.45f, 0f, H(d))), Vector3.Max(S(d, u - 0.45f, 0f, H(d) - 0.9f), S(d, u + 0.45f, 0f, H(d))));
                LightSwitch(k, g, d, u);
            }
            Plugin.Log.LogInfo($"Company depths: {n.Kind} work lights: {lamps} lamps, {chosen.Count} lights, switch group {g}");
            return g;
        }

        private void SetSwitch(int index, bool on, bool sound)
        {
            if (index < 0 || index >= switchGroups.Count)
            {
                return;
            }
            var g = switchGroups[index];
            if (g.On == on)
            {
                return;
            }
            g.On = on;
            if (g.Lights != null)
            {
                g.Lights.SetActive(on);
            }
            foreach (var (l, rot) in g.Levers)
            {
                if (l != null)
                {
                    // alavanca para cima = ligado, para baixo = desligado
                    l.localRotation = rot * Quaternion.Euler(on ? 10f : 150f, 0f, 0f);
                }
            }
            foreach (var t in g.Triggers)
            {
                if (t != null)
                {
                    t.hoverTip = on ? "Lights off : [E]" : "Lights on : [E]";
                }
            }
            if (sound && switchClip != null)
            {
                foreach (var a in g.Clicks)
                {
                    if (a != null)
                    {
                        a.PlayOneShot(switchClip, 0.8f);
                    }
                }
            }
        }
    }
}
