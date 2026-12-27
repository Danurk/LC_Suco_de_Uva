using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.World;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BowserMod.Vesper
{
    /// <summary>
    /// Tests only (the "car" command): buys the Cruiser, waits for the delivery, sits down and drives it along the road of the
    /// hospital moon with the car's own physics, and tells where it got stuck, tipped over or was hurt.
    /// </summary>
    internal static class VpDrive
    {
        private static VehicleController driven;
        private static float steer;
        private static int pedal;      // 1 drive, -1 brake, 0 neither

        /// Way points from a file next to the test log: "x y z" per line (tools/vesper/ways.py writes them from the measured free lane).
        private static Vector3[] Way(string file) => System.IO.File.ReadAllLines(file).Select(l => l.Split(' ')).Where(q => q.Length == 3)
            .Select(q => new Vector3(float.Parse(q[0], System.Globalization.CultureInfo.InvariantCulture), 0f, float.Parse(q[2], System.Globalization.CultureInfo.InvariantCulture))).ToArray();

        [HarmonyPatch(typeof(VehicleController), "GetVehicleInput")]
        private static class Pedals
        {
            private static bool Prefix(VehicleController __instance)
            {
                if (driven == null || __instance != driven)
                {
                    return true;
                }
                __instance.moveInputVector = new Vector2(Mathf.Clamp(steer - __instance.steeringInput, -1f, 1f), pedal);
                __instance.steeringInput = Mathf.MoveTowards(__instance.steeringInput, steer, __instance.steeringWheelTurnSpeed * Time.deltaTime);
                __instance.drivePedalPressed = pedal > 0;
                __instance.brakePedalPressed = pedal < 0;
                return false;
            }
        }

        public static IEnumerator Run(string[] a, string dir, Action<string> log, Func<Vector3, float> ground)
        {
            var car = Object.FindObjectsOfType<VehicleController>().FirstOrDefault();
            switch (a[1])
            {
                case "order":
                    var terminal = Object.FindObjectOfType<Terminal>();
                    var drop = Object.FindObjectOfType<ItemDropship>();
                    terminal.orderedVehicleFromTerminal = 0;
                    HarmonyLib.Traverse.Create(drop).Field("shipTimer").SetValue(36f);
                    drop.playersFirstOrder = false;
                    for (float t = 0f; t < 45f; t += Time.deltaTime)
                    {
                        car = car != null ? car : Object.FindObjectsOfType<VehicleController>().FirstOrDefault();
                        if (car != null && drop.untetheredVehicle)
                        {
                            yield return new WaitForSeconds(5f);
                            log($"car: delivered after {t:0} s at {car.transform.position}, upright {car.transform.up.y:0.00}, ground {ground(car.transform.position + Vector3.up * 0.2f):0.0}, hp {car.carHP}");
                            yield break;
                        }
                        yield return null;
                    }
                    log("car: NOT delivered");
                    break;
                case "drive":
                    if (car == null)
                    {
                        log("car: none here");
                        break;
                    }
                    yield return Drive(car, Way(System.IO.Path.Combine(dir, "way_" + (a.Length > 2 ? a[2] : "out") + ".txt")), a.Length > 3 ? float.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) : 11f, log);
                    break;
                case "magnet":
                    StartOfRound.Instance.SetMagnetOnServerRpc(true);
                    for (float t = 0f; t < 12f && !car.magnetedToShip; t += Time.deltaTime)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(2f);
                    log($"car: magnet holds it {car.magnetedToShip}, at {car.transform.position}, magnet at {StartOfRound.Instance.magnetPoint.position}");
                    break;
                case "release":
                    StartOfRound.Instance.magnetOn = false;
                    StartOfRound.Instance.SetMagnetOnServerRpc(false);
                    yield return new WaitForSeconds(1.5f);
                    log($"car: released {!car.magnetedToShip}, at {car.transform.position}");
                    break;
                case "warp":
                    // car warp x z yaw: starts a test somewhere else
                    float F(string v) => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
                    var at = new Vector3(F(a[2]), 0f, F(a[3]));
                    at.y = ground(at + Vector3.up * 12f) + 2.4f;
                    car.mainRigidbody.velocity = Vector3.zero;
                    car.mainRigidbody.position = car.transform.position = at;
                    car.mainRigidbody.rotation = car.transform.rotation = Quaternion.Euler(0f, F(a[4]), 0f);
                    yield return new WaitForSeconds(2f);
                    log($"car: put at {car.transform.position}");
                    break;
                case "exit":
                    driven = null;
                    PlayerWarp.Local.CancelSpecialTriggerAnimations();
                    log("car: out");
                    break;
            }
        }

        private static IEnumerator Drive(VehicleController car, Vector3[] way, float speed, Action<string> log)
        {
            var p = PlayerWarp.Local;
            if (!car.localPlayerInControl)
            {
                p.isInElevator = p.isInHangarShipRoom = false;
                PlayerWarp.WarpLocal(car.transform.position - car.transform.right * 2.6f + Vector3.up * 0.4f, car.transform.eulerAngles.y, false, false);
                yield return new WaitForSeconds(0.6f);
                car.driverSeatTrigger.interactable = true;
                car.driverSeatTrigger.Interact(p.thisPlayerBody);
                for (float t = 0f; t < 6f && !(car.localPlayerInControl && car.IsOwner); t += Time.deltaTime)
                {
                    yield return null;
                }
                log($"car: in control {car.localPlayerInControl} owner {car.IsOwner}");
            }
            car.SetIgnition(true);
            car.gear = CarGearShift.Drive;
            driven = car;
            var body = car.mainRigidbody;
            int next = 0, hp = car.carHP;
            float still = 0f, tell = 0f, top = 0f, began = Time.time, back = 0f, lowest = 1f;
            int stuck = 0;
            while (next < way.Length && stuck < 5 && Time.time - began < 110f)
            {
                var to = way[next] - car.transform.position;
                to.y = 0f;
                if (to.magnitude < (next == way.Length - 1 ? 3f : 6f))
                {
                    next++;
                    continue;
                }
                var local = car.transform.InverseTransformDirection(to.normalized);
                float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg, v = Vector3.Dot(body.velocity, car.transform.forward);
                top = Mathf.Max(top, body.velocity.magnitude);
                lowest = Mathf.Min(lowest, car.transform.up.y);
                float want = Mathf.Min(speed, Mathf.Lerp(speed, 4.5f, Mathf.Abs(angle) / 45f));
                if (next == way.Length - 1)
                {
                    want = Mathf.Min(want, 2f + to.magnitude * 0.4f);
                }
                if (back > 0f)
                {
                    // like a player would: a bit of reverse with the wheel turned the other way
                    back -= Time.deltaTime;
                    car.gear = CarGearShift.Reverse;
                    steer = -Mathf.Clamp(angle / 15f, -3f, 3f);
                    pedal = v < -2.2f ? 0 : 1;
                    if (back <= 0f)
                    {
                        car.gear = CarGearShift.Drive;
                        still = 0f;
                    }
                }
                else
                {
                    steer = Mathf.Clamp(angle / 15f, -3f, 3f);
                    pedal = v < want ? 1 : v > want + 2.5f ? -1 : 0;
                    still = body.velocity.magnitude < 0.6f ? still + Time.deltaTime : 0f;
                    if (still > 2.5f)
                    {
                        stuck++;
                        var near = Physics.OverlapSphere(car.transform.position + car.transform.forward * 2.5f, 3.2f, (1 << 8) | (1 << 11), QueryTriggerInteraction.Ignore)
                            .Where(c => !c.transform.IsChildOf(car.transform)).Select(c => c.name + "/" + (c.transform.parent != null ? c.transform.parent.name : "")).Distinct().Take(6);
                        log($"car: STUCK at {car.transform.position} heading {car.transform.eulerAngles.y:0} to point {next}, near {string.Join(", ", near)}");
                        back = 2.2f;
                    }
                }
                if (Time.time > tell)
                {
                    tell = Time.time + 4f;
                    log($"car: {Time.time - began:0} s at {car.transform.position} speed {body.velocity.magnitude:0.0} m/s up {car.transform.up.y:0.00} hp {car.carHP} next {next}");
                }
                if (car.carDestroyed || p.isPlayerDead)
                {
                    break;
                }
                yield return null;
            }
            pedal = -1;
            steer = 0f;
            yield return new WaitForSeconds(1.5f);
            car.gear = CarGearShift.Park;
            log($"car: {(next >= way.Length ? "ARRIVED" : "did NOT arrive")} after {Time.time - began:0} s at {car.transform.position}, top speed {top:0.0} m/s, stuck {stuck}x, lowest tilt {lowest:0.00}, hp {hp} -> {car.carHP}, driver hp {p.health} dead {p.isPlayerDead}");
        }
    }
}
