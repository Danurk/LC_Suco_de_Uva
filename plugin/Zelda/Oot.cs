using UnityEngine;

namespace BowserMod.Zelda
{
    /// <summary>
    /// Espaço e matemática do Ocarina of Time para as portas de atores (z_lib.c / sys_math).
    /// Unidades: 1 unidade do OoT = 0,03 m; o jogo roda a 20 frames/s. O glTF exportado (tools/oot) vira Unity com
    /// x invertido (GlbLoader), então posição OoT (x,y,z) -> Unity (-x,y,z); giro em Y e Z trocam de sinal, em X não.
    /// A sala do Bongo Bongo fica longe de tudo: (-2500, -350, -2500).
    /// </summary>
    internal static class Oot
    {
        public const float Unit = 0.03f;
        public const float Fps = 20f;
        public const float Frame = 1f / Fps;
        public static readonly Vector3 Origin = new Vector3(-2500f, -350f, -2500f);

        public static Vector3 ToWorld(Vector3 o) => Origin + new Vector3(-o.x, o.y, o.z) * Unit;

        public static Vector3 ToOot(Vector3 w)
        {
            var d = (w - Origin) / Unit;
            return new Vector3(-d.x, d.y, d.z);
        }

        public static float Deg(short a) => a / 65536f * 360f;

        /// <summary>Rotação de forma de ator (Matrix_SetTranslateRotateYXZ: Ry * Rx * Rz) em Unity.</summary>
        public static Quaternion ShapeRot(short x, short y, short z) =>
            Quaternion.AngleAxis(-Deg(y), Vector3.up) * Quaternion.AngleAxis(Deg(x), Vector3.right) * Quaternion.AngleAxis(-Deg(z), Vector3.forward);

        public static float SinS(int a) => Mathf.Sin((short)a * (Mathf.PI / 32768f));
        public static float CosS(int a) => Mathf.Cos((short)a * (Mathf.PI / 32768f));

        /// <summary>Math_Vec3f_Yaw: ângulo (binário) de from para to no plano XZ.</summary>
        public static short Yaw(Vector3 from, Vector3 to) => (short)Mathf.RoundToInt(Mathf.Atan2(to.x - from.x, to.z - from.z) * (32768f / Mathf.PI));

        public static float DistXZ(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public static float RandCentered(float range) => (Random.value - 0.5f) * range;

        // ------------------------------------------------------------------
        // z_lib.c
        // ------------------------------------------------------------------

        public static bool StepToF(ref float v, float target, float step)
        {
            if (step != 0f)
            {
                if (target < v)
                {
                    step = -step;
                }
                v += step;
                if ((v - target) * step >= 0f)
                {
                    v = target;
                    return true;
                }
            }
            else if (target == v)
            {
                return true;
            }
            return false;
        }

        /// <summary>Devolve a distância que falta (fabsf(target - v)).</summary>
        public static float SmoothStepToF(ref float v, float target, float fraction, float step, float minStep)
        {
            if (v != target)
            {
                float stepSize = (target - v) * fraction;
                if (stepSize >= minStep || stepSize <= -minStep)
                {
                    stepSize = Mathf.Clamp(stepSize, -step, step);
                    v += stepSize;
                }
                else if (stepSize > 0f)
                {
                    v += minStep;
                    if (v > target)
                    {
                        v = target;
                    }
                }
                else
                {
                    v -= minStep;
                    if (v < target)
                    {
                        v = target;
                    }
                }
            }
            return Mathf.Abs(target - v);
        }

        public static void ApproachF(ref float v, float target, float fraction, float maxStep)
        {
            if (v != target)
            {
                float s = Mathf.Clamp((target - v) * fraction, -maxStep, maxStep);
                v += s;
            }
        }

        public static bool ScaledStepToS(ref short v, int target, int step)
        {
            if (step != 0)
            {
                if ((short)(v - target) > 0)
                {
                    step = -step;
                }
                v = (short)(v + step);
                if ((short)(v - target) * step >= 0)
                {
                    v = (short)target;
                    return true;
                }
            }
            else if ((short)target == v)
            {
                return true;
            }
            return false;
        }

        public static bool StepToS(ref short v, int target, int step)
        {
            if (step != 0)
            {
                if (target < v)
                {
                    step = -step;
                }
                v = (short)(v + step);
                if ((v - target) * step >= 0)
                {
                    v = (short)target;
                    return true;
                }
            }
            else if (target == v)
            {
                return true;
            }
            return false;
        }

        /// <summary>Math_SmoothStepToS: devolve a diferença de ANTES do passo (0 = já estava no alvo).</summary>
        public static short SmoothStepToS(ref short v, int target, int scale, int step, int minStep)
        {
            short diff = (short)(target - v);
            if (v != (short)target)
            {
                int stepSize = diff / scale;
                if (stepSize > minStep || stepSize < -minStep)
                {
                    stepSize = Mathf.Clamp(stepSize, -step, step);
                }
                else if (diff >= 0)
                {
                    stepSize += minStep;
                    if (stepSize > diff)
                    {
                        stepSize = diff;
                    }
                }
                else
                {
                    stepSize -= minStep;
                    if (stepSize < diff)
                    {
                        stepSize = diff;
                    }
                }
                v = (short)(v + stepSize);
            }
            return diff;
        }

        public static void ApproachS(ref short v, int target, int scale, int maxStep)
        {
            int diff = (short)(target - v) / scale;
            diff = Mathf.Clamp(diff, -maxStep, maxStep);
            v = (short)(v + diff);
        }
    }

