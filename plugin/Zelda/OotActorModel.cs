using System.Collections.Generic;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Zelda
{
    /// <summary>
    /// Um esqueleto do OoT exportado por tools/oot/export_oot_skel.py (nós limbNN, 0 = raiz; o jogo conta os
    /// membros a partir de 1 nos callbacks de desenho) tocado no quadro que a lógica manda: Animation legado com
    /// velocidade 0, tempo = quadro / 20, troca com cross-fade (o "morph" do SkelAnime). Depois da animação, ajustes
    /// por membro em ângulos do OoT (os Override*Draw do ator), cor de filtro (Actor_SetColorFilter) e visibilidade.
    /// </summary>
    internal sealed class OotActorModel
    {
        public readonly GameObject Root;
        public readonly Transform[] Limbs;
        private readonly Animation anim;
        private readonly Renderer[] renderers;
        private readonly List<(Material mat, Color baseColor)> mats = new List<(Material, Color)>();
        private readonly Dictionary<string, float> lastFrames = new Dictionary<string, float>();
        private int serial = -1;
        private string current;
        private bool visible = true;
        private Color tint;
        private float tintAmount = -1f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        public OotActorModel(GlbModel model, Transform parent)
        {
            Root = model.Spawn(Vector3.zero, Quaternion.identity, 1f, parent);
            anim = Root.GetComponent<Animation>();
            var list = new List<Transform>();
            for (int i = 0; ; i++)
            {
                var t = FindDeep(Root.transform, $"limb{i:00}");
                if (t == null)
                {
                    break;
                }
                list.Add(t);
            }
            Limbs = list.ToArray();
            renderers = Root.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                foreach (var m in r.materials)
                {
                    var c = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.HasProperty(ColorId) ? m.GetColor(ColorId) : Color.white;
                    mats.Add((m, c));
                }
            }
            if (anim != null)
            {
                foreach (AnimationState s in anim)
                {
                    s.speed = 0f;
                    s.wrapMode = WrapMode.ClampForever;
                    lastFrames[s.name] = Mathf.Round(s.length * Oot.Fps);
                }
            }
        }

        public float LastFrame(string clip) => clip != null && lastFrames.TryGetValue(clip, out var f) ? f : 0f;

        /// <summary>Limb pelo índice do OoT (1 = raiz, como em OverrideLimbDraw/Collider_UpdateSpheres).</summary>
        public Transform Limb(int ootIndex) => ootIndex >= 1 && ootIndex <= Limbs.Length ? Limbs[ootIndex - 1] : Root.transform;

        /// <summary>shape.yOffset do OoT (unidades do modelo): o desenho sobe yOffset * scale.y no mundo, sem girar.</summary>
        public float ShapeYOffset;

        /// <summary>scale.y do ator quando scaleRel = 1 (o GLB já sai nessa escala).</summary>
        public float BaseScale = 0.02f;

        public void Pose(Vector3 ootPos, short rx, short ry, short rz, Vector3 scaleRel)
        {
            ootPos.y += ShapeYOffset * BaseScale * scaleRel.y;
            Root.transform.SetPositionAndRotation(Oot.ToWorld(ootPos), Oot.ShapeRot(rx, ry, rz));
            Root.transform.localScale = scaleRel;
        }

        /// <summary>Animação no quadro dado; um serial novo = Animation_Change/Morph (cross-fade de morph quadros).</summary>
        public void Play(string clip, float frame, int newSerial, float morphFrames)
        {
            if (anim == null || clip == null || anim[clip] == null)
            {
                return;
            }
            if (newSerial != serial || clip != current)
            {
                serial = newSerial;
                current = clip;
                if (morphFrames > 0.5f)
                {
                    anim.CrossFade(clip, morphFrames / Oot.Fps);
                }
                else
                {
                    anim.Play(clip);
                }
            }
            var st = anim[clip];
            st.speed = 0f;
            st.time = Mathf.Clamp(frame, 0f, LastFrame(clip)) / Oot.Fps;
        }

        /// <summary>Soma ângulos (binários, eixos do OoT) à rotação local do membro, na ordem do jogo (Rz * Ry * Rx).</summary>
        public void AddLimbRot(int ootIndex, int dx, int dy, int dz)
        {
            var t = Limb(ootIndex);
            // Unity (x espelhado): R = Rz(-z) * Ry(-y) * Rx(x)
            var m = Matrix4x4.Rotate(t.localRotation);
            float sb = Mathf.Clamp(-m.m20, -1f, 1f);
            float b = Mathf.Asin(sb);
            float a, c;
            if (Mathf.Abs(sb) < 0.9999f)
            {
                a = Mathf.Atan2(m.m21, m.m22);
                c = Mathf.Atan2(m.m10, m.m00);
            }
            else
            {
                a = Mathf.Atan2(-m.m12, m.m11);
                c = 0f;
            }
            const float k = Mathf.Rad2Deg * Mathf.PI / 32768f;
            a = a * Mathf.Rad2Deg + dx * k;
            b = b * Mathf.Rad2Deg - dy * k;
            c = c * Mathf.Rad2Deg - dz * k;
            t.localRotation = Quaternion.AngleAxis(c, Vector3.forward) * Quaternion.AngleAxis(b, Vector3.up) * Quaternion.AngleAxis(a, Vector3.right);
        }

        /// <summary>Soma um deslocamento (unidades do modelo do OoT, já na escala do ator) à posição local do membro.</summary>
        public void AddLimbPos(int ootIndex, Vector3 ootDelta, float metersPerUnit)
        {
            var t = Limb(ootIndex);
            t.localPosition += new Vector3(-ootDelta.x, ootDelta.y, ootDelta.z) * metersPerUnit;
        }

        public void SetVisible(bool on)
        {
            if (on == visible)
            {
                return;
            }
            visible = on;
            foreach (var r in renderers)
            {
                if (r != null)
                {
                    r.enabled = on;
                }
            }
        }

        /// <summary>Mistura a cor base de todos os materiais com uma cor (0 = original). Só muda quando muda.</summary>
        public void SetTint(Color color, float amount)
        {
            amount = Mathf.Clamp01(amount);
            if (Mathf.Abs(amount - tintAmount) < 0.004f && color == tint)
            {
                return;
            }
            tint = color;
            tintAmount = amount;
            foreach (var (m, c) in mats)
            {
                if (m == null)
                {
                    continue;
                }
                var v = Color.Lerp(c, new Color(color.r, color.g, color.b, c.a), amount);
                if (m.HasProperty(BaseColorId))
                {
                    m.SetColor(BaseColorId, v);
                }
                else if (m.HasProperty(ColorId))
                {
                    m.SetColor(ColorId, v);
                }
            }
        }

        public void Destroy()
        {
            if (Root != null)
            {
                Object.Destroy(Root);
            }
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name)
            {
                return t;
            }
            for (int i = 0; i < t.childCount; i++)
            {
                var r = FindDeep(t.GetChild(i), name);
                if (r != null)
                {
                    return r;
                }
            }
            return null;
        }
    }
}
