using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// This side of the passage in the facility's yellow room (<see cref="BackroomsPortal"/>): a plain wall of the first yellow hall with
    /// a clear aisle ahead. Whoever walks through appears with their back to it, and it is only a wall: there is no way back.
    /// </summary>
    internal partial class BackroomsManager
    {
        /// <summary>Point on the floor at the face of the arrival wall, and the direction into the Backrooms.</summary>
        public bool HasPortalArrival { get; private set; }
        public Vector3 PortalArrivalWall { get; private set; }
        public Vector3 PortalArrivalForward { get; private set; }

        /// <summary>Whoever came through the passage does not hear the arrival music (it would give the change of place away).</summary>
        public bool SkipEnterMusic;

        /// <summary>
        /// Host, on days with the passage: scrap and monsters' paths are made right after landing, among the landing's own hitches,
        /// and not at the moment somebody walks through.
        /// </summary>
        public void HostPrespawnForPortal()
        {
            if (Net.IsHost)
            {
                Plugin.Log.LogInfo("Backrooms: portal day, spawning the Backrooms scrap now instead of on the first fall.");
                HostSpawnScrap();
            }
        }

        /// <summary>In through the passage: no slamming door, no music, at the very spot the person was already looking at.</summary>
        public void EnterThroughPortal(Vector3 position, float yaw)
        {
            Plugin.Log.LogInfo("Local player walked through the yellow room portal into the Backrooms.");
            Net.ToHost("BREnter", w => { });
            SkipEnterMusic = true;
            PlayerWarp.WarpLocal(position, yaw, toArena: true, inside: true);
        }

        /// <summary>Somebody outside looks through the passage: the rooms around the arrival are drawn and lit.</summary>
        public static Vector3? PortalViewer;
    }
}