    /// <summary>
    /// SkelAnime do OoT (só o que os atores portados usam): quadro atual, velocidade, fim, loop ou uma vez.
    /// Update devolve true como SkelAnime_Once (um passo depois de chegar no último quadro). O visual usa o nome e o
    /// quadro (Animation legado com velocidade 0 e tempo = quadro / 20); a troca de animação faz cross-fade.
    /// </summary>
    internal sealed class OotSkel
    {
        public string Anim;
        public float Frame;
        public float PlaySpeed = 1f;
        public float EndFrame;
        public bool Loop;
        public float Morph;
        public int Serial;

        private readonly System.Func<string, float> lastFrameOf;

        public OotSkel(System.Func<string, float> lastFrameOf)
        {
            this.lastFrameOf = lastFrameOf;
        }

        public float LastFrame(string anim) => lastFrameOf(anim);

        public void Change(string anim, float playSpeed, float start, float end, bool loop, float morph)
        {
            Anim = anim;
            PlaySpeed = playSpeed;
            Frame = start;
            EndFrame = end < 0f ? lastFrameOf(anim) : end;
            Loop = loop;
            Morph = Mathf.Abs(morph);
            Serial++;
        }

        public void MorphToLoop(string anim, float morph) => Change(anim, 1f, 0f, -1f, true, morph);
        public void MorphToPlayOnce(string anim, float morph) => Change(anim, 1f, 0f, -1f, false, morph);
        public void PlayOnce(string anim) => Change(anim, 1f, 0f, -1f, false, 0f);

        /// <summary>SkelAnime_Update.</summary>
        public bool Update()
        {
            if (Anim == null)
            {
                return false;
            }
            if (Loop)
            {
                float len = EndFrame + 1f;
                Frame += PlaySpeed;
                if (Frame < 0f)
                {
                    Frame += len;
                }
                else if (Frame >= len)
                {
                    Frame -= len;
                }
                return false;
            }
            if (Frame == EndFrame)
            {
                return true;
            }
            Frame += PlaySpeed;
            if ((Frame - EndFrame) * PlaySpeed > 0f)
            {
                Frame = EndFrame;
            }
            else if (Frame < 0f)
            {
                Frame += EndFrame + 1f;
            }
            return false;
        }

        /// <summary>Animation_OnFrame: o quadro f foi cruzado neste passo.</summary>
        public bool OnFrame(float f)
        {
            float speed = PlaySpeed;
            float len = EndFrame + 1f;
            float prev = Frame - speed;
            if (prev < 0f)
            {
                prev += len;
            }
            else if (prev >= len)
            {
                prev -= len;
            }
            if (f == 0f && speed > 0f)
            {
                f = len;
            }
            float cur = prev + speed - f;
            float next = cur - speed;
            return cur * speed >= 0f && next * speed < 0f && speed != 0f;
        }
    }
}
