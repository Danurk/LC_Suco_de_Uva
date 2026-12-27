using System.Linq;
using BowserMod.Assets;
using BowserMod.Company;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace BowserMod.Pyre
{
    /// <summary>What Solitude does to the player of this copy: caught, dragged, swallowed, and out again.</summary>
    internal sealed partial class PySol
    {
        /// <summary>A layer the game has no use for: whoever is swallowed sees nothing but what is on it.</summary>
        private const int BellyLayer = 17;

        private Transform bellyRoot, relicAt;
        private Renderer bellyGlow;
        private HDAdditionalLightData[] bellyLights;
        private float[] bellyFull;
        private GameObject relicModel;
        private AudioSource bellySound, ownVoice;

        private bool judged, held, inside, allow, broke, tookRelic, forcedToday, asked;
        private float takenAt, insideAt, fight, screamAt, autoAt, spokeAt, kickAt, relicHeld, forceHeld, enterAt, bellyYaw;
        private int mask = -1;
        private Vector3 takenFrom;
        private Vector3? heldAt;
        private Camera seeing;

        public static bool LocalHeld => Instance != null && Instance.held;

        public static bool LocalInside => Instance != null && Instance.inside;

        /// <summary>Swallowed by it, or in its hands.</summary>
        public static bool Has(PlayerControllerB p) => Instance != null && p != null && Instance.victim >= 0 && Instance.victim == Id(p);

        /// <summary>In there nothing else can hurt anybody. When the ship leaves without them, that counts.</summary>
        public static bool Shields(PlayerControllerB p) => Instance != null && Instance.held && !Instance.allow && p == Me && StartOfRound.Instance != null && !StartOfRound.Instance.shipIsLeaving
            && (Instance.state == Is.Drag || Instance.state == Is.Gulp || Instance.state == Is.Full || Instance.state == Is.Spit);

        private void BellySetup()
        {
            bellyRoot.SetParent(transform, false);
            relicAt = bellyRoot.Find("Relic");
            bellyGlow = bellyRoot.GetComponentsInChildren<Renderer>(true).First(r => r.name == "BellyGlow");
            bellyLights = bellyRoot.GetComponentsInChildren<HDAdditionalLightData>(true);
            bellyFull = bellyLights.Select(l => l.lightDimmer).ToArray();
            foreach (var l in bellyLights)
            {
                l.GetComponent<Light>().shadows = LightShadows.None;
            }
            if (PenanceBell.Look != null)
            {
                relicModel = PenanceBell.Look.Spawn(Vector3.zero, Quaternion.identity, 1f, relicAt);
                relicModel.transform.localPosition = new Vector3(0f, -0.12f, 0.04f);
                relicModel.transform.localRotation = Quaternion.Euler(34f, 20f, 24f);
                relicModel.transform.localScale = Vector3.one * 1.35f;
            }
            foreach (var t in bellyRoot.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = BellyLayer;
            }
            foreach (var r in bellyRoot.GetComponentsInChildren<Renderer>(true))
            {
                // it travels with the eyes in it: without this the game would smear it as if one ran past it
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                foreach (var m in r.sharedMaterials)
                {
                    m?.SetShaderPassEnabled("MotionVectors", true);
                }
                if (r.name == "BellyBones")
                {
                    block.SetColor("_BaseColor", new Color(0.50f, 0.36f, 0.25f));
                    r.SetPropertyBlock(block);
                    block.Clear();
                }
            }
            bellyRoot.gameObject.SetActive(false);
            bellySound = Own("so_belly", true);
            ownVoice = Own(null, false);
        }

        /// <summary>Heard as it is, while everything outside is dull.</summary>
        private AudioSource Own(string clip, bool loop)
        {
            var g = new GameObject("Py.Inside");
            g.transform.SetParent(transform, false);
            var s = ModAudio.AddSource(g, 1f, 5f);
            s.spatialBlend = 0f;
            s.bypassListenerEffects = true;
            s.clip = clip != null ? hell.Clip(clip) : null;
            s.loop = loop;
            return s;
        }

        private static bool NobodyComes => !All.Any(p => p != Me && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory);

        private static bool Whole(PlayerControllerB p) => p != null && p.isPlayerControlled && !p.isPlayerDead && p.isInsideFactory && !p.inSpecialInteractAnimation && p.inAnimationWithEnemy == null && !Vesper.VpPatients.LocalTied;

        /// <summary>The hands arrive. Whether they close on anybody is decided where that somebody plays.</summary>
        private void Judge()
        {
            if (state != Is.Reach || judged || Time.time - stateAt < ReachTime)
            {
                return;
            }
            judged = true;
            var p = Me;
            float d = (Chest(p) - aim).magnitude;
            if (d < 6f && viewing)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            }
            if (d > CatchReach || held || !Whole(p) || !Clear(chest, Chest(p)))
            {
                return;
            }
            if (TooStrong(p))
            {
                return;
            }
            Tell(Ask.Caught);
        }

        /// <summary>Mario and Leon do not let themselves be put into a mouth: they are struck and thrown.</summary>
        private bool TooStrong(PlayerControllerB p)
        {
            if (!Mario.MarioPlayer.IsLocalMario(p) && !Leon.LeonPlayer.IsLocalLeon(p))
            {
                return false;
            }
            var push = Flat(p.transform.position - pos).normalized * 9f + Vector3.up * 6f;
            p.DamagePlayer(35, true, true, CauseOfDeath.Bludgeoning, 0, false, push);
            p.externalForceAutoFade += push;
            return true;
        }

        private void TakenLocal()
        {
            var p = Me;
            if (p.isPlayerDead || held)
            {
                return;
            }
            held = true;
            broke = tookRelic = asked = false;
            fight = 0f;
            takenAt = Time.time;
            takenFrom = p.transform.position;
            heldAt = null;
            if (p.isCrouching)
            {
                p.Crouch(false);
            }
            p.inSpecialInteractAnimation = true;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            p.JumpToFearLevel(1f);
        }

        private void LocalEnter(Is s)
        {
            if (!held)
            {
                return;
            }
            if (s == Is.Gulp)
            {
                ScreenFade.To(1f, 0.55f);
            }
            else if (s == Is.Full)
            {
                Inside(true);
            }
            else if (s == Is.Spit)
            {
                ScreenFade.To(1f, 0.35f);
            }
        }

        private void Inside(bool on)
        {
            if (inside == on)
            {
                return;
            }
            inside = on;
            if (on)
            {
                seeing = Me.gameplayCamera;
                mask = seeing.cullingMask;
                seeing.cullingMask = 1 << BellyLayer;
                insideAt = Time.time;
                bellyYaw = yaw;
                relicHeld = forceHeld = 0f;
                autoAt = Time.time + 1.4f;
                spokeAt = -99f;
                bellySound.volume = 0f;
                bellySound.Play();
                ScreenFade.To(0f, 1.8f);
            }
            else
            {
                if (seeing != null)
                {
                    seeing.cullingMask = mask;
                }
                seeing = null;
                bellySound.Stop();
            }
            bellyRoot.gameObject.SetActive(on);
        }

        /// <summary>Out again, wherever that is: where it was spat out, or on the ground below.</summary>
        private void Freed(Vector3? where, bool mine = true)
        {
            if (!mine || !held)
            {
                return;
            }
            held = false;
            Inside(false);
            ScreenFade.To(0f, 0.7f);
            var p = Me;
            if (p == null)
            {
                return;
            }
            p.inSpecialInteractAnimation = false;
            p.fallValue = p.fallValueUncapped = 0f;
            if (p.isPlayerDead)
            {
                return;
            }
            var to = p.transform.position;
            if (where.HasValue)
            {
                to = where.Value;
            }
            else if (Physics.Raycast(to + Vector3.up * 1.2f, Vector3.down, out var hit, 7f, Walls, QueryTriggerInteraction.Ignore))
            {
                to = hit.point;
            }
            else if (UnityEngine.AI.NavMesh.SamplePosition(to, out var n, 6f, UnityEngine.AI.NavMesh.AllAreas))
            {
                to = n.position;
            }
            p.TeleportPlayer(to + Vector3.up * 0.06f);
            p.thisController.enabled = true;
            if (where.HasValue)
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            }
        }

        private void Digested()
        {
            var p = Me;
            if (!held || p.isPlayerDead)
            {
                return;
            }
            Plugin.Log.LogInfo("Solitude: this player was not found in time.");
            allow = true;
            try
            {
                p.KillPlayer(Vector3.zero, false, CauseOfDeath.Suffocation);
            }
            finally
            {
                allow = false;
            }
            // (whoever cannot die is not left in there)
            if (held && !p.isPlayerDead)
            {
                Freed(null);
            }
        }

        // ------------------------------------------------------------------ every frame

        private bool turningNow;

        private void LocalFrame(float dt)
        {
            var p = Me;
            if (!held)
            {
                if (state != Is.Away)
                {
                    Passage(p);
                    Wheel(p);
                }
                return;
            }
            if (p.isPlayerDead || !p.isPlayerControlled)
            {
                Freed(null);
                return;
            }
            if (heldAt.HasValue && (p.transform.position - heldAt.Value).sqrMagnitude > 49f)
            {
                // something stronger took them away: the ship's teleporter
                var there = p.transform.position;
                held = false;
                Inside(false);
                ScreenFade.To(0f, 0.7f);
                p.inSpecialInteractAnimation = false;
                p.fallValue = p.fallValueUncapped = 0f;
                Plugin.Log.LogInfo($"Solitude: this player was teleported out of it to {there}.");
                Tell(Ask.Gone);
                return;
            }
            if (victim != Id(p) || state == Is.Away)
            {
                Freed(null);
                return;
            }
            var to = Vector3.Lerp(takenFrom, Held, Mathf.Clamp01((Time.time - takenAt) / 0.22f));
            bool cc = p.thisController.enabled;
            p.thisController.enabled = false;
            p.transform.position = to;
            p.thisController.enabled = cc;
            p.fallValue = p.fallValueUncapped = 0f;
            p.inSpecialInteractAnimation = true;
            heldAt = to;
            if (state == Is.Drag)
            {
                var d = Flat(MouthGoal - to);
                if (d.sqrMagnitude > 0.2f)
                {
                    p.transform.rotation = Quaternion.Slerp(p.transform.rotation, Quaternion.LookRotation(d), 1f - Mathf.Exp(-dt * 3.2f));
                }
                Struggle(p, dt);
            }
            if (inside)
            {
                Sit(p, dt);
            }
        }

        private static UnityEngine.InputSystem.InputAction Key(string name) => IngamePlayerSettings.Instance.playerInput.actions.FindAction(name);

        private static bool Free(PlayerControllerB p) => !p.isTypingChat && !p.quickMenuManager.isMenuOpen;

        private void Struggle(PlayerControllerB p, float dt)
        {
            if (broke)
            {
                return;
            }
            World.Hints.Key("Break free : [Tap E]");
            var key = Key("Interact");
            if (key == null || !Free(p))
            {
                return;
            }
            float taps = (solo ? 9f : 14f) * Mathf.Clamp(ModConfig.PyreSolitudeGrip.Value, 0.2f, 5f), was = fight;
            fight = Mathf.Max(0f, fight + ((key.WasPressedThisFrame() ? 1f : 0f) + (key.IsPressed() ? 1.6f : -0.8f) * dt) / taps);
            if (Mathf.FloorToInt(fight * 5f) > Mathf.FloorToInt(was * 5f))
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                Play("so_creak3", p.transform.position + Vector3.up, 2f, 16f, 0.9f, 1.1f);
            }
            if (fight >= 1f)
            {
                broke = true;
                Tell(Ask.Broke);
            }
        }

        /// <summary>Whoever walks into the dark passage walks into its mouth.</summary>
        private void Passage(PlayerControllerB p)
        {
            if (!posed || arch < 0.85f || state != Is.Arch && state != Is.Wind || Time.time < enterAt || !Whole(p))
            {
                return;
            }
            var v = Quaternion.Inverse(FootTurn) * (p.transform.position - foot);
            if (Mathf.Abs(v.x) > 1.15f || v.z > 0.40f || v.z < -0.9f || Mathf.Abs(v.y) > 1.6f)
            {
                return;
            }
            enterAt = Time.time + 1.5f;
            if (!TooStrong(p))
            {
                Tell(Ask.Entered);
            }
        }

        private void Wheel(PlayerControllerB p)
        {
            bool now = state == Is.Full && wheel.interactable && p.hoveringOverTrigger == wheel && p.isHoldingInteract && !p.isPlayerDead;
            if (now != turningNow)
            {
                turningNow = now;
                Tell(now ? Ask.WheelOn : Ask.WheelOff);
            }
        }

        // ------------------------------------------------------------------ in there

        private void Sit(PlayerControllerB p, float dt)
        {
            float now = Time.time, t = now - insideAt, u = Mathf.Clamp01(t / Mathf.Max(20f, ModConfig.PyreSolitudeSeconds.Value));
            if (seeing != null)
            {
                seeing.cullingMask = 1 << BellyLayer;
            }
            // the game's own fear smears the whole picture for ten seconds and more: that was for the hands, in here one has to see
            StartOfRound.Instance.fearLevel = Mathf.Min(StartOfRound.Instance.fearLevel, 0.35f);
            // it walks, it breathes, and slowly it closes in
            float beat = Mathf.Repeat(bellySound.time, 1.5f), heart = Mathf.Exp(-beat * 5f) + 0.6f * Mathf.Exp(-Mathf.Abs(beat - 0.34f) * 7f);
            // (its turns are not felt: things would slip out of one's hands. A slow roll is enough)
            float turn = bellyYaw + 7f * Mathf.Sin(t * 0.33f);
            float size = Mathf.Lerp(1f, 0.70f, u * u) * (1f - 0.012f * heart);
            bellyRoot.localScale = new Vector3(size, Mathf.Lerp(1f, 0.85f, u * u), size);
            bellyRoot.rotation = Quaternion.Euler(3.5f * Mathf.Sin(now * 0.8f) * Mathf.Clamp01(speed), turn, 4f * Mathf.Sin(now * 1.1f) * Mathf.Clamp01(speed));
            bellyRoot.position = p.gameplayCamera.transform.position - bellyRoot.rotation * new Vector3(0.10f * Mathf.Sin(now * 0.45f), 2.25f * bellyRoot.localScale.y + 0.05f * Mathf.Sin(now * 1.6f), 0.08f * Mathf.Sin(now * 0.6f));
            for (int i = 0; i < bellyLights.Length; i++)
            {
                bellyLights[i].lightDimmer = bellyFull[i] * Mathf.Lerp(Lit, Lit * 0.4f, u) * (0.88f + 0.12f * heart);
            }
            glowIn = Mathf.MoveTowards(glowIn, turning >= 0 ? 0.6f + 1.2f * turned : 0.03f, dt * 1.5f);
            block.SetColor(Emissive, Coal * glowIn);
            bellyGlow.SetPropertyBlock(block);
            bellySound.volume = Mathf.MoveTowards(bellySound.volume, 0.75f * PyHell.Loudness, dt * 0.6f);
            bellySound.pitch = 1f + 0.22f * u;
            var ear = HUDManager.Instance.audioListenerLowPass;
            ear.enabled = true;
            ear.cutoffFrequency = Mathf.Lerp(ear.cutoffFrequency, 560f, 1f - Mathf.Exp(-dt * 12f));

            Speak(p, now);
            var key = Key("Interact");
            if (key == null || !Free(p) || t < 1f || asked)
            {
                return;
            }
            bool relic = relicLeft && !tookRelic && relicModel != null;
            relicModel?.SetActive(relic);
            bool looks = relic && Vector3.Angle(p.gameplayCamera.transform.forward, relicAt.position + Vector3.up * 0.06f - p.gameplayCamera.transform.position) < 24f;
            relicHeld = looks && key.IsPressed() ? relicHeld + dt : 0f;
            bool alone = !forcedToday && NobodyComes;
            forceHeld = alone && !looks && key.IsPressed() ? forceHeld + dt : 0f;
            if (looks)
            {
                World.Hints.Key("Pull it out : [Hold E]");
                Turn(relicHeld, 2.4f);
                if (relicHeld > 2.4f)
                {
                    tookRelic = true;
                    ownVoice.PlayOneShot(hell.Clip("so_relic"), PyHell.Loudness);
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
                    World.Hints.Note("Get out alive, and it is yours.");
                    Tell(Ask.Relic);
                }
            }
            else if (alone)
            {
                World.Hints.Key("Force the way out, lose what you carry : [Hold E]");
                Turn(forceHeld, 7f);
                if (forceHeld > 0f && Mathf.FloorToInt(forceHeld / 1.2f) > Mathf.FloorToInt((forceHeld - dt) / 1.2f))
                {
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                    Tell(Ask.Thump);
                }
                if (forceHeld > 7f)
                {
                    forcedToday = asked = true;
                    // (the lamp in the slot for tools stays: alone in there without any light would only be a slower end)
                    for (int i = 0; i < p.ItemSlots.Length; i++)
                    {
                        if (p.ItemSlots[i] != null)
                        {
                            PyChoir.Take(p, i);
                        }
                    }
                    Tell(Ask.Forced);
                }
            }
            else
            {
                World.Hints.Key("Kick : [E]");
                if (key.WasPressedThisFrame() && now > kickAt)
                {
                    kickAt = now + 0.7f;
                    ownVoice.PlayOneShot(hell.Clip("so_thump1"), PyHell.Loudness * 0.8f);
                    HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
                    Tell(Ask.Thump);
                }
            }
        }

        private float glowIn;

        /// <summary>How much of the light it was built with is left in there (a field, so that a test can try others).</summary>
        internal static float Lit = 0.15f;

        /// <summary>The game's own ring that fills while one holds a key.</summary>
        private static void Turn(float held, float of)
        {
            var hud = HUDManager.Instance;
            if (held <= 0f)
            {
                return;
            }
            hud.holdInteractionFillAmount.fillAmount = Mathf.Clamp01(held / of);
            hud.holdInteractionCanvasGroup.alpha = 1f;
        }

        /// <summary>One's real voice goes out by itself. For whoever would rather not scream at home, their character does it: by itself now and then, or on a key.</summary>
        private void Speak(PlayerControllerB p, float now)
        {
            var comms = StartOfRound.Instance.voiceChatModule;
            var me = comms != null && !string.IsNullOrEmpty(comms.LocalPlayerName) ? comms.FindPlayer(comms.LocalPlayerName) : null;
            if (me != null && me.IsSpeaking && me.Amplitude > 0.006f && !comms.IsMuted)
            {
                spokeAt = now;
            }
            World.Hints.Key("Scream : [LMB]");
            var key = Key("ActivateItem");
            bool pressed = key != null && key.WasPressedThisFrame() && Free(p);
            bool itself = ModConfig.PyreSolitudeScreams.Value && now > autoAt && now - spokeAt > 5f;
            if (now < screamAt || !pressed && !itself)
            {
                return;
            }
            screamAt = now + 1.9f;
            autoAt = now + Random.Range(6.5f, 11f);
            Tell(Ask.Scream, now - insideAt < 4f ? 4 : Random.Range(1, 5));
        }

        private void Scream(int who, int which, bool mine)
        {
            string clip = "so_scream_" + (who % 2 == 0 ? "a" : "b") + Mathf.Clamp(which, 1, 4);
            thumpAt = Time.time;
            if (mine)
            {
                if (inside)
                {
                    ownVoice.PlayOneShot(hell.Clip(clip), 0.62f * PyHell.Loudness);
                }
                return;
            }
            Play(clip, chest, 5f, 48f, 1f, Random.Range(0.95f, 1.05f) + 0.05f * (who / 2));
        }

        private string LocalDebug() => $"me held {held} inside {inside} belly {bellyYaw:0} fight {fight:0.00} relic {tookRelic} fear {StartOfRound.Instance.fearLevel:0.00} mask {(Me != null ? Me.gameplayCamera.cullingMask : 0):X} spoke {Time.time - spokeAt:0} s ago";
    }
}
