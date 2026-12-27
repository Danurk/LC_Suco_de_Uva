using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;
using BowserMod.World;
using UnityEngine.InputSystem;

namespace BowserMod.Company
{
    /// <summary>
    /// A coluna de gravidade da Gravity Lab afeta quem entra: o jogador flutua (sobe devagar e fica pairando; segurar
    /// Pular sobe, segurar Agachar desce) e sai do campo andando para fora, caindo da altura em que estiver. O lado ruim:
    /// depois de alguns segundos lá dentro vem o enjoo do campo (tontura e dano aos poucos). Cada cliente cuida só do
    /// próprio jogador (a posição vai pela rede como sempre); roda antes de PlayerControllerB.Update (Patches).
    /// </summary>
    internal static class GravityField
    {
        private class Field
        {
            public Transform Root;
            public float Radius, Top;
        }

        private static readonly List<Field> fields = new List<Field>();
        private const float FloatHeight = 2.6f, RiseSpeed = 1.6f, MaxVertical = 3.2f;
        private const float SickAfter = 8f, SickEvery = 2.5f;
        private const int SickDamage = 6;

        private static float targetHeight = -1f, timeInside, nextSick;
        private static bool wasInside, warned;
        private static InputAction jump, crouch;

        /// <summary>Uma coluna (centro = origem de <paramref name="root"/>, piso em y = 0 local).</summary>
        public static void Register(Transform root, float radius, float top)
        {
            fields.RemoveAll(f => f.Root == null);
            fields.Add(new Field { Root = root, Radius = radius, Top = top });
        }

        public static void Apply(PlayerControllerB p)
        {
            if (p != PlayerWarp.Local)
            {
                return;
            }
            if (fields.Count == 0 || p.isPlayerDead || !p.isPlayerControlled || p.inSpecialInteractAnimation)
            {
                Leave(p);
                return;
            }
            Field inside = null;
            Vector3 local = Vector3.zero;
            for (int i = fields.Count - 1; i >= 0; i--)
            {
                var f = fields[i];
                if (f.Root == null)
                {
                    fields.RemoveAt(i);
                    continue;
                }
                local = f.Root.InverseTransformPoint(p.transform.position);
                if (new Vector2(local.x, local.z).magnitude < f.Radius - 0.25f && local.y > -0.5f && local.y < f.Top)
                {
                    inside = f;
                    break;
                }
            }
            if (inside == null)
            {
                Leave(p);
                return;
            }

            if (!wasInside)
            {
                wasInside = true;
                targetHeight = Mathf.Max(local.y, 0f) + FloatHeight;
                timeInside = 0f;
                nextSick = SickAfter;
            }
            // Pular / Agachar seguram para subir / descer (as teclas que o jogador configurou)
            if (jump == null || crouch == null)
            {
                var actions = IngamePlayerSettings.Instance != null ? IngamePlayerSettings.Instance.playerInput.actions : null;
                jump = actions?.FindAction("Jump");
                crouch = actions?.FindAction("Crouch");
            }
            float dt = Time.deltaTime;
            if (jump != null && jump.IsPressed() && !p.isTypingChat)
            {
                targetHeight += RiseSpeed * dt;
            }
            if (crouch != null && crouch.IsPressed() && !p.isTypingChat)
            {
                targetHeight -= RiseSpeed * dt;
            }
            targetHeight = Mathf.Clamp(targetHeight, 0.4f, inside.Top - 2.2f);
            float bob = Mathf.Sin(Time.time * 1.3f) * 0.25f;
            float vy = Mathf.Clamp((targetHeight + bob - local.y) * 1.4f, -MaxVertical, MaxVertical);
            // a velocidade vertical do jogo é fallValue; queda acumulada zerada (sem dano de queda aqui dentro)
            p.fallValue = vy;
            p.fallValueUncapped = Mathf.Min(vy, 0f) - 1f;
            p.takingFallDamage = false;

            timeInside += dt;
            p.drunkness = Mathf.Max(p.drunkness, Mathf.Clamp01((timeInside - SickAfter * 0.5f) / 20f) * 0.35f);
            if (timeInside > nextSick)
            {
                nextSick = timeInside + SickEvery;
                if (!warned)
                {
                    warned = true;
                    World.Hints.Tip("Field sickness", "Your body can't stay in the field for long. Walk out of the column.", isWarning: true);
                }
                p.DamagePlayer(SickDamage, hasDamageSFX: true, callRPC: true, CauseOfDeath.Gravity);
            }
        }

        private static void Leave(PlayerControllerB p)
        {
            if (!wasInside)
            {
                return;
            }
            wasInside = false;
            targetHeight = -1f;
            // começa a cair parado (do jeito normal do jogo a partir daqui)
            if (p != null)
            {
                p.fallValue = Mathf.Min(p.fallValue, 0f);
                p.fallValueUncapped = p.fallValue;
            }
        }
    }
}
