using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using UnityEngine;
using Faces = BowserMod.Company.FacilityKit.Faces;
using Random = System.Random;

namespace BowserMod.Company
{
    /// <summary>
    /// Viveiro mais tomado pela natureza (plantas no chão livre, tufos saindo das paredes, cogumelos que brilham, musgo
    /// pendurado na irrigação) e o susto: a criatura que fugiu do A-03 está agarrada no teto, em cima do caminho.
    /// Quando alguém passa embaixo dela ou olha para ela, ela chia e foge correndo pelo teto até um duto aberto.
    /// Só visual e só local (cada cliente leva o seu susto); sem dano.
    /// </summary>
    internal partial class DepthsManager
    {
        private void VivariumExtras(FacilityKit k, DepthsNode n, float height, float habR, Random rng)
        {
            var paths = new List<(Vector3 a, Vector3 b)>();
            for (int d = 0; d < 4; d++)
            {
                if (n.Open[d])
                {
                    var door = S(d, n.DoorU[d], 0f, H(d));
                    paths.Add((door, door - DirVec(d) * (H(d) - 6f)));
                }
            }
            bool OnPath(Vector3 p)
            {
                float r = new Vector2(p.x, p.z).magnitude;
                if (r < habR + 1.4f || (r > 5.6f && r < 8.4f))
                {
                    return true;
                }
                foreach (var (a, b) in paths)
                {
                    var ab = b - a;
                    float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
                    if ((a + ab * t - p).magnitude < 2.0f)
                    {
                        return true;
                    }
                }
                return false;
            }

            // --- plantas no chão livre
            var glowCap = kit.Glow("MushroomGlow", new Color(0.35f, 0.95f, 0.8f));
            var stem = kit.Plain("MushroomStem", new Color(0.75f, 0.72f, 0.62f));
            var moss = kit.Plain("HangingMoss", new Color(0.18f, 0.3f, 0.12f));
            int plants = 0, shrooms = 0;
            for (int tries = 0; tries < 220 && plants < 55; tries++)
            {
                var p = V(Rnd(rng, -rhx + 0.8f, rhx - 0.8f), 0f, Rnd(rng, -rhz + 0.8f, rhz - 0.8f));
                if (OnPath(p) || InCutCorner(n, p.x, p.z, 0.5f) || !Fits(p - V(0.45f, 0f, 0.45f), p + V(0.45f, 0f, 0.45f)))
                {
                    continue;
                }
                Claim(p - V(0.4f, 0f, 0.4f), p + V(0.4f, 0f, 0.4f));
                // junto da parede crescem maiores
                float wall = Mathf.Min(rhx - Mathf.Abs(p.x), rhz - Mathf.Abs(p.z));
                float h = wall < 2f ? Rnd(rng, 0.9f, 1.8f) : Rnd(rng, 0.35f, 1.0f);
                int pick = rng.Next(10);
                var mat = pick < 6 ? leafGreen : pick < 8 ? leafPurple : leafTealGlow;
                Plant(k, p, h, mat, 5 + rng.Next(4), rng);
                if (rng.NextDouble() < 0.4)
                {
                    Plant(k, p + V(Rnd(rng, -0.3f, 0.3f), 0f, Rnd(rng, -0.3f, 0.3f)), h * 0.5f, leafGreen, 4, rng);
                }
                plants++;
                // cogumelos em volta de algumas
                if (rng.NextDouble() < 0.35)
                {
                    for (int m = 0; m < 3 + rng.Next(4); m++)
                    {
                        var c = p + V(Rnd(rng, -0.5f, 0.5f), 0f, Rnd(rng, -0.5f, 0.5f));
                        float sh = Rnd(rng, 0.08f, 0.28f), cap = sh * Rnd(rng, 0.5f, 0.9f);
                        k.Cylinder(stem, c, c + Vector3.up * sh, 0.018f + sh * 0.08f, 6);
                        k.Cylinder(glowCap, c + Vector3.up * sh, c + Vector3.up * (sh + cap * 0.35f), cap, 10, caps: true);
                        shrooms++;
                    }
                }
            }

            // --- tufos saindo das paredes (rachaduras), de 1,5 a 7 m de altura
            int clumps = 0;
            for (int i = 0; i < 26; i++)
            {
                int d = rng.Next(4);
                float u = Rnd(rng, -HU(d) + 1f, HU(d) - 1f);
                if (n.Open[d] && Mathf.Abs(u - n.DoorU[d]) < DoorHalf + 1.2f)
                {
                    continue;
                }
                var wallP = S(d, u, Rnd(rng, 1.5f, Mathf.Min(7f, height - 2f)), H(d) - 0.05f);
                if (InCutCorner(n, wallP.x, wallP.z, 0.6f))
                {
                    continue;
                }
                var inward = Inward(d);
                for (int l = 0; l < 7; l++)
                {
                    var dir = Quaternion.AngleAxis(Rnd(rng, -70f, 70f), Vector3.up) * Quaternion.AngleAxis(Rnd(rng, -50f, 30f), AlongU(d)) * inward;
                    float len = Rnd(rng, 0.35f, 0.8f);
                    var normal = Vector3.Cross(dir, Vector3.up).sqrMagnitude > 0.01f ? Vector3.Cross(dir, Vector3.up).normalized : AlongU(d);
                    var c = wallP + dir * (len / 2f);
                    var mat = l % 4 == 0 ? leafTealGlow : leafGreen;
                    k.Quad(mat, c, normal, len * 0.45f, len);
                    k.Quad(mat, c, -normal, len * 0.45f, len);
                }
                k.Beam(rootWood, wallP + Vector3.up * 0.4f, wallP + Vector3.down * Rnd(rng, 0.6f, 1.6f) + AlongU(d) * Rnd(rng, -0.4f, 0.4f), 0.04f);
                clumps++;
            }

            // --- musgo pendurado nos canos de irrigação (y = altura - 1,4, junto de duas paredes)
            foreach (int d in Enumerable.Range(0, 4).Where(d => !n.Open[d]).Take(2))
            {
                for (float u = -HU(d) + 1.2f; u < HU(d) - 1f; u += Rnd(rng, 0.5f, 1.3f))
                {
                    var top = S(d, u, height - 1.4f, H(d) - 0.4f);
                    float len = Rnd(rng, 0.4f, 1.6f);
                    k.Beam(moss, top, top + Vector3.down * len + AlongU(d) * Rnd(rng, -0.1f, 0.1f), Rnd(rng, 0.02f, 0.05f));
                }
            }

            // --- a criatura no teto: em cima do caminho da passagem mais longe do A-03 (quem chega passa embaixo)
            if (paths.Count > 0)
            {
                var (door, inner) = paths[paths.Count - 1];
                var spot = Vector3.Lerp(door, inner, 0.45f);
                spot.y = height;
                // o duto para onde ela foge: no teto, perto da parede mais próxima ao lado do caminho
                var side = Vector3.Cross(Vector3.up, (inner - door).normalized);
                var vent = spot + side * 3.6f;
                vent.x = Mathf.Clamp(vent.x, -rhx + 1.5f, rhx - 1.5f);
                vent.z = Mathf.Clamp(vent.z, -rhz + 1.5f, rhz - 1.5f);
                vent.y = height;
                CeilingVent(k, vent);
                // ela corre até embaixo da boca do duto (0,9 m abaixo do teto) e sobe para dentro da caixa
                BuildCeilingCreature(k, spot + Vector3.down * 0.45f, vent + Vector3.down * (DuctDrop + 0.45f));
            }
            Plugin.Log.LogInfo($"Company depths: Vivarium extras: {plants} plants, {shrooms} mushrooms, {clumps} wall clumps");
        }

