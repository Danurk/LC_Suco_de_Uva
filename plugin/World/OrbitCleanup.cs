using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BowserMod.World
{
    /// <summary>
    /// O jogo descarrega a cena da lua ao decolar, mas não os recursos dela: malhas e texturas ficam na memória e somam a
    /// cada dia (medido em Vow: uns 29 MB por pouso). Aqui, já em órbita, solta o que ninguém mais usa.
    /// </summary>
    internal static class OrbitCleanup
    {
        public static void Register() => SceneManager.sceneUnloaded += OnUnloaded;

        private static void OnUnloaded(Scene scene)
        {
            var sor = StartOfRound.Instance;
            if (sor != null && sor.currentLevel != null && scene.name == sor.currentLevel.sceneName)
            {
                sor.StartCoroutine(Clean());
            }
        }

        private static IEnumerator Clean()
        {
            // depois de os objetos da cena e dos chefes terem mesmo saído
            yield return new WaitForSeconds(1f);
            // a água da lua some com a cena sem avisar que o jogador saiu dela: sem isto ele seguia lento e abafado na nave
            var me = PlayerWarp.Local;
            if (me != null && StartOfRound.Instance != null && StartOfRound.Instance.inShipPhase && (me.isMovementHindered > 0 || me.isUnderwater || me.sourcesCausingSinking > 0))
            {
                me.isMovementHindered = 0;
                me.sourcesCausingSinking = 0;
                me.hinderedMultiplier = 1f;
                me.isUnderwater = false;
                me.isSinking = false;
                Plugin.Log.LogInfo("Orbit cleanup: the water of the moon let go of the player.");
            }
            BackroomsManager.Instance?.Release();
            yield return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            yield return Resources.UnloadUnusedAssets();
            Plugin.Log.LogInfo($"Orbit cleanup done in {watch.ElapsedMilliseconds} ms.");
        }
    }
}
