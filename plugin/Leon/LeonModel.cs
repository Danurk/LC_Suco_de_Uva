using System.Collections.Generic;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Leon
{
    /// <summary>As armas do Leon (número na rede).</summary>
    internal enum LeonWeapon : byte
    {
        Punisher,
        Shotgun,
    }

    /// <summary>
    /// O Leon desenhado (leon.glb: as peças do jogo com skin no esqueleto do corpo e as animações FCV do
    /// RE4 calculadas pelo código do jogo). Toca as animações por nome ("walk", "gun_aim"...), mistura as
    /// três da mira pela inclinação (como o mot3 do jogo) e troca as peças (mãos normais ou segurando a
    /// arma, faca, Punisher). O movimento da raiz das animações é descartado: quem anda é o jogador (as
    /// velocidades do LeonPlayer foram medidas desse mesmo movimento, para os pés não escorregarem).
    /// </summary>
    internal class LeonModel : MonoBehaviour
    {
        private const string ClipPrefix = "motion_";

        private static readonly string[] HandsNormal = { "right_hand", "left_hand" };
        private static readonly string[] HandsGun = { "right_hand_gun", "left_hand_gun" };
        private static readonly string[] HandsShotgun = { "right_hand_shotgun", "left_hand_shotgun" };

        private Animation anim;
        private Transform motionRoot;
        private readonly Dictionary<string, GameObject> pieces = new Dictionary<string, GameObject>();
        private string[] blend;

        /// <summary>A mão direita (parte 0xA do RE4), onde fica a arma e o item segurado.</summary>
        public Transform RightHand { get; private set; }

        /// <summary>A cabeça (parte 4), para a câmera e a mira.</summary>
        public Transform Head { get; private set; }

        public string Current { get; private set; }

        /// <summary>A arma equipada (decide as peças da mão e de onde sai o tiro).</summary>
        public LeonWeapon Weapon = LeonWeapon.Punisher;

        /// <summary>Nomes das animações na ordem do arquivo (o índice vai pela rede).</summary>
        public static readonly List<string> ClipNames = new List<string>();

        public static LeonModel Spawn(Vector3 position, float yaw, string name)
        {
            var glb = ModAssets.Leon;
            if (glb == null)
            {
                return null;
            }
            var go = glb.Spawn(position, Quaternion.Euler(0f, yaw, 0f), 1f);
            go.name = name;
            var model = go.AddComponent<LeonModel>();
            model.Init(glb);
            return model;
        }

        private void Init(GlbModel glb)
        {
            anim = GetComponent<Animation>();
            if (ClipNames.Count == 0)
            {
                foreach (var clip in glb.Clips)
                {
                    ClipNames.Add(clip.name.StartsWith(ClipPrefix) ? clip.name.Substring(ClipPrefix.Length) : clip.name);
                }
            }
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "root":
                        motionRoot = t;
                        break;
                    case "part_010":
                        RightHand = t;
                        break;
                    case "part_004":
                        Head = t;
                        break;
                }
                if (t.GetComponent<SkinnedMeshRenderer>() != null)
                {
                    pieces[t.name] = t.gameObject;
                }
            }
            if (anim != null)
            {
                anim.cullingType = AnimationCullingType.AlwaysAnimate;
            }
            FindMuzzles();
            SetLoadout(gun: false, knife: false);
            Play("idle", 0f);
        }

        /// <summary>A boca do cano da arma equipada no mundo (sem a arma medida, o pulso).</summary>
        public Vector3 Muzzle => RightHand == null ? transform.position + Vector3.up * 1.4f
            : muzzles.TryGetValue(Weapon, out var local) ? RightHand.TransformPoint(local) : RightHand.position;

        private readonly Dictionary<LeonWeapon, Vector3> muzzles = new Dictionary<LeonWeapon, Vector3>();

        private static string Piece(LeonWeapon w) => w == LeonWeapon.Shotgun ? "shotgun" : "punisher";

        private void FindMuzzles()
        {
            FindMuzzle(LeonWeapon.Punisher);
            FindMuzzle(LeonWeapon.Shotgun);
        }

        /// <summary>
        /// A arma é rígida na mão (parte 0xA): leva os vértices para o espaço da mão pelo bindpose, o
        /// cano é a ponta mais longe do pulso e a boca é o meio dos vértices nessa ponta.
        /// </summary>
        private void FindMuzzle(LeonWeapon weapon)
        {
            if (RightHand == null || !pieces.TryGetValue(Piece(weapon), out var go))
            {
                return;
            }
            var smr = go.GetComponent<SkinnedMeshRenderer>();
            var mesh = smr.sharedMesh;
            if (mesh == null || !mesh.isReadable)
            {
                return;
            }
            int bone = System.Array.IndexOf(smr.bones, RightHand);
            var binds = mesh.bindposes;
            if (bone < 0 || bone >= binds.Length)
            {
                return;
            }
            var verts = mesh.vertices;
            var local = new Vector3[verts.Length];
            Vector3 far = Vector3.zero;
            for (int i = 0; i < verts.Length; i++)
            {
                local[i] = binds[bone].MultiplyPoint3x4(verts[i]);
                if (local[i].sqrMagnitude > far.sqrMagnitude)
                {
                    far = local[i];
                }
            }
            if (far == Vector3.zero)
            {
                return;
            }
            var axis = far.normalized;
            float tip = Vector3.Dot(far, axis);
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (var v in local)
            {
                if (Vector3.Dot(v, axis) > tip - 0.015f)
                {
                    sum += v;
                    n++;
                }
            }
            var muzzle = sum / n;
            muzzles[weapon] = muzzle;
            Plugin.Log.LogInfo($"Leon: {weapon} muzzle at {muzzle.x:F3}, {muzzle.y:F3}, {muzzle.z:F3} from the right hand ({n} tip vertices).");
        }

        public bool Has(string clip) => anim != null && anim[ClipPrefix + clip] != null;

        public float Length(string clip) => Has(clip) ? anim[ClipPrefix + clip].length : 0f;

        /// <summary>
        /// Mãos de sempre ou segurando a arma equipada (cObjRuger::setMotion: mão da arma e setLeftHand(4);
        /// cObjShotgun::setMotion: a mão dela e setLeftHand(2)); faca na mão esquerda.
        /// </summary>
        public void SetLoadout(bool gun, bool knife)
        {
            bool pistol = gun && Weapon == LeonWeapon.Punisher;
            bool shotgun = gun && Weapon == LeonWeapon.Shotgun;
            foreach (var n in HandsNormal)
            {
                Show(n, !gun);
            }
            foreach (var n in HandsGun)
            {
                Show(n, pistol);
            }
            foreach (var n in HandsShotgun)
            {
                Show(n, shotgun);
            }
            Show("punisher", pistol);
            Show("shotgun", shotgun);
            Show("knife", knife && !gun);
        }

        private void Show(string piece, bool on)
        {
            if (pieces.TryGetValue(piece, out var go) && go.activeSelf != on)
            {
                go.SetActive(on);
            }
        }

        /// <summary>Toca uma animação (com transição); a mesma de novo só muda velocidade/laço.</summary>
        public void Play(string clip, float fade = 0.15f, bool loop = true, float speed = 1f, float startTime = 0f)
        {
            if (!Has(clip))
            {
                return;
            }
            blend = null;
            var state = anim[ClipPrefix + clip];
            state.wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever;
            state.speed = speed;
            if (Current != clip)
            {
                Current = clip;
                if (fade > 0f)
                {
                    anim.CrossFade(state.name, fade);
                }
                else
                {
                    anim.Play(state.name);
                }
                state.time = startTime;
            }
        }

        /// <summary>
        /// As três animações da mira (reto, para cima, para baixo) ao mesmo tempo, com pesos pela inclinação
        /// (−1 = toda para baixo, +1 = toda para cima), como o mot3.set do pl_handgun.cpp.
        /// </summary>
        public void PlayAim(string level, string up, string down, float pitch, bool loop, float fade = 0.12f, bool restart = false)
        {
            if (!Has(level) || !Has(up) || !Has(down))
            {
                return;
            }
            var lv = anim[ClipPrefix + level];
            var u = anim[ClipPrefix + up];
            var d = anim[ClipPrefix + down];
            bool start = restart || blend == null || blend[0] != level;
            foreach (var s in new[] { lv, u, d })
            {
                s.wrapMode = loop ? WrapMode.Loop : WrapMode.ClampForever;
                s.speed = 1f;
            }
            if (start)
            {
                anim.CrossFade(lv.name, fade);
                lv.time = 0f;
                blend = new[] { level, up, down };
                Current = level;
            }
            float wUp = Mathf.Clamp01(pitch);
            float wDown = Mathf.Clamp01(-pitch);
            anim.Blend(u.name, wUp, start ? fade : 0.05f);
            anim.Blend(d.name, wDown, start ? fade : 0.05f);
            anim.Blend(lv.name, 1f - wUp - wDown, start ? fade : 0.05f);
            u.time = d.time = lv.time;
        }

        /// <summary>Tempo da animação atual (segundos; com laço, dentro da volta).</summary>
        public float Time
        {
            get
            {
                if (Current == null || !Has(Current))
                {
                    return 0f;
                }
                var s = anim[ClipPrefix + Current];
                return s.wrapMode == WrapMode.Loop && s.length > 0f ? Mathf.Repeat(s.time, s.length) : s.time;
            }
            set
            {
                if (Current != null && Has(Current))
                {
                    anim[ClipPrefix + Current].time = value;
                }
            }
        }

        /// <summary>A animação atual chegou ao fim (as que não têm laço).</summary>
        public bool Finished => Current == null || !Has(Current) || anim[ClipPrefix + Current].time >= anim[ClipPrefix + Current].length;

        private void LateUpdate() => ResetRoot();

        /// <summary>
        /// O deslocamento da raiz fica com o jogador. Quem lê ossos no LateUpdate (a mão que segura o item) chama
        /// antes: a ordem entre os LateUpdate não é garantida e, sem isso, o item andava à frente durante o passo e
        /// voltava de uma vez no fim do ciclo.
        /// </summary>
        public void ResetRoot()
        {
            if (motionRoot != null)
            {
                motionRoot.localPosition = Vector3.zero;
                motionRoot.localRotation = Quaternion.identity;
            }
        }
    }
}
