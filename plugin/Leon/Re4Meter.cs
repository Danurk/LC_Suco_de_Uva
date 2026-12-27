using System.Collections.Generic;
using System.IO;
using BowserMod.Assets;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace BowserMod.Leon
{
    /// <summary>
    /// O medidor de vida do RE4 com as peças originais do UHD (core 027/034 + pacote 07000000, exportados por
    /// Leon/tools/hud/export_hud.py), montado como o IdSys do jogo (game/id_sys.cpp): árvore de peças com
    /// âncora, giro e cor multiplicada pela do pai (só grupos passam a posição adiante), curvas Hermite de
    /// escala, cor e giro a 30 quadros/s. A lógica é a do LifeMeter e do BulletInfo (game/cockpit.cpp).
    /// Coordenadas da tela do jogo: 640x480, origem no centro, y para cima.
    /// </summary>
    internal class Re4Meter
    {
        private const float Tick = 1f / 30f;
        // pl_life do Leon no começo do RE4; o anel inteiro é 2400 (com as ervas amarelas)
        public const float StartLife = 1200f;
        // a_ratio: vida e cores mostradas andam 10% por quadro até o valor novo
        private const float Ease = 0.9f;
        // peças aditivas sem shader aditivo na interface: transparência normal, mais fraca
        private const float AdditiveFallbackAlpha = 0.45f;

        private struct Key
        {
            public float T, Q, D0, D1;
        }

        private class Unit
        {
            public int Id, No, ParentNo, Kind, Level, TexId, Vtx, Loop, Dir, RotAxis, ScaleType, Blend, TexFlags;
            public Vector2 Pos, Size;
            public float Rot0;
            public float[] Col0 = new float[4], Col1 = new float[4];
            public Key[][] Curves = new Key[4][];
            public readonly int[] Timer = new int[4];
            public bool Visible = true;
            public int TexNo, TexPtn;
            public Texture2D[] Frames;
            public Unit Parent;
            // calculados a cada quadro
            public readonly float[] Col = new float[4];
            public float ScaleX = 1f, ScaleY = 1f, Rot;
            public float A = 1f, B, C, D = 1f, X, Y;
            public RawImage Image;
        }

        private readonly List<Unit> units = new List<Unit>();
        private readonly Dictionary<int, Unit> byId = new Dictionary<int, Unit>();
        private readonly List<Unit> drawn = new List<Unit>();
        private int levelMax;
        private float clock;
        private float life = -1f;
        private readonly float[] color0 = new float[4], color1 = new float[4];
        private readonly float[][] stateColor0 = new float[3][], stateColor1 = new float[3][];
        private static Material additive;
        private static bool additiveSearched;

        // ícone de bala visível (dispBulletIconMarkNo da arma na mão)
        private int activeMark;

        /// <summary>
        /// Monta o medidor dentro de parent (na escala da tela do jogo), com o ícone de bala de cada arma
        /// (o primeiro aparece; SetBulletMark troca); null sem os arquivos.
        /// </summary>
        public static Re4Meter Create(RectTransform parent, params int[] bulletMarks)
        {
            string dir = Path.Combine(ModAssets.Folder, "textures");
            string file = Path.Combine(dir, "re4hud.json");
            if (!File.Exists(file))
            {
                Plugin.Log.LogWarning("RE4 HUD data (re4hud.json) not found; Leon's health meter is hidden.");
                return null;
            }
            var meter = new Re4Meter();
            meter.activeMark = bulletMarks[0];
            meter.Build(JObject.Parse(File.ReadAllText(file)), dir, parent, bulletMarks);
            return meter;
        }

        private Unit U(int id) => byId.TryGetValue(id, out var u) ? u : null;

        private static Unit Read(JToken j)
        {
            var u = new Unit
            {
                Id = (int)j["id"], No = (int)j["no"], ParentNo = (int)j["parent"], Kind = (int)j["kind"], Level = (int)j["level"],
                TexId = (int)j["texId"], Vtx = (int)j["vtx"] & 0xF, Loop = (int)j["loop"], Dir = (int)j["dir"],
                RotAxis = (int)j["rotAxis"], ScaleType = (int)j["scaleType"], Blend = (int)j["blend"], TexFlags = (int)j["texFlags"],
                Pos = new Vector2((float)j["pos"][0], (float)j["pos"][1]),
                Size = new Vector2((float)j["size"][0], (float)j["size"][1]),
                Rot0 = (float)j["rot"][2],
            };
            for (int i = 0; i < 4; i++)
            {
                u.Col0[i] = (int)j["col0"][i];
                u.Col1[i] = (int)j["col1"][i];
                var c = j["curves"][i];
                if (c != null && c.Type == JTokenType.Array)
                {
                    var keys = new Key[((JArray)c).Count];
                    for (int k = 0; k < keys.Length; k++)
                    {
                        keys[k] = new Key { T = (float)c[k][0], Q = (float)c[k][1], D0 = (float)c[k][2], D1 = (float)c[k][3] };
                    }
                    u.Curves[i] = keys.Length > 0 ? keys : null;
                }
            }
            return u;
        }

        /// <summary>Qual ícone de bala aparece (0x31 pistola, 0x37 shotgun...).</summary>
        public void SetBulletMark(int mark) => activeMark = mark;

        private void Build(JObject data, string dir, RectTransform parent, int[] bulletMarks)
        {
            var frames = new Dictionary<int, Texture2D[]>();
            foreach (var p in (JObject)data["tex"])
            {
                var names = (JArray)p.Value;
                var list = new Texture2D[names.Count];
                for (int i = 0; i < list.Length; i++)
                {
                    list[i] = MaterialFactory.LoadPng(Path.Combine(dir, (string)names[i]));
                }
                frames[int.Parse(p.Key)] = list;
            }
            foreach (var j in (JArray)data["meter"])
            {
                units.Add(Read(j));
            }
            // BulletInfo: o ícone da bala da arma (IDC_BLLT_ICON) vai para dentro do grupo 0x30 do medidor
            int extra = 0x100;
            foreach (var j in (JArray)data["bullet"])
            {
                if (System.Array.IndexOf(bulletMarks, (int)j["id"]) >= 0)
                {
                    var b = Read(j);
                    b.No = extra++;
                    units.Add(b);
                }
            }
            var byNo = new Dictionary<int, Unit>();
            foreach (var u in units)
            {
                byNo[u.No] = u;
                if (u.Id != 0xFF)
                {
                    byId[u.Id] = u;
                }
                u.Frames = frames.TryGetValue(u.TexId, out var f) ? f : null;
            }
            var holder = U(0x30);
            foreach (int mark in bulletMarks)
            {
                var icon = U(mark);
                if (icon != null && holder != null)
                {
                    icon.ParentNo = holder.No;
                    icon.Level = holder.Level + 1;
                }
            }
            foreach (var u in units)
            {
                u.Parent = u.ParentNo != 0xFF && byNo.TryGetValue(u.ParentNo, out var p) && p != u ? p : null;
                levelMax = Mathf.Max(levelMax, u.Level);
            }
            RoomInit();

            // ordem de desenho: pós-ordem a partir da raiz (filhos dos grupos antes deles), e o OT põe o último
            // na frente: desenha-se do fim para o começo
            var order = new List<Unit>();
            var root = byNo.TryGetValue(0, out var r) ? r : null;
            if (root != null)
            {
                Post(root, order);
            }
            for (int i = order.Count - 1; i >= 0; i--)
            {
                var u = order[i];
                if (u.Kind == 1 || u.Frames == null)
                {
                    continue;
                }
                var go = new GameObject("RE4." + u.No, typeof(RectTransform));
                go.transform.SetParent(parent, false);
                var img = go.AddComponent<RawImage>();
                img.raycastTarget = false;
                if (u.Blend == 1 || u.Blend == 2)
                {
                    img.material = Additive();
                }
                var rt = img.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                // IdCalcVertex: 0 centro, 1 canto de cima à esquerda, 2 de cima à direita, 3 de baixo à direita, 4 de baixo à esquerda
                rt.pivot = u.Vtx == 1 ? new Vector2(0f, 1f) : u.Vtx == 2 ? new Vector2(1f, 1f)
                    : u.Vtx == 3 ? new Vector2(1f, 0f) : u.Vtx == 4 ? Vector2.zero : new Vector2(0.5f, 0.5f);
                u.Image = img;
                drawn.Add(u);
            }
            Step(StartLife, 0, false);
            Apply();
        }

        private void Post(Unit u, List<Unit> order)
        {
            if (u.Kind == 1)
            {
                foreach (var c in units)
                {
                    if (c.Parent == u)
                    {
                        Post(c, order);
                    }
                }
            }
            order.Add(u);
        }

        /// <summary>LifeMeter::roomInit para o Leon sem a Ashley.</summary>
        private void RoomInit()
        {
            // os modelos de cor e as peças de teste ficam fora da tela (y -280) na raiz: nunca aparecem
            foreach (var u in units)
            {
                if (u.Parent == null && u.No != 0)
                {
                    u.Visible = false;
                }
            }
            // placas de nome: só a do Leon (pl_type 0)
            for (int id = 0x41; id <= 0x45; id++)
            {
                Hide(id);
            }
            // medidor da Ashley (1, 3) e o "EMPTY" (sem munição nenhuma: a Punisher do mod não acaba)
            Hide(1);
            Hide(3);
            Hide(0x3F);
            int[] templates = { 0x11, 0x10, 0x0F };
            for (int i = 0; i < 3; i++)
            {
                var t = U(templates[i]);
                stateColor0[i] = t != null ? (float[])t.Col0.Clone() : new float[4];
                stateColor1[i] = t != null ? (float[])t.Col1.Clone() : new float[4];
            }
            System.Array.Copy(stateColor0[0], color0, 4);
            System.Array.Copy(stateColor1[0], color1, 4);
        }

        private void Hide(int id)
        {
            var u = U(id);
            if (u != null)
            {
                u.Visible = false;
            }
        }

        /// <summary>A cada quadro: avança o medidor (30 quadros/s do jogo) e atualiza as imagens.</summary>
        public void Update(float currentLife, int ammo, bool showAmmo)
        {
            clock += Time.unscaledDeltaTime;
            int steps = 0;
            while (clock >= Tick && steps < 4)
            {
                clock -= Tick;
                steps++;
                Step(currentLife, ammo, showAmmo);
            }
            if (clock > Tick)
            {
                clock = 0f;
            }
            if (steps > 0)
            {
                Apply();
            }
        }

        private void Step(float currentLife, int ammo, bool showAmmo)
        {
            LifeMeterMove(currentLife);
            BulletInfoMove(ammo, showAmmo);
            for (int lv = 0; lv <= levelMax; lv++)
            {
                foreach (var u in units)
                {
                    if (u.Level == lv)
                    {
                        Move(u);
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // cockpit.cpp
        // ------------------------------------------------------------------

        private void LifeMeterMove(float currentLife)
        {
            // marca da vida máxima: lifeLevel(20, pl_life_max, 1200) = 0 com a vida máxima do começo
            var max = U(0xFE);
            if (max != null)
            {
                max.Rot0 = 0f * -135f / 20f - 45f;
            }
            life = life < 0f ? currentLife : Ease * life + (1f - Ease) * currentLife;

            Unit a = U(7), b = U(8), c = U(9);
            if (a != null && b != null && c != null)
            {
                a.Visible = b.Visible = c.Visible = false;
                float rate = life / 400f;
                if (rate > 4f)
                {
                    a.Visible = b.Visible = c.Visible = true;
                    a.Rot0 = 90f;
                    b.Rot0 = 0f;
                    c.Rot0 = 0f - (rate - 4f) * 45f;
                }
                else if (rate > 2f)
                {
                    a.Visible = b.Visible = true;
                    a.Rot0 = 90f;
                    b.Rot0 = 90f - (rate - 2f) * 45f;
                }
                else if (rate >= 0f)
                {
                    a.Visible = true;
                    a.Rot0 = 180f - rate * 45f;
                }
            }

            // cPlayer::getLifeLevel: acima de 2/3 de 1200 FINE, acima de 1/3 CAUTION, senão DANGER
            int level = currentLife > StartLife * 2f / 3f ? 0 : currentLife > StartLife / 3f ? 1 : 2;
            for (int i = 0; i < 4; i++)
            {
                color0[i] = Ease * color0[i] + (1f - Ease) * stateColor0[level][i];
                color1[i] = Ease * color1[i] + (1f - Ease) * stateColor1[level][i];
            }
            var src = U(level == 0 ? 0x11 : level == 1 ? 0x10 : 0x0F);
            var ring = U(0x12);
            if (ring != null && src != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    ring.Col0[i] = (int)color0[i];
                    ring.Col1[i] = (int)color1[i];
                }
                ring.Col0[3] = ring.Col1[3] = 255f;
                if (ring.Curves[2] != src.Curves[2])
                {
                    ring.Curves[2] = src.Curves[2];
                }
                ring.Loop |= 4;
            }
            var caution = U(0x13);
            var danger = U(0x14);
            if (caution != null)
            {
                caution.Visible = level == 1;
            }
            if (danger != null)
            {
                danger.Visible = level == 2;
            }
        }

        private void BulletInfoMove(int ammo, bool showAmmo)
        {
            ammo = Mathf.Clamp(ammo, 0, 999);
            int[] ids = { 0xB, 0xA, 0x17 };
            for (int i = 0; i < 3; i++)
            {
                var d = U(ids[i]);
                if (d == null)
                {
                    continue;
                }
                d.TexFlags |= 2;
                d.TexNo = ammo % 10;
                ammo /= 10;
                d.Visible = showAmmo && !(i == 2 && d.TexNo == 0);
            }
            foreach (var u in units)
            {
                if (u.No >= 0x100)
                {
                    u.Visible = showAmmo && u.Id == activeMark;
                }
            }
        }

        // ------------------------------------------------------------------
        // id_sys.cpp
        // ------------------------------------------------------------------

        private static float Hermite(Key[] c, float t)
        {
            for (int i = 0; i < c.Length - 1; i++)
            {
                var k0 = c[i];
                var k1 = c[i + 1];
                if (t >= k0.T && t <= k1.T)
                {
                    float dt = k1.T - k0.T;
                    float s = dt > 0f ? (t - k0.T) / dt : 0f;
                    float s2 = s * s, s3 = s2 * s;
                    float h01 = -(s3 + s3) + 3f * s2;
                    float h11 = s3 - s2;
                    float h10 = h11 - s2 + s;
                    return (1f - h01) * k0.Q + h01 * k1.Q + dt * (h10 * k0.D0 + h11 * k1.D1);
                }
            }
            return 0f;
        }

        /// <summary>O passo do relógio de uma curva (para trás com dir, volta ao início com loop).</summary>
        private static void StepTimer(Unit u, int n, int bit)
        {
            float end = u.Curves[n][u.Curves[n].Length - 1].T;
            if ((u.Dir & bit) == 0)
            {
                u.Timer[n]++;
                if (u.Timer[n] >= end)
                {
                    u.Timer[n] = (u.Loop & bit) != 0 ? 0 : (int)end;
                }
            }
            else
            {
                u.Timer[n]--;
                if (u.Timer[n] <= 0)
                {
                    u.Timer[n] = (u.Loop & bit) != 0 ? (int)end : 0;
                }
            }
        }

        private static void Move(Unit u)
        {
            // idSysMove01: escala (0x10 só x, 0x20 só y)
            u.ScaleX = u.ScaleY = 1f;
            if (u.Curves[1] != null)
            {
                float s = Hermite(u.Curves[1], u.Timer[1]);
                StepTimer(u, 1, 0x2);
                if ((u.ScaleType & 0x10) != 0)
                {
                    u.ScaleX = s;
                }
                else if ((u.ScaleType & 0x20) != 0)
                {
                    u.ScaleY = s;
                }
                else
                {
                    u.ScaleX = u.ScaleY = s;
                }
            }
            // idSysMove02: cor (col0 -> col1 pela curva, ou só o alfa), vezes a do pai
            if (u.Curves[2] != null)
            {
                float r = Hermite(u.Curves[2], u.Timer[2]);
                if (u.Col1[0] != 0f || u.Col1[1] != 0f || u.Col1[2] != 0f || u.Col1[3] != 0f)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        u.Col[i] = Mathf.Clamp((1f - r) * u.Col0[i] + r * u.Col1[i], 0f, 255f);
                    }
                }
                else
                {
                    u.Col[0] = u.Col0[0];
                    u.Col[1] = u.Col0[1];
                    u.Col[2] = u.Col0[2];
                    u.Col[3] = r;
                }
                StepTimer(u, 2, 0x4);
            }
            else
            {
                System.Array.Copy(u.Col0, u.Col, 4);
            }
            if (u.Parent != null)
            {
                for (int i = 0; i < 4; i++)
                {
                    u.Col[i] = (byte)(u.Col[i] * u.Parent.Col[i] / 255f);
                }
            }
            // idSysMove03: giro (rot0 + curva no eixo de rot_flag), matriz local; sob um grupo, vezes a dele
            u.Rot = u.Rot0;
            if (u.Curves[3] != null)
            {
                float a = Hermite(u.Curves[3], u.Timer[3]);
                StepTimer(u, 3, 0x8);
                if (u.RotAxis == 2)
                {
                    u.Rot = a;
                }
            }
            float rad = u.Rot * Mathf.Deg2Rad;
            float ca = Mathf.Cos(rad), sa = Mathf.Sin(rad);
            if (u.Parent != null && u.Parent.Kind == 1)
            {
                var p = u.Parent;
                u.A = p.A * ca + p.B * sa;
                u.B = -p.A * sa + p.B * ca;
                u.C = p.C * ca + p.D * sa;
                u.D = -p.C * sa + p.D * ca;
                u.X = p.A * u.Pos.x + p.B * u.Pos.y + p.X;
                u.Y = p.C * u.Pos.x + p.D * u.Pos.y + p.Y;
            }
            else
            {
                u.A = ca;
                u.B = -sa;
                u.C = sa;
                u.D = ca;
                u.X = u.Pos.x;
                u.Y = u.Pos.y;
            }
            // idSysMove04: quadro da textura (avança sozinho, a não ser que tex_flag 0x2 o segure)
            if (u.Frames != null && (u.TexFlags & 0x2) == 0)
            {
                u.TexNo = u.TexPtn;
                u.TexPtn = (u.TexPtn + 1) % u.Frames.Length;
            }
        }

        private static bool Shown(Unit u)
        {
            for (var p = u; p != null; p = p.Parent)
            {
                if (!p.Visible)
                {
                    return false;
                }
            }
            return true;
        }

        private void Apply()
        {
            foreach (var u in drawn)
            {
                var img = u.Image;
                bool on = Shown(u) && u.Col[3] > 0f;
                if (img.enabled != on)
                {
                    img.enabled = on;
                }
                if (!on)
                {
                    continue;
                }
                var tex = u.Frames[Mathf.Clamp(u.TexNo, 0, u.Frames.Length - 1)];
                if (img.texture != tex)
                {
                    img.texture = tex;
                }
                float alpha = u.Col[3] / 255f;
                if ((u.Blend == 1 || u.Blend == 2) && additive == null)
                {
                    alpha *= AdditiveFallbackAlpha;
                }
                img.color = new Color(u.Col[0] / 255f, u.Col[1] / 255f, u.Col[2] / 255f, alpha);
                var rt = img.rectTransform;
                rt.anchoredPosition = new Vector2(u.X, u.Y);
                rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(u.C, u.A) * Mathf.Rad2Deg);
                rt.sizeDelta = new Vector2(Mathf.Abs(u.Size.x * u.ScaleX), Mathf.Abs(u.Size.y * u.ScaleY));
            }
        }

        /// <summary>Material aditivo para a interface, se o jogo tiver um (senão as peças aditivas ficam translúcidas).</summary>
        private static Material Additive()
        {
            if (additiveSearched)
            {
                return additive;
            }
            additiveSearched = true;
            foreach (var name in new[] { "Legacy Shaders/Particles/Additive", "Mobile/Particles/Additive", "Particles/Additive" })
            {
                var shader = Shader.Find(name);
                if (shader != null)
                {
                    additive = new Material(shader) { name = "BowserMod.Re4HudAdditive" };
                    Plugin.Log.LogInfo("RE4 HUD: additive pieces use " + name + ".");
                    return additive;
                }
            }
            Plugin.Log.LogInfo("RE4 HUD: no additive UI shader; glows are drawn translucent.");
            return null;
        }
    }
}
