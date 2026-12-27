using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// A fault of the game: who joins while the Cruiser already hangs on the ship's magnet is told that it hangs there, but not where.
    /// Their copy pulls the car into the middle of the ship and complains about a rotation of nothing fifty times a second.
    /// Here the joining copy asks the host once for the place and the turn; the car itself works as ever.
    /// </summary>
    [HarmonyPatch]
    internal static class CruiserJoin
    {
        private static readonly AccessTools.FieldRef<VehicleController, Vector3> Target = AccessTools.FieldRefAccess<VehicleController, Vector3>("magnetTargetPosition");
        private static readonly AccessTools.FieldRef<VehicleController, Vector3> From = AccessTools.FieldRefAccess<VehicleController, Vector3>("magnetStartPosition");
        private static readonly AccessTools.FieldRef<VehicleController, Quaternion> Turn = AccessTools.FieldRefAccess<VehicleController, Quaternion>("magnetTargetRotation");
        private static readonly AccessTools.FieldRef<VehicleController, Quaternion> TurnFrom = AccessTools.FieldRefAccess<VehicleController, Quaternion>("magnetStartRotation");
        private static readonly AccessTools.FieldRef<VehicleController, float> TurnTime = AccessTools.FieldRefAccess<VehicleController, float>("magnetRotationTime");

        private static float askedAt = -99f;

        private static bool Empty(Quaternion q) => q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f;

        public static void RegisterMessages()
        {
            Net.On("CarAsk", (sender, r) =>
            {
                if (!Net.IsHost)
                {
                    return;
                }
                foreach (var car in Object.FindObjectsOfType<VehicleController>())
                {
                    if (car.magnetedToShip && car.IsSpawned && !Empty(Turn(car)))
                    {
                        ulong id = car.NetworkObjectId;
                        var at = Target(car);
                        var turn = Turn(car);
                        Net.ToAll("CarHangs", w =>
                        {
                            w.WriteValueSafe(id);
                            w.WriteValueSafe(at);
                            w.WriteValueSafe(turn);
                        });
                    }
                }
            });
            Net.On("CarHangs", (sender, r) =>
            {
                r.ReadValueSafe(out ulong id);
                r.ReadValueSafe(out Vector3 at);
                r.ReadValueSafe(out Quaternion turn);
                foreach (var car in Object.FindObjectsOfType<VehicleController>())
                {
                    // only the copy that never heard of it
                    if (car.NetworkObjectId == id && !car.IsServer && car.magnetedToShip && Empty(Turn(car)))
                    {
                        Target(car) = at;
                        Turn(car) = turn;
                        From(car) = StartOfRound.Instance.elevatorTransform.position + at;
                        TurnFrom(car) = turn;
                        car.magnetTime = 1f;
                        TurnTime(car) = 1f;
                        Plugin.Log.LogInfo($"Cruiser: the host said where it hangs on the magnet ({at}).");
                    }
                }
            });
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(VehicleController), "FixedUpdate")]
        private static bool BeforeFixedUpdate(VehicleController __instance)
        {
            if (!__instance.magnetedToShip || __instance.IsServer || !__instance.IsSpawned || !Empty(Turn(__instance)))
            {
                return true;
            }
            if (Time.unscaledTime - askedAt > 2f)
            {
                askedAt = Time.unscaledTime;
                Net.ToHost("CarAsk", w => { });
            }
            // it has no place to go to yet
            return false;
        }
    }
}
