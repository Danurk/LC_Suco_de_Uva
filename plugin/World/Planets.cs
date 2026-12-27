using System.IO;
using BowserMod.Assets;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// What hangs outside in orbit for our six moons: a gas giant with the moon before it, as the game's own have. They come from
    /// assets/planets.bundle (unity/Assets/Editor/Pack.Planets.cs). Without that file each moon keeps the plain ball of its own bundle.
    /// </summary>
    internal static class Planets
    {
        private const string File_ = "planets.bundle";
        private static AssetBundle bundle;
        private static bool tried;

        /// <summary>Gives the level the planet of the same name. Called while the ship is loading, so nobody notices the reading.</summary>
        public static void Dress(SelectableLevel level)
        {
            if (!tried)
            {
                tried = true;
                var file = Path.Combine(ModAssets.Folder, File_);
                bundle = File.Exists(file) ? AssetBundle.LoadFromFile(file) : null;
                if (bundle == null)
                {
                    Plugin.Log.LogInfo("Planets: " + File_ + " not found, the moons keep their plain look in orbit.");
                }
            }
            if (bundle == null || level.planetPrefab == null)
            {
                return;
            }
            var better = bundle.LoadAsset<GameObject>(level.planetPrefab.name);
            if (better != null)
            {
                level.planetPrefab = better;
            }
        }
    }
}