        /// <summary>Duto de ventilação no teto, com a grelha arrancada pendurada por um lado.</summary>
        /// <summary>Quanto a caixa do duto desce do teto.</summary>
        private const float DuctDrop = 0.9f;

        private void CeilingVent(FacilityKit k, Vector3 c)
        {
            // caixa de chapa pendurada no teto (paredes de 5 cm, oca), boca escura embaixo, aberta
            float y0 = -DuctDrop, w = 0.75f, t = 0.05f;
            var duct = kit.TexMat("TexDuct", "TexturesCom_Metal_SteelBattered_512_albedo", new Color(0.62f, 0.64f, 0.62f), new Vector2(0.8f, 0.8f), "DirtySmoothSteel");
            k.Box(duct, c + V(-w, y0, -w), c + V(w, 0f, -w + t));
            k.Box(duct, c + V(-w, y0, w - t), c + V(w, 0f, w));
            k.Box(duct, c + V(-w, y0, -w + t), c + V(-w + t, 0f, w - t));
            k.Box(duct, c + V(w - t, y0, -w + t), c + V(w, 0f, w - t));
            // interior escuro (o fundo do duto some no preto) e o lábio de reforço da boca
            k.Box(black, c + V(-w + t, -0.02f, -w + t), c + V(w - t, -0.01f, w - t), Faces.NY);
            foreach (var (a, b) in new[] { (V(-w + t, y0, -w + t), V(w - t, 0f, -w + t + 0.005f)), (V(-w + t, y0, w - t - 0.005f), V(w - t, 0f, w - t)),
                (V(-w + t, y0, -w + t), V(-w + t + 0.005f, 0f, w - t)), (V(w - t - 0.005f, y0, -w + t), V(w - t, 0f, w - t)) })
            {
                k.Box(black, c + a, c + b);
            }
            k.Box(steel, c + V(-w - 0.04f, y0 - 0.04f, -w - 0.04f), c + V(w + 0.04f, y0, -w + 0.04f));
            k.Box(steel, c + V(-w - 0.04f, y0 - 0.04f, w - 0.04f), c + V(w + 0.04f, y0, w + 0.04f));
            k.Box(steel, c + V(-w - 0.04f, y0 - 0.04f, -w + 0.04f), c + V(-w + 0.04f, y0, w - 0.04f));
            k.Box(steel, c + V(w - 0.04f, y0 - 0.04f, -w + 0.04f), c + V(w + 0.04f, y0, w - 0.04f));
            // o tubo de ventilação sai da caixa e vai até a parede mais próxima, colado no teto, com abraçadeiras
            float dx = Mathf.Min(rhx - Mathf.Abs(c.x), rhz - Mathf.Abs(c.z));
            Vector3 dir = rhx - Mathf.Abs(c.x) < rhz - Mathf.Abs(c.z) ? new Vector3(Mathf.Sign(c.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(c.z));
            var start = c + dir * w + Vector3.down * 0.35f;
            var end = c + dir * (dx + 0.1f) + Vector3.down * 0.35f;
            var perp = Vector3.Cross(Vector3.up, dir);
            k.Box(duct, Vector3.Min(start - perp * 0.35f - Vector3.up * 0.3f, end + perp * 0.35f + Vector3.up * 0.3f),
                Vector3.Max(start - perp * 0.35f - Vector3.up * 0.3f, end + perp * 0.35f + Vector3.up * 0.3f));
            for (float s = 0.6f; s < dx - w; s += 1.2f)
            {
                var band = start + dir * s;
                k.Box(steel, Vector3.Min(band - perp * 0.38f - Vector3.up * 0.33f - dir * 0.04f, band + perp * 0.38f + Vector3.up * 0.33f + dir * 0.04f),
                    Vector3.Max(band - perp * 0.38f - Vector3.up * 0.33f - dir * 0.04f, band + perp * 0.38f + Vector3.up * 0.33f + dir * 0.04f));
                k.Cylinder(steel, band + perp * 0.3f + Vector3.up * 0.3f, band + perp * 0.3f + Vector3.up * 0.36f, 0.012f, 6);
                k.Cylinder(steel, band - perp * 0.3f + Vector3.up * 0.3f, band - perp * 0.3f + Vector3.up * 0.36f, 0.012f, 6);
            }
            // grelha arrancada, pendurada pela dobradiça de um lado da boca
            var hinge = c + V(-w, y0 - 0.04f, 0f);
            var rot = Quaternion.Euler(0f, 0f, -75f);
            k.RotBox(steel, hinge + rot * V(0.5f, 0f, 0f), rot, V(1.0f, 0.03f, 1.0f));
            for (int i = 0; i < 6; i++)
            {
                k.RotBox(black, hinge + rot * V(0.15f + i * 0.14f, -0.02f, 0f), rot, V(0.06f, 0.01f, 0.9f));
            }
            // arranhões fundos em volta
            for (int i = 0; i < 5; i++)
            {
                k.RotBox(black, c + V(0.7f + i * 0.06f, -0.003f, -0.2f + i * 0.08f), Quaternion.Euler(0f, 20f + i * 4f, 0f), V(0.02f, 0.004f, 0.6f));
            }
        }

        /// <summary>A criatura agarrada no teto (cabeça para baixo, seis pernas compridas abertas), com o comportamento.</summary>
        private void BuildCeilingCreature(FacilityKit k, Vector3 at, Vector3 vent)
        {
            var skin = kit.Plain("CreatureSkin", new Color(0.5f, 0.53f, 0.45f));
            var dark = kit.Plain("CreatureDark", new Color(0.14f, 0.15f, 0.12f));
            var glow = kit.Glow("CreatureGlow", new Color(0.18f, 0.55f, 0.45f));
            var fwd = vent - at;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;

            var root = k.Part("CeilingCreature", at);
            root.Root.localRotation = Quaternion.LookRotation(fwd);
            // corpo: segmentos alongados, costas (para cima) encostadas no teto
            var body = root.Part("Body", Vector3.zero);
            body.RotBox(skin, V(0f, 0.05f, -0.1f), Quaternion.identity, V(0.55f, 0.34f, 1.1f));
            body.RotBox(skin, V(0f, 0.08f, -0.85f), Quaternion.Euler(-8f, 0f, 0f), V(0.4f, 0.26f, 0.7f));
            body.RotBox(skin, V(0f, 0.12f, -1.4f), Quaternion.Euler(-14f, 0f, 0f), V(0.18f, 0.14f, 0.7f));
            body.RotBox(skin, V(0f, 0.04f, 0.55f), Quaternion.identity, V(0.45f, 0.3f, 0.45f));
            for (int i = 0; i < 7; i++)
            {
                // costelas aparecendo na barriga (virada para baixo)
                body.RotBox(dark, V(0f, -0.12f, -0.55f + i * 0.13f), Quaternion.identity, V(0.5f - i * 0.02f, 0.03f, 0.04f));
            }
            for (int i = 0; i < 5; i++)
            {
                body.Box(glow, V(-0.2f + i * 0.1f, -0.125f, 0.25f - (i % 2) * 0.1f), V(-0.17f + i * 0.1f, -0.115f, 0.28f - (i % 2) * 0.1f));
            }
            body.Flush("CreatureBody");
            // cabeça: alongada, caindo para a frente e para baixo, sem olhos (manchas que brilham fraco)
            var head = root.Part("Head", V(0f, 0f, 0.8f));
            head.RotBox(skin, V(0f, -0.12f, 0.25f), Quaternion.Euler(28f, 0f, 0f), V(0.26f, 0.24f, 0.6f));
            head.RotBox(skin, V(0f, -0.32f, 0.5f), Quaternion.Euler(40f, 0f, 0f), V(0.2f, 0.12f, 0.36f));
            head.RotBox(dark, V(0f, -0.38f, 0.42f), Quaternion.Euler(55f, 0f, 0f), V(0.17f, 0.04f, 0.3f));
            for (int i = 0; i < 6; i++)
            {
                head.RotBox(ceramic, V(-0.07f + i * 0.028f, -0.4f, 0.55f), Quaternion.Euler(70f, 0f, 0f), V(0.012f, 0.06f, 0.012f));
            }
            head.Box(glow, V(-0.1f, -0.06f, 0.32f), V(-0.06f, -0.03f, 0.36f));
            head.Box(glow, V(0.06f, -0.06f, 0.32f), V(0.1f, -0.03f, 0.36f));
            head.Flush("CreatureHead");
            // pernas: raiz no corpo (pivô), joelho para baixo e para fora, pé no teto
            var legs = new List<Transform>();
            foreach (float s in new[] { -1f, 1f })
            {
                foreach (float z in new[] { -0.55f, 0f, 0.5f })
                {
                    var legK = root.Part("Leg", V(s * 0.25f, 0.02f, z));
                    var knee = V(s * 0.75f, -0.5f, z * 0.3f + 0.1f);
                    var foot = V(s * 1.45f, 0.43f, z * 0.9f + (z > 0f ? 0.5f : z < 0f ? -0.3f : 0.1f));
                    legK.Beam(skin, Vector3.zero, knee, 0.06f);
                    legK.Beam(skin, knee, foot, 0.04f);
                    legK.Beam(dark, foot, foot + V(s * 0.15f, 0.02f, 0.05f), 0.025f);
                    legK.Beam(dark, foot, foot + V(s * 0.12f, 0.02f, -0.08f), 0.025f);
                    legK.Flush("CreatureLeg");
                    legs.Add(legK.Root);
                }
            }
            var c = root.Root.gameObject.AddComponent<CeilingCreature>();
            c.Init(head.Root, body.Root, legs, vent);
        }
    }

