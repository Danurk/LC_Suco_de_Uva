using System;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// The ghost girl and the artefact. Only the copy of the player she haunts runs her, so everything is decided there: she shows herself or
    /// runs at them with an artefact in a hand close by, it opens (every copy sees that), she stops where she is and is gone, and she
    /// does not come back for a while.
    /// </summary>
    [HarmonyPatch(typeof(DressGirlAI))]
    internal static class ArtefactGirl
    {
        private const float HoldSeconds = 0.55f, SeenSeconds = 0.35f;
        private static readonly Action<DressGirlAI> StopChasing = AccessTools.MethodDelegate<Action<DressGirlAI>>(AccessTools.Method(typeof(DressGirlAI), "StopChasing"));
        private static readonly Action<DressGirlAI> Vanish = AccessTools.MethodDelegate<Action<DressGirlAI>>(AccessTools.Method(typeof(DressGirlAI), "DisappearDuringHaunt"));
        private static readonly AccessTools.FieldRef<DressGirlAI, int> TimesSeen = AccessTools.FieldRefAccess<DressGirlAI, int>("timesSeenByPlayer");
        private static readonly AccessTools.FieldRef<DressGirlAI, int> TimesStared = AccessTools.FieldRefAccess<DressGirlAI, int>("timesStared");
        private static DressGirlAI held;
        private static float goneAt, seen;

        [HarmonyPostfix]
        [HarmonyPatch(nameof(DressGirlAI.Update))]
        private static void AfterUpdate(DressGirlAI __instance)
        {
            var girl = __instance;
            if (!girl.hauntingLocalPlayer || !girl.IsOwner || girl.isEnemyDead || girl.hauntingPlayer == null || girl.hauntingPlayer.isPlayerDead)
            {
                return;
            }
            if (held == girl)
            {
                girl.agent.speed = 0f;
                if (Time.time >= goneAt)
                {
                    Gone(girl);
                }
                return;
            }
            bool runs = girl.currentBehaviourStateIndex == 1;
            if (!runs && (!girl.staringInHaunt || girl.disappearingFromStare))
            {
                seen = 0f;
                return;
            }
            var me = girl.hauntingPlayer;
            float far = Vector3.Distance(me.transform.position, girl.transform.position), reach = ModConfig.ArtefactGirlRange.Value;
            // she is seen first: then it answers
            seen += far < reach || me.HasLineOfSightToPosition(girl.transform.position + Vector3.up * 0.4f, 60f, 100, 5f) ? Time.deltaTime : 0f;
            if (runs ? far > reach : seen < SeenSeconds)
            {
                return;
            }
            var artefact = ArtefactItem.Guarding(me);
            if (artefact == null)
            {
                return;
            }
            held = girl;
            goneAt = Time.time + HoldSeconds;
            artefact.TellBanish();
        }

        private static void Gone(DressGirlAI girl)
        {
            held = null;
            seen = 0f;
            var at = girl.transform.position;
            if (girl.currentBehaviourStateIndex == 1)
            {
                StopChasing(girl);
            }
            else
            {
                girl.creatureVoice.Stop();
                Vanish(girl);
            }
            // she looks for the next place when this has counted up to her interval, and starts over with this player
            girl.timer = -Mathf.Max(0f, ModConfig.ArtefactGirlAway.Value);
            TimesSeen(girl) = 0;
            TimesStared(girl) = 0;
            GirlAsh.Leave(at);
            Plugin.Log.LogInfo($"Artefact: the girl is gone from {at} for {ModConfig.ArtefactGirlAway.Value:0} s.");
        }

        /// <summary>Held by the artefact she does not touch anybody.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(DressGirlAI.OnCollideWithPlayer))]
        private static bool BeforeTouch(DressGirlAI __instance) => held != __instance;

        /// <summary>What is left of her for a second and a half: pale specks that rise and go out. Only whoever sees her sees them.</summary>
        private sealed class GirlAsh : MonoBehaviour
        {
            private const int Count = 26;
            private const float Life = 1.7f;
            private static readonly int ColorId = Shader.PropertyToID("_UnlitColor");
            private readonly MeshRenderer[] specks = new MeshRenderer[Count];
            private readonly Vector3[] start = new Vector3[Count], drift = new Vector3[Count];
            private MaterialPropertyBlock block;
            private float born;

            public static void Leave(Vector3 at)
            {
                var ash = new GameObject("BowserMod.GirlAsh").AddComponent<GirlAsh>();
                ash.transform.position = at;
                ash.born = Time.time;
                ash.block = new MaterialPropertyBlock();
                for (int i = 0; i < Count; i++)
                {
                    ash.specks[i] = ArtefactLight.Quad(ash.transform);
                    var round = UnityEngine.Random.insideUnitCircle * 0.24f;
                    ash.start[i] = new Vector3(round.x, UnityEngine.Random.Range(0.1f, 1.45f), round.y);
                    ash.drift[i] = new Vector3(round.x * 1.8f, UnityEngine.Random.Range(0.35f, 1.1f), round.y * 1.8f);
                }
                ash.Update();
            }

            private void Update()
            {
                float t = (Time.time - born) / Life;
                if (t >= 1f)
                {
                    Destroy(gameObject);
                    return;
                }
                var cam = StartOfRound.Instance.activeCamera;
                for (int i = 0; i < Count; i++)
                {
                    float k = i % 5 == 0 ? 3.2f : 1f;
                    specks[i].transform.SetPositionAndRotation(transform.position + start[i] + drift[i] * (1f - (1f - t) * (1f - t)), cam.transform.rotation);
                    specks[i].transform.localScale = Vector3.one * (0.09f * k * (1f - 0.5f * t));
                    block.SetColor(ColorId, ArtefactItem.Pale * (1.5f / k * (1f - t) * (1f - t)));
                    specks[i].SetPropertyBlock(block);
                }
            }
        }
    }
}
