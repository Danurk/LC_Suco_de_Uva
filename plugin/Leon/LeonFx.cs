using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.Leon
{
    /// <summary>
    /// Efeitos do Leon: o laser vermelho da mira (com o ponto no alvo, como no RE4), o rastro e o clarão do
    /// tiro e os sons originais do RE4 (export/audio/re4_*.wav, extraídos com Leon/tools/xact.py).
    /// </summary>
    internal static class LeonFx
    {
        private static Material laserMaterial;
        private static Material flashMaterial;

        public static LineRenderer CreateLaser(Transform parent)
        {
            var go = new GameObject("BowserMod.LeonLaser");
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.widthMultiplier = 0.007f;
            line.material = LaserMaterial();
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.enabled = false;
            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(dot.GetComponent<Collider>());
            dot.name = "dot";
            dot.transform.SetParent(go.transform, false);
            dot.transform.localScale = Vector3.one * 0.035f;
            dot.GetComponent<Renderer>().sharedMaterial = LaserMaterial();
            dot.SetActive(false);
            return line;
        }

        private static Material LaserMaterial()
        {
            return laserMaterial ?? (laserMaterial = MaterialFactory.CreateUnlitTransparent("BowserMod.LeonLaser", null, new Color(1f, 0.05f, 0.03f, 0.9f), additive: true));
        }

        /// <summary>Liga o laser de a até b (a == b desliga).</summary>
        public static void SetLaser(LineRenderer line, Vector3 a, Vector3 b)
        {
            if (line == null)
            {
                return;
            }
            bool on = (a - b).sqrMagnitude > 0.0001f;
            line.enabled = on;
            var dot = line.transform.Find("dot");
            if (dot != null)
            {
                dot.gameObject.SetActive(on);
                dot.position = b;
            }
            if (on)
            {
                line.SetPosition(0, a);
                line.SetPosition(1, b);
            }
        }

        /// <summary>
        /// Tiro (todos os clientes): o som do RE4 da arma, clarão na boca do cano e um rastro rápido por
        /// projétil (a Shotgun manda os 13 bagos). A Shotgun ainda bombeia: o cartucho sai no quadro 20 do
        /// movimento dela (cObjShotgun::moveFire, SndCall 2,2).
        /// </summary>
        public static void Shot(LeonWeapon weapon, Vector3 muzzle, Vector3[] points)
        {
            bool shotgun = weapon == LeonWeapon.Shotgun;
            ModAudio.PlayAt(shotgun ? "re4_shotgun_shot" : "re4_punisher_shot", muzzle, 1f, 3f, shotgun ? 80f : 60f);
            if (shotgun)
            {
                ModAudio.PlayAt("re4_shotgun_pump", muzzle, 0.8f, 2f, 20f, 20f / 30f);
            }
            var go = new GameObject("BowserMod.LeonShot");
            var mat = flashMaterial ?? (flashMaterial = MaterialFactory.CreateUnlitTransparent("BowserMod.LeonFlash", null, new Color(1f, 0.85f, 0.4f, 0.8f), additive: true));
            foreach (var point in points)
            {
                var t = new GameObject("trail");
                t.transform.SetParent(go.transform, false);
                var line = t.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.SetPosition(0, muzzle);
                line.SetPosition(1, point);
                line.widthMultiplier = shotgun ? 0.006f : 0.012f;
                line.material = mat;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(flash.GetComponent<Collider>());
            flash.transform.SetParent(go.transform, false);
            flash.transform.position = muzzle;
            flash.transform.localScale = Vector3.one * (shotgun ? 0.22f : 0.12f);
            flash.GetComponent<Renderer>().sharedMaterial = mat;
            Object.Destroy(go, shotgun ? 0.07f : 0.05f);
        }

        /// <summary>Recarga: o som do RE4 da arma (a Shotgun bombeia no quadro 66 da recarga).</summary>
        public static void PlayReload(LeonWeapon weapon, Vector3 at)
        {
            if (weapon == LeonWeapon.Shotgun)
            {
                ModAudio.PlayAt("re4_shotgun_reload", at + Vector3.up, 0.8f, 2f, 18f);
                ModAudio.PlayAt("re4_shotgun_pump", at + Vector3.up, 0.8f, 2f, 18f, 66f / 30f);
            }
            else
            {
                ModAudio.PlayAt("re4_punisher_reload", at + Vector3.up, 0.8f, 2f, 15f);
            }
        }

        /// <summary>
        /// Sacar (pl_handgun / pl_shotgun: SndCall 1,0x28 no quadro 2); a Shotgun ainda bombeia ao terminar
        /// (quadro 10, SndCall 2,9).
        /// </summary>
        public static void PlayDraw(LeonWeapon weapon, Vector3 at)
        {
            ModAudio.PlayAt("re4_draw", at + Vector3.up, 0.7f, 2f, 12f, 2f / 30f);
            if (weapon == LeonWeapon.Shotgun)
            {
                ModAudio.PlayAt("re4_shotgun_ready", at + Vector3.up, 0.8f, 2f, 15f, 10f / 30f);
            }
        }

        /// <summary>Gatilho sem munição (SndCall 2,3 da Shotgun / 2,0x17 da Punisher).</summary>
        public static void PlayEmpty(LeonWeapon weapon, Vector3 at)
        {
            ModAudio.PlayAt(weapon == LeonWeapon.Shotgun ? "re4_shotgun_empty" : "re4_punisher_empty", at + Vector3.up * 1.2f, 0.7f, 2f, 10f);
        }
    }
}