    /// <summary>
    /// Comportamento da criatura do teto: respira, vira a cabeça para quem chega perto; quando o jogador local passa
    /// embaixo ou olha direto para ela, chia, espera um instante e corre pelo teto até o duto, some lá dentro e o som
    /// dela se afasta. Uma vez por cliente. Movimento contínuo, nada pisca.
    /// </summary>
    internal class CeilingCreature : MonoBehaviour
    {
        private Transform head, body;
        private List<Transform> legs;
        private Quaternion[] legRest;
        private Quaternion headRest;
        private Vector3 home, vent;
        private int state;
        private float stateTime;
        private AudioSource voice;
        private AudioClip hiss, crawl;

        public void Init(Transform head, Transform body, List<Transform> legs, Vector3 ventLocal)
        {
            this.head = head;
            this.body = body;
            this.legs = legs;
            legRest = legs.Select(l => l.localRotation).ToArray();
            headRest = head.localRotation;
            home = transform.localPosition;
            vent = ventLocal;
            voice = DrillFx.Source(transform, transform.position, 22f, false);
            hiss = DrillFx.FirstClip("SpiderAttack", "Spider1", "CentipedeShriek", "HoarderBugCry", "ScreamFromInside");
            crawl = DrillFx.FirstClip("SpiderWalk1", "CentipedeWalk", "VentCrawl", "Scuttle", "VentOpen1");
            DrillFx.LogMissing("SpiderAttack", "SpiderWalk1", "CentipedeWalk");
        }

