using BowserMod.World;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// What the shadow on the lagoon belongs to: a moon with a stone face, like the temple's. In the morning it hangs far out behind the temple, asleep.
    /// It comes closer all day, opens its eyes at dusk and is right above its shadow at midnight. Whoever it hunts sees it come early; in the strike it
    /// falls over the person with its mouth open. Each copy draws it from what the host sends about the shadow, nothing here decides anything.
    /// </summary>
    internal class HcFace : MonoBehaviour
    {
        public static HcFace Instance { get; private set; }

        private Transform face;
        private Vector2 at, atVel;
        private float come, dive, eyes, mouth, holdUntil;
        private bool placed, shook;
        private GameObject scan;
        private float scanCheck;

        private void Awake() => Instance = this;

        private void Start()
        {
            face = HcMoon.Instance.At("HC_Face");
            // the game's own culling by distance does not know something this large
            face.gameObject.SetActive(false);
            var node = ScanNode.Create(transform, Vector3.zero, Bestiary.Undermoon.CreatureName, "It is closer every time you look.", ScanNode.Danger, 1, 75, false);
            node.creatureScanID = Bestiary.Undermoon.FileId;
            scan = node.gameObject;
            scan.SetActive(false);
        }

        /// <summary>It hangs hundreds of metres off and the scanner reaches 80: the point to scan stands on the line to it, close by, while the sky is free on that side.</summary>
        private void PlaceScan()
        {
            var me = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (me == null || !HcShadow.Here || face == null)
            {
                scan.SetActive(false);
                return;
            }
            var eye = me.gameplayCamera.transform.position;
            var way = (face.position - eye).normalized;
            scan.transform.position = eye + way * 48f;
            if (Time.time >= scanCheck)
            {
                scanCheck = Time.time + 0.3f;
                scan.SetActive(eye.y > -40f && !Physics.Raycast(eye, way, 300f, 1 << 8, QueryTriggerInteraction.Ignore));
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                Shader.SetGlobalVector("_HcMoonP", Vector4.zero);
            }
        }

        /// <summary>For the quick check: where it is now.</summary>
        public Vector3? Where => face != null && face.gameObject.activeSelf ? face.position : (Vector3?)null;

        /// <summary>It took somebody: it stays down until they are gone.</summary>
        public void Hold() => holdUntil = Time.time + 4.2f;

        private void LateUpdate()
        {
            var shadow = HcShadow.Instance;
            var moon = HcMoon.Instance;
            if (face == null || shadow == null || moon == null)
            {
                return;
            }
            PlaceScan();
            if (face.gameObject.activeSelf != HcShadow.Here)
            {
                face.gameObject.SetActive(HcShadow.Here);
            }
            if (!HcShadow.Here)
            {
                Shader.SetGlobalVector("_HcMoonP", Vector4.zero);
                return;
            }
            var l = moon.Look;
            float dt = Time.deltaTime;
            bool hunting = shadow.Hunting, held = Time.time < holdUntil;
            come = Mathf.MoveTowards(come, hunting || held ? 1f : 0f, dt / (hunting || held ? 14f : 45f));
            float down = held ? 1f : shadow.Strike;
            dive = Mathf.MoveTowards(dive, down, dt * (down > dive ? 0.75f : 0.10f));
            eyes = Mathf.MoveTowards(eyes, hunting || held ? 1f : l.wake, dt * 0.4f);
            mouth = Mathf.MoveTowards(mouth, down > 0f ? 1f : hunting ? 0.22f : 0f, dt * (down > 0f ? 0.6f : 0.25f));
            if (dive > 0.75f && !shook)
            {
                shook = true;
                var cam = StartOfRound.Instance.activeCamera;
                if (cam != null && cam.transform.position.y > -40f && Vector2.Distance(new Vector2(cam.transform.position.x, cam.transform.position.z), at) < 70f)
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                }
            }
            else if (dive < 0.2f)
            {
                shook = false;
            }
            at = placed ? Vector2.SmoothDamp(at, shadow.Shown, ref atVel, down > 0f ? 0.45f : 1.4f) : shadow.Shown;
            face.position = HcLook.MoonAt(Mathf.Lerp(l.moon, 1f, Mathf.SmoothStep(0f, 1f, come)), dive, at, HcMoon.SeaLevel);
            var dir = (shadow.Gaze(eyes > 0.3f) - face.position).normalized;
            // straight down there is no "up": it keeps the one it has instead of spinning round
            var up = Vector3.ProjectOnPlane(Vector3.up, dir);
            up += Vector3.ProjectOnPlane(face.up, dir) * (1f - up.magnitude);
            var want = HcLook.MoonAim(dir, up, dive);
            face.rotation = placed ? Quaternion.RotateTowards(face.rotation, want, dt * (hunting ? 40f : 9f)) : want;
            placed = true;
            HcLook.Moon(face, eyes, mouth, l);
        }

        public string DebugState() => face == null ? "face: none" : $"face: scan {scan.activeSelf} at {scan.transform.position} here {HcShadow.Here} at {face.position} dive {dive:0.00} come {come:0.00} eyes {eyes:0.00} mouth {mouth:0.00} looks {face.forward}";
    }
}
