#if STORE
// The build for the store leaves the test tools out (see BowserMod.csproj, Store=true). What the rest of the code asks of them stands here, empty.
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Halcyon
{
    internal static class HcDebug
    {
        /// <summary>The white lines with the keys, at the top right, hang on the same object as the test tools do: they stay.</summary>
        public static void Register()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (hints == null)
                {
                    hints = new GameObject("BowserMod.Hints") { hideFlags = HideFlags.HideAndDontSave };
                    Object.DontDestroyOnLoad(hints);
                    World.Hints.Create(hints);
                }
            };
        }

        private static GameObject hints;

        public static void Eyes(PlayerControllerB p, Vector3 at)
        {
        }
    }
}

namespace BowserMod.World
{
    internal static class TestTour
    {
        public static bool Running => false;

        public static void RegisterMessages()
        {
        }
    }
}
#endif
