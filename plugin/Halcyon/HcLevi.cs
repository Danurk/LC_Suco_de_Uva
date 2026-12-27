using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Company;
using BowserMod.World;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Halcyon
{
    /// <summary>
    /// O que vive no abismo de Halcyon. Sai da toca, passa por baixo da passarela tapando as luzes da cidade afundada e volta;
    /// na sala da janela redonda, passa do lado de fora e para para olhar. Só caça quem está na água funda: movimento chama,
    /// ficar parado acalma, e perto das casas acesas lá embaixo ele não chega.
    /// O host decide (visita, caça, captura); o caminho do corpo cada cliente calcula sozinho.
    /// </summary>
    internal class HcLevi : MonoBehaviour
    {
        private enum Mode : byte
        {
            Den,
            Visit,
            Hunt,
            Home,
        }

        private const float Tick = 0.25f, NoticeAt = 22f, TakeAt = 100f, SafeRange = 5.6f, DeepFrom = 2.4f;

        public static HcLevi Instance { get; private set; }

        private HcDeep deep;
        private Transform abyss, window;
        private Bounds abyssBounds, windowBounds;
        private readonly List<Vector3> shelters = new List<Vector3>();
        private HcLeviBody body, passer;
        private Vector3[] visitPath, homePath, windowPath;
        private float waterY;

        // em todos
        private Mode mode;
        private int target = -1;
        private float heat;
        private AudioSource near;
        private float fear;
        private static bool taking;

        // host
        private float[] heats;
        private Vector3[] last;
        private float tickLeft, visitWait = 7f, passWait, watched, over;

        public static void RegisterMessages()
        {
            Net.On("HcLevi", (sender, r) =>
            {
                r.ReadValueSafe(out byte m);
                r.ReadValueSafe(out sbyte who);
                r.ReadValueSafe(out byte h);
                r.ReadValueSafe(out byte lift);
                Instance?.OnState((Mode)m, who, h / 2f, lift / 20f);
            });
            Net.On("HcLeviPass", (sender, r) => Instance?.OnPass());
            Net.On("HcLeviTake", (sender, r) =>
            {
                r.ReadValueSafe(out byte who);
                Instance?.OnTake(who);
            });
        }

        // ------------------------------------------------------------------ montagem

        public static void Setup(HcDeep deep, GameObject host)
        {
            var parts = deep.Dungeon.GetComponentsInChildren<Transform>(true);
            var a = parts.FirstOrDefault(t => t.name == "DP_Abyss");
            var w = parts.FirstOrDefault(t => t.name == "DP_Window2");
            foreach (var l in parts.Where(t => t.name == "DP_Levi"))
            {
                l.gameObject.SetActive(false);
            }
            if ((a == null && w == null) || !ModConfig.HalcyonLeviathan.Value)
            {
                return;
            }
            host.AddComponent<HcLevi>().Build(deep, a, w);
        }

        private void Build(HcDeep d, Transform a, Transform w)
        {
            Instance = this;
            taking = false;
            deep = d;
            abyss = a;
            window = w;
            Vector3 At(Transform t, string n) => t.Find(n).position;
            if (abyss != null)
            {
                var tile = abyss.GetComponentInParent<DunGen.Tile>();
                abyssBounds = tile.Bounds;
                waterY = tile.transform.position.y;
                foreach (var s in tile.GetComponentsInChildren<Transform>(true).Where(t => t.name == "DP_Shelter"))
                {
                    shelters.Add(s.position);
                }
                var loop = new List<Vector3>();
                for (var p = abyss.Find("P0"); p != null; p = abyss.Find("P" + loop.Count))
                {
                    loop.Add(p.position);
                }
                homePath = new[] { At(abyss, "Leave"), At(abyss, "Mouth"), At(abyss, "Den") };
                visitPath = new[] { homePath[2], homePath[1] }.Concat(loop).Concat(loop.Take(5)).Concat(new[] { loop[5], loop[6], loop[7], loop[8] }).Concat(homePath).ToArray();
                body = new HcLeviBody(tile.transform.Find("DP_Levi"), homePath[2], homePath[2]);
                near = ModAudio.AddSource(new GameObject("HcLeviSound"), 6f, 46f);
                near.transform.SetParent(transform, false);
                near.clip = deep.Clip("levi_near");
                near.loop = true;
                near.volume = 0f;
            }
            if (window != null)
            {
                var tile = window.GetComponentInParent<DunGen.Tile>();
                windowBounds = tile.Bounds;
                var l = new List<Vector3>();
                for (var p = window.Find("P0"); p != null; p = window.Find("P" + l.Count))
                {
                    l.Add(p.position);
                }
                windowPath = l.ToArray();
                passer = new HcLeviBody(tile.transform.Find("DP_Levi"), l[0], l[l.Count - 1]);
            }
            foreach (var b in new[] { body, passer })
            {
                if (b != null)
                {
                    ScanNode.Create(b.Skull, new Vector3(0f, 0.3f, -1.6f), Bestiary.Fathom.CreatureName, "It feels every step you take in the water.", ScanNode.Danger, 1, 50).creatureScanID = Bestiary.Fathom.FileId;
                }
            }
            int n = StartOfRound.Instance.allPlayerScripts.Length;
            heats = new float[n];
            last = new Vector3[n];
            Plugin.Log.LogInfo($"Halcyon interior: abyss {(abyss != null ? "yes" : "no")}, window {(window != null ? "yes" : "no")}, {shelters.Count} lit houses.");
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            if (taking)
            {
                EndTake(PlayerWarp.Local);
                ScreenFade.To(0f, 0.3f);
            }
        }

        public bool InAbyss(Vector3 at) => abyss != null && abyssBounds.Contains(at);

        // ------------------------------------------------------------------ mensagens

        private void OnState(Mode m, int who, float h, float lift)
        {
            heat = h;
            target = who;
            if (m == mode || body == null)
            {
                return;
            }
            var before = mode;
            mode = m;
            Plugin.Log.LogInfo($"Halcyon interior: the one in the abyss: {before} -> {m}{(who >= 0 ? $", after player {who}" : "")}.");
            switch (m)
            {
                case Mode.Visit:
                    var up = Vector3.up * lift;
                    body.Follow(visitPath.Select((p, i) => i < 2 || i >= visitPath.Length - 3 ? p : p + up).ToArray(), 5.2f, true);
                    deep.PlayAt("levi_call", homePath[1], 14f, 90f, 0.75f);
                    break;
                case Mode.Hunt:
                    if (before == Mode.Den || body.Hidden)
                    {
                        body.Follow(new[] { homePath[2], homePath[1], homePath[0] }, 9f, true);
                        body.Leaving = true;
                    }
                    deep.PlayAt("levi_call", body.Head, 14f, 90f, 1f);
                    break;
                case Mode.Home:
                    body.Return(homePath, 7f, 0f);
                    break;
            }
        }

        private void OnPass()
        {
            if (passer == null)
            {
                return;
            }
            passer.Follow(windowPath, 3.4f, true);
            StartCoroutine(PassSounds());
        }

        private IEnumerator PassSounds()
        {
            deep.PlayAt("levi_call", window.position + window.forward * 9f, 8f, 60f, 0.7f);
            // a cauda bate no cristal quando ela já está indo embora
            yield return new WaitForSeconds(0.5f);
            while (passer != null && passer.Awake && passer.Left > 15f)
            {
                yield return null;
            }
            if (passer == null)
            {
                yield break;
            }
            deep.PlayAt("levi_glass", window.position, 6f, 45f, 0.9f);
            var p = PlayerWarp.Local;
            if (p != null && !p.isPlayerDead && windowBounds.Contains(p.transform.position))
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            }
        }

        private void OnTake(byte who)
        {
            var sor = StartOfRound.Instance;
            var prey = who < sor.allPlayerScripts.Length ? sor.allPlayerScripts[who] : null;
            if (prey == null || body == null)
            {
                return;
            }
            deep.PlayAt("levi_strike", prey.transform.position, 8f, 80f, 1f);
            body.Lunge(prey.gameplayCamera.transform);
            var p = PlayerWarp.Local;
            if (p == prey && !p.isPlayerDead && !taking)
            {
                StartCoroutine(Take(p));
            }
        }

        /// <summary>No cliente de quem foi pego: a boca chega, a tela escurece e a pessoa é levada.</summary>
        private IEnumerator Take(PlayerControllerB p)
        {
            bool own = Mario.MarioPlayer.IsLocalMario(p) || Leon.LeonPlayer.IsLocalLeon(p);
            taking = true;
            var start = p.transform.position;
            StartOfRound.Instance.fearLevel = 1f;
            for (float t = 0f; t < 1.1f && !p.isPlayerDead && (body.Mouth - p.gameplayCamera.transform.position).sqrMagnitude > 2.6f; t += Time.deltaTime)
            {
                yield return null;
            }
            HUDManager.Instance.ShakeCamera(ScreenShakeType.VeryStrong);
            ScreenFade.To(1f, 0.9f);
            if (!own)
            {
                p.inSpecialInteractAnimation = true;
            }
            for (float t = 0f; t < 1.3f && !p.isPlayerDead; t += Time.deltaTime)
            {
                if (!own)
                {
                    Place(p, body.Mouth - Vector3.up * 1.6f);
                }
                yield return null;
            }
            EndTake(p);
            if (!p.isPlayerDead)
            {
                // o que a pessoa carregava fica onde ela foi pega, no fundo
                Place(p, start + Vector3.up * 0.2f);
                p.KillPlayer(Vector3.zero, false, CauseOfDeath.Mauling);
            }
            yield return new WaitForSeconds(0.8f);
            ScreenFade.To(0f, 1.4f);
        }

        private static void Place(PlayerControllerB p, Vector3 at)
        {
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = at;
            p.thisController.enabled = cc;
            p.fallValue = 0f;
            p.fallValueUncapped = 0f;
        }

        private static void EndTake(PlayerControllerB p)
        {
            taking = false;
            if (p != null)
            {
                p.inSpecialInteractAnimation = false;
                p.fallValue = 0f;
                p.fallValueUncapped = 0f;
            }
        }

        // ------------------------------------------------------------------ a cada quadro

        private void Update()
        {
            var sor = StartOfRound.Instance;
            if (sor == null || deep == null)
            {
                return;
            }
            if (Net.IsHost)
            {
                tickLeft -= Time.deltaTime;
                if (tickLeft <= 0f)
                {
                    tickLeft = Tick;
                    Simulate(sor);
                }
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (body != null)
            {
                if (mode == Mode.Hunt && target >= 0 && target < sor.allPlayerScripts.Length)
                {
                    // voltas que vão fechando em torno da pessoa, sempre um pouco acima ou abaixo dela
                    var prey = sor.allPlayerScripts[target].transform.position + Vector3.up * 1.2f;
                    float k = Mathf.InverseLerp(NoticeAt, TakeAt, heat);
                    body.Circle(prey, Mathf.Lerp(11f, 3.6f, k), Mathf.Lerp(4.6f, 7.6f, k), waterY - 2.2f, abyssBounds.center, dt);
                }
                body.Step(dt, Nearest(sor, body.Head));
                Sound(sor);
            }
            if (passer != null)
            {
                // diante da janela ela quase para, e o olho acha quem está na sala
                float d = Vector3.Distance(passer.Head, windowPath[3]);
                passer.Pace = passer.Awake && !passer.Passed(windowPath[3]) ? Mathf.Lerp(0.55f, 3.4f, Mathf.InverseLerp(0.4f, 3.2f, d)) : Mathf.MoveTowards(passer.Pace, 5.5f, dt * 1.6f);
                passer.Step(dt, Nearest(sor, passer.Head));
            }
        }

        private static Vector3? Nearest(StartOfRound sor, Vector3 at)
        {
            Vector3? best = null;
            float dist = 30f * 30f;
            foreach (var p in sor.allPlayerScripts)
            {
                if (p == null || !p.isPlayerControlled || p.isPlayerDead)
                {
                    continue;
                }
                float d = (p.transform.position - at).sqrMagnitude;
                if (d < dist)
                {
                    dist = d;
                    best = p.transform.position + Vector3.up * 2.1f;
                }
            }
            return best;
        }

        private void Sound(StartOfRound sor)
        {
            near.transform.position = body.Middle;
            float volume = !body.Awake || !HcDeep.ViewInside ? 0f : Mathf.Lerp(0.55f, 1f, mode == Mode.Hunt ? heat / TakeAt : 0f) * Mathf.Clamp01(ModConfig.HalcyonAmbienceVolume.Value * 1.4f);
            HcDeep.Fade(near, volume, 0.4f);
            near.pitch = Mathf.MoveTowards(near.pitch, mode == Mode.Hunt ? 1.12f : 0.92f, Time.deltaTime * 0.12f);
            var p = PlayerWarp.Local;
            if (p == null || p.isPlayerDead || !p.isInsideFactory || !body.Awake || !InAbyss(p.transform.position))
            {
                return;
            }
            float want = mode == Mode.Hunt && target == (int)p.playerClientId ? Mathf.Lerp(0.35f, 0.85f, heat / TakeAt) : p.gameplayCamera.transform.position.y < waterY ? 0.35f : 0f;
            if (want > sor.fearLevel)
            {
                sor.fearLevel = Mathf.MoveTowards(sor.fearLevel, want, Time.deltaTime * 0.35f);
                sor.fearLevelIncreasing = false;
            }
        }

        // ------------------------------------------------------------------ host

        private void Simulate(StartOfRound sor)
        {
            var players = sor.allPlayerScripts;
            int best = -1;
            bool someone = false, looking = false;
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                bool here = p != null && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory;
                var at = p != null ? p.transform.position : Vector3.zero;
                if (here && window != null && windowBounds.Contains(at) && Mathf.Abs(Vector3.Dot(at - window.position, window.right)) < 7f && Vector3.Distance(at, window.position) < 11f)
                {
                    looking = true;
                }
                here &= InAbyss(at);
                someone |= here;
                float speed = Mathf.Min(8f, (at - last[i]).magnitude / Tick);
                last[i] = at;
                float depth = waterY - at.y;
                if (!here || depth < (Provoked(at, speed) ? 0.5f : DeepFrom))
                {
                    heats[i] = Mathf.Max(0f, heats[i] - 9f * Tick);
                }
                else if (Sheltered(at))
                {
                    heats[i] = Mathf.Max(0f, heats[i] - 15f * Tick);
                }
                else if (heats[i] < TakeAt && Provoked(at, speed))
                {
                    // fell in front of its mouth, or ran into it: no warning
                    heats[i] = TakeAt + 9f;
                    Plugin.Log.LogInfo($"Halcyon interior: player {i} got too close to the one in the abyss.");
                }
                else
                {
                    // parado, ela perde a pessoa; andando chama; correndo chama muito
                    float gain = speed < 0.35f ? -5f : Mathf.Lerp(3.6f, 9.5f, Mathf.InverseLerp(1.5f, 6f, speed));
                    heats[i] = Mathf.Clamp(heats[i] + gain * ModConfig.HalcyonLeviathanAggression.Value * Tick, 0f, 110f);
                }
                if (heats[i] > 0f && (best < 0 || heats[i] > heats[best]))
                {
                    best = i;
                }
            }

            passWait -= Tick;
            watched = looking ? watched + Tick : Mathf.Max(0f, watched - Tick);
            if (passer != null && !passer.Awake && passWait <= 0f && watched > 3.5f)
            {
                watched = 0f;
                passWait = Random.Range(85f, 170f);
                Net.ToAll("HcLeviPass", w => { });
            }

            if (body == null)
            {
                return;
            }
            switch (mode)
            {
                case Mode.Den:
                    visitWait -= someone ? Tick : 0f;
                    if (best >= 0 && heats[best] >= NoticeAt)
                    {
                        Send(Mode.Hunt, best);
                    }
                    else if (visitWait <= 0f && someone)
                    {
                        visitWait = Random.Range(40f, 95f);
                        Send(Mode.Visit, -1, Random.Range(0f, 5.5f));
                    }
                    break;
                case Mode.Visit:
                    if (best >= 0 && heats[best] >= NoticeAt)
                    {
                        Send(Mode.Hunt, best);
                    }
                    else if (!body.Awake)
                    {
                        Send(Mode.Den, -1);
                    }
                    break;
                case Mode.Hunt:
                    if (best < 0 || heats[best] < 6f)
                    {
                        Send(Mode.Home, -1);
                        break;
                    }
                    if (target < 0 || (best != target && heats[best] > heats[target] + 12f))
                    {
                        target = best;
                    }
                    over = heats[target] >= TakeAt ? over + Tick : 0f;
                    float d = Vector3.Distance(body.Head, players[target].transform.position);
                    if (over > 0f && (d < 7.5f || over > 5f))
                    {
                        byte who = (byte)target;
                        Plugin.Log.LogInfo($"Halcyon interior: the one in the abyss took player {who}.");
                        Net.ToAll("HcLeviTake", w => w.WriteValueSafe(who));
                        System.Array.Clear(heats, 0, heats.Length);
                        over = 0f;
                        visitWait = Random.Range(60f, 110f);
                        StartCoroutine(HomeAfter(2.6f));
                        mode = Mode.Hunt;
                        busy = true;
                        break;
                    }
                    if (!busy)
                    {
                        Send(Mode.Hunt, target);
                    }
                    break;
                case Mode.Home:
                    if (best >= 0 && heats[best] >= NoticeAt)
                    {
                        Send(Mode.Hunt, best);
                    }
                    else if (!body.Awake)
                    {
                        Send(Mode.Den, -1);
                    }
                    break;
            }
        }

        private bool busy;

        private IEnumerator HomeAfter(float seconds)
        {
            yield return new WaitForSeconds(seconds);
            busy = false;
            Send(Mode.Home, -1);
        }

        /// <summary>Touching it, or moving right in front of its eyes. Standing still in front of it is still the way out.</summary>
        private bool Provoked(Vector3 at, float speed)
        {
            if (body == null || !body.Awake || busy || mode == Mode.Den || ModConfig.HalcyonLeviathanAggression.Value <= 0f)
            {
                return false;
            }
            var chest = at + Vector3.up * 1.3f;
            return body.Touches(chest, 2.1f) || (speed > 0.6f && body.Sees(chest, 8.5f));
        }

        private bool Sheltered(Vector3 at)
        {
            foreach (var s in shelters)
            {
                if (at.y < s.y + 9f && (new Vector2(s.x, s.z) - new Vector2(at.x, at.z)).sqrMagnitude < SafeRange * SafeRange)
                {
                    return true;
                }
            }
            return false;
        }

        private void Send(Mode m, int who, float lift = 0f)
        {
            if (busy)
            {
                return;
            }
            byte a = (byte)m, h = (byte)Mathf.Clamp(who >= 0 ? heats[who] * 2f : 0f, 0f, 255f), l = (byte)Mathf.Clamp(lift * 20f, 0f, 255f);
            sbyte t = (sbyte)who;
            Net.ToAll("HcLevi", w =>
            {
                w.WriteValueSafe(a);
                w.WriteValueSafe(t);
                w.WriteValueSafe(h);
                w.WriteValueSafe(l);
            });
        }

        // ------------------------------------------------------------------ testes

        public string DebugDo(string what)
        {
            if (Net.IsHost)
            {
                if (what == "visit")
                {
                    visitWait = 0f;
                    Send(Mode.Visit, -1, 3f);
                }
                else if (what == "pass")
                {
                    Net.ToAll("HcLeviPass", w => { });
                }
                else if (what == "bait" || what == "touch")
                {
                    StartCoroutine(Bait(what == "touch"));
                }
                else if (what == "hunt")
                {
                    heats[(int)PlayerWarp.Local.playerClientId] = 60f;
                }
            }
            string h = string.Join("/", heats.Select(x => x.ToString("0")));
            return $"levi: {mode} target {target} heat {heat:0} ({h}) head {(body != null ? body.Head.ToString("0.0") : "-")} awake {body?.Awake} left {body?.Left:0} water {waterY:0.0} window {(passer != null ? passer.Awake + " " + passer.Head.ToString("0.0") : "-")} next visit {visitWait:0}";
        }

        /// <summary>Drops this player in front of its mouth, or against its side, in the middle of a visit.</summary>
        private IEnumerator Bait(bool touch)
        {
            if (mode == Mode.Den)
            {
                visitWait = 60f;
                Send(Mode.Visit, -1, 3f);
            }
            for (float t = 0f; t < 30f && !(body.Awake && t > 7f && body.Head.y < waterY - 2f); t += Time.deltaTime)
            {
                yield return null;
            }
            var p = PlayerWarp.Local;
            var at = touch ? body.Middle + Vector3.up * 1.4f : body.Head + body.Forward * 6f - Vector3.up * 1.2f;
            PlayerWarp.WarpLocal(at, 0f, false, true);
            Plugin.Log.LogInfo($"Test: bait at {at}, its head {body.Head}, mode {mode}.");
            float begun = Time.time;
            while (Time.time - begun < 8f && !p.isPlayerDead && !taking)
            {
                yield return null;
            }
            Plugin.Log.LogInfo($"Test: bait: {(taking ? "taken" : p.isPlayerDead ? "dead" : "nothing")} after {Time.time - begun:0.0} s, mode {mode}, heat {heat:0}.");
        }

        public Vector3 DebugSpot(string what) => what == "window" && window != null ? window.position : abyss != null ? new Vector3(abyss.position.x, waterY, abyss.position.z) : Vector3.zero;
    }
}