        private void Update()
        {
            var p = PlayerWarp.Local;
            if (p == null || head == null)
            {
                return;
            }
            stateTime += Time.deltaTime;
            var world = transform.position;
            var eye = p.gameplayCamera != null ? p.gameplayCamera.transform : p.transform;
            var toMe = world - eye.position;
            float flat = new Vector2(toMe.x, toMe.z).magnitude;
            switch (state)
            {
                case 0:
                {
                    // respira devagar
                    float b = 1f + Mathf.Sin(Time.time * 2.4f) * 0.03f;
                    body.localScale = new Vector3(1f, b, 1f);
                    // olha para quem está perto
                    if (toMe.magnitude < 14f)
                    {
                        var look = transform.InverseTransformDirection(-toMe.normalized);
                        var want = Quaternion.LookRotation(Vector3.Lerp(Vector3.forward, look, 0.6f));
                        head.localRotation = Quaternion.Slerp(head.localRotation, headRest * want, Time.deltaTime * 1.5f);
                    }
                    bool under = flat < 3.2f && !p.isPlayerDead;
                    bool spotted = toMe.magnitude < 15f && Vector3.Dot(eye.forward, toMe.normalized) > 0.975f;
                    if (under || spotted)
                    {
                        state = 1;
                        stateTime = 0f;
                        if (voice != null && hiss != null)
                        {
                            voice.pitch = 0.75f;
                            voice.PlayOneShot(hiss, 1f);
                        }
                    }
                    break;
                }
                case 1:
                {
                    // encara, a cabeça treme um pouco (lento, sem piscar nada)
                    head.localRotation = headRest * Quaternion.Euler(Mathf.Sin(stateTime * 30f) * 2f, 0f, 0f);
                    if (stateTime > 0.55f)
                    {
                        state = 2;
                        stateTime = 0f;
                        if (voice != null && crawl != null)
                        {
                            voice.pitch = 1.3f;
                            voice.PlayOneShot(crawl, 0.9f);
                        }
                    }
                    break;
                }
                case 2:
                {
                    // corre pelo teto até o duto, pernas alternando
                    const float run = 2.0f;
                    float t = Mathf.Clamp01(stateTime / run);
                    float e = t * t * (3f - 2f * t);
                    transform.localPosition = Vector3.Lerp(home, vent, e);
                    for (int i = 0; i < legs.Count; i++)
                    {
                        if (legs[i] != null)
                        {
                            float ph = (i % 2 == 0 ? 0f : Mathf.PI) + (i / 3) * Mathf.PI;
                            legs[i].localRotation = legRest[i] * Quaternion.Euler(Mathf.Sin(stateTime * 22f + ph) * 18f, Mathf.Cos(stateTime * 22f + ph) * 14f, 0f);
                        }
                    }
                    if (t >= 1f)
                    {
                        state = 3;
                        stateTime = 0f;
                    }
                    break;
                }
                case 3:
                {
                    // encolhe as pernas, se espreme e sobe para dentro da caixa do duto; some lá dentro
                    float q = Mathf.Clamp01(stateTime / 1.0f);
                    transform.localPosition = vent + Vector3.up * (q * 1.3f);
                    transform.localScale = Vector3.one * Mathf.Lerp(1f, 0.55f, q);
                    for (int i = 0; i < legs.Count; i++)
                    {
                        if (legs[i] != null)
                        {
                            legs[i].localScale = Vector3.one * Mathf.Lerp(1f, 0.35f, q);
                        }
                    }
                    if (stateTime > 1.05f)
                    {
                        state = 4;
                        foreach (var r in GetComponentsInChildren<Renderer>())
                        {
                            r.gameObject.SetActive(false);
                        }
                        if (voice != null && crawl != null)
                        {
                            voice.transform.position = transform.position + Vector3.up * 0.5f;
                            voice.pitch = 0.8f;
                            voice.PlayOneShot(crawl, 0.5f);
                        }
                    }
                    break;
                }
            }
        }
    }
}
