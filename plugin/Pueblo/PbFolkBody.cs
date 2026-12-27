using System.Linq;
using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;

namespace BowserMod.Pueblo
{
    /// <summary>The bodies on every machine, and what happens to the player of this one.</summary>
    internal sealed partial class PbFolk
    {
        private string Pick(Man m)
        {
            string job = m.Job;
            // the weapon hangs in the hand until they have seen somebody; raised means: it is about you
            bool fork = job == "hoe", arm = m.Tooled && !fork && (m.Face != -1 || job == "torch");
            string stand = fork ? "idle_hoe" : arm ? "idle_armed" : job == "cart" ? "cart" : job == "bucket" ? "carry" : "idle";
            switch (m.Act)
            {
                case Act.Stand: return stand;
                case Act.Go:
                    if (m.Speed < 0.25f || job == "cart" || job == "bucket")
                    {
                        return stand;
                    }
                    // a little apart, so that it does not go back and forth between the two
                    bool run = m.Speed > (m.Clip.StartsWith("dash") ? 2.3f : 2.9f);
                    return run ? fork ? "dash_hoe" : arm ? "dash_armed" : "dash" : fork ? "walk_hoe" : arm ? "walk_armed" : m.Id % 2 == 0 ? "walk" : "walk_b";
                case Act.Carry: return "carry";
                case Act.Cart: return "cart";
                case Act.Dig: return "dig";
                case Act.Neck: return "neck";
                case Act.Lie: return "down";
                case Act.Swing: return fork ? "hoe_a" : "axe";
                case Act.Swing2: return fork ? "hoe_b" : "axe";
                default: return Once.TryGetValue(m.Act, out var c) ? c : stand;
            }
        }

        private void Show(Man m, float dt, Vector3 cam, bool inside)
        {
            var t = m.Go.transform;
            if (!Net.IsHost)
            {
                m.Since += dt;
                float k = Mathf.Min(m.Since / gap, 1.25f);
                t.position = Vector3.LerpUnclamped(m.From, m.At, k);
                t.rotation = Quaternion.Euler(0f, Mathf.LerpAngle(m.FromYaw, m.Yaw, k), 0f);
            }
            var step = t.position - m.Was;
            step.y = 0f;
            m.Was = t.position;
            m.Speed = Mathf.Lerp(m.Speed, dt > 0f ? Mathf.Min(step.magnitude / dt, 9f) : 0f, 1f - Mathf.Exp(-dt * 9f));
            m.ActTime += dt;
            float far = (t.position - cam).magnitude;
            if (m.Act != m.Shown || m.Count != m.ShownCount)
            {
                bool door = (m.Act == Act.Gone) != (m.Shown == Act.Gone) && m.Met;
                m.Shown = m.Act;
                m.ShownCount = m.Count;
                m.ActTime = 0f;
                m.Struck = m.Thud = m.Swish = m.Still = false;
                m.Round = 0;
                if (door && !inside && far < 60f)
                {
                    moon.PlayAt("pb_door", t.position + Vector3.up, 3f, 40f, 0.8f, Random.Range(0.94f, 1.04f));
                }
                if (m.Act != Act.Gone)
                {
                    m.An.enabled = true;
                    Begin(m);
                }
            }
            m.Met = true;
            bool gone = m.Act == Act.Gone, seen = !gone && !inside && far < SeeFar, dead = m.Act == Act.Die || m.Act == Act.DieDown;
            if (seen != m.Seen)
            {
                m.Seen = seen;
                m.Skin.enabled = seen;
            }
            bool shadow = far < ShadowFar;
            if (shadow != m.Shadow)
            {
                m.Shadow = shadow;
                m.Skin.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
            bool solid = !gone && !dead;
            if (m.Box.enabled != solid)
            {
                m.Box.enabled = solid;
                m.Dot.gameObject.SetActive(solid);
            }
            Hold(m, dt, cam, inside, gone);
            if (gone || m.Still)
            {
                return;
            }
            string clip = Pick(m);
            var move = Move.All[clip];
            if (clip != m.Clip)
            {
                m.An.CrossFade(clip, m.Clip == "" ? 0f : clip.StartsWith("hit") || clip == "blow_a" ? 0.07f : clip == "axe" || clip == "catch" ? 0.12f : 0.22f);
                m.Clip = clip;
            }
            var state = m.An[clip];
            if (!move.Loops)
            {
                state.speed = 0f;
                state.time = Mathf.Min(m.ActTime, move.Seconds);
                if (dead && m.ActTime > move.Seconds + 0.6f)
                {
                    // nothing moves here any more
                    m.An.enabled = false;
                    m.Still = true;
                }
            }
            else
            {
                state.speed = move.Speed > 0.3f ? Mathf.Clamp(m.Speed / (move.Speed * Size), 0f, 2.1f) : 1f;
            }
            if (far > 60f || inside)
            {
                return;
            }
            Sounds(m, clip, state);
            // the ground under the feet: what they walk on is only roughly the ground that is seen
            if ((m.LiftWait -= dt) <= 0f)
            {
                m.LiftWait = 0.12f;
                m.LiftTo = m.Act != Act.Climb && Physics.Raycast(t.position + Vector3.up * 0.9f, Vector3.down, out var h, 1.8f, Walls, QueryTriggerInteraction.Ignore) ? h.point.y - t.position.y : 0f;
            }
            m.Lift = Mathf.Lerp(m.Lift, m.LiftTo, 1f - Mathf.Exp(-dt * 12f));
            m.Body.localPosition = new Vector3(0f, m.Lift, 0f);
            if (m.Face >= 0 && m.Face < All.Length && m.Skin.isVisible && (m.Act == Act.Go || m.Act == Act.Stand))
            {
                // the eyes stay on whom they are after
                var to = All[m.Face].gameplayCamera.transform.position - m.Head.position;
                Quaternion.FromToRotation(t.forward, to.normalized).ToAngleAxis(out float angle, out var axis);
                angle = angle > 180f ? angle - 360f : angle;
                if (Mathf.Abs(angle) > 1f && Mathf.Abs(angle) < 110f)
                {
                    var half = Quaternion.AngleAxis(Mathf.Clamp(angle, -50f, 50f) * 0.5f, axis);
                    m.Neck.rotation = half * m.Neck.rotation;
                    m.Head.rotation = half * m.Head.rotation;
                }
            }
        }

        // ------------------------------------------------------------------ what they hold

        private void Hold(Man m, float dt, Vector3 cam, bool inside, bool gone)
        {
            if (m.Hand != m.ShownHand)
            {
                var old = m.ShownHand == 0 ? null : m.Gears[m.ShownHand - 1];
                var now = m.Held;
                m.ShownHand = m.Hand;
                if (old != null && old != now && old.T.parent == m.Palm)
                {
                    if (now == null && !gone)
                    {
                        LayDown(m, old);
                    }
                    else
                    {
                        old.Out = false;
                    }
                }
                if (now != null)
                {
                    now.Falling = null;
                    now.Out = true;
                    now.T.SetParent(m.Palm, false);
                    now.T.localPosition = Vector3.zero;
                    now.T.localRotation = Quaternion.identity;
                    now.T.localScale = Vector3.one;
                }
            }
            for (int i = 0; i < 2; i++)
            {
                var g = m.Gears[i];
                if (g == null || (i == 1 && g == m.Gears[0]))
                {
                    continue;
                }
                bool inHand = g.T.parent == m.Palm;
                bool look = g.Out && !inside && !(inHand && gone) && (g.T.position - cam).sqrMagnitude < SeeFar * SeeFar;
                if (g.Look.enabled != look)
                {
                    g.Look.enabled = look;
                }
                if (g.Flame != null && g.Flame.activeSelf != (look && inHand))
                {
                    g.Flame.SetActive(look && inHand);
                }
                if (g.Falling.HasValue)
                {
                    Fall(g, dt);
                }
            }
        }

        private void LayDown(Man m, Gear g)
        {
            g.T.SetParent(transform, true);
            var at = g.T.position;
            if (Physics.Raycast(at + Vector3.up * 0.6f, Vector3.down, out var h, 5f, Walls, QueryTriggerInteraction.Ignore))
            {
                at = h.point;
            }
            // a cart stays as it stood, a bucket stands, the rest lies down flat
            g.Falling = g.Kind == "cart" ? (Vector3?)null : at + Vector3.up * (g.Kind == "bucket" ? 0.02f : 0.05f);
            if (g.Kind == "bucket")
            {
                moon.PlayAt("pb_bucket", at, 2f, 22f, 0.8f, 1.1f);
            }
        }

        private static void Fall(Gear g, float dt)
        {
            float down = g.Look.bounds.min.y - g.Falling.Value.y;
            g.T.position += Vector3.down * Mathf.Clamp(down, -4f * dt, 5f * dt);
            var axis = g.T.TransformDirection(g.Long);
            var flat = g.Kind == "bucket" ? Quaternion.FromToRotation(axis, Vector3.up) : Quaternion.FromToRotation(axis, Vector3.ProjectOnPlane(axis, Vector3.up).normalized);
            g.T.rotation = Quaternion.Slerp(Quaternion.identity, flat, 1f - Mathf.Exp(-dt * 9f)) * g.T.rotation;
            if (Mathf.Abs(down) < 0.02f && Quaternion.Angle(flat, Quaternion.identity) < 2f)
            {
                g.Falling = null;
            }
        }

        /// <summary>Only the three torches nearest to the eye throw light, and none of them shadows: cheap, and nobody sees the difference.</summary>
        private void Lights(float dt, Vector3 cam, bool inside)
        {
            if (torches.Count == 0 || (lightLeft -= dt) > 0f)
            {
                return;
            }
            lightLeft = 0.4f;
            int n = 0;
            foreach (var g in torches.OrderBy(g => (g.T.position - cam).sqrMagnitude))
            {
                bool on = !inside && g.Flame.activeInHierarchy && n < 3 && (g.T.position - cam).sqrMagnitude < 55f * 55f;
                n += on ? 1 : 0;
                if (g.Light.enabled != on)
                {
                    g.Light.enabled = on;
                }
            }
        }

        // ------------------------------------------------------------------ what is heard of them

        private void Voice(Man m, string what, float volume = 1f)
        {
            var c = moon.Clip("pb_v" + m.Who.Voice + "_" + what);
            if (c != null)
            {
                m.Mouth.Stop();
                m.Mouth.clip = c;
                m.Mouth.pitch = m.Who.Pitch * Random.Range(0.97f, 1.03f);
                m.Mouth.volume = volume * 0.9f;
                m.Mouth.Play();
            }
        }

        private void Begin(Man m)
        {
            switch (m.Act)
            {
                case Act.Find: Voice(m, "spot"); break;
                case Act.Threat: Voice(m, "threat"); break;
                case Act.Swing:
                case Act.Swing2: Voice(m, "swing"); break;
                case Act.Neck: Voice(m, "grab"); break;
                case Act.Throw: Voice(m, "choke"); break;
                case Act.Hurt: Voice(m, "hurt1"); break;
                case Act.Hurt2: Voice(m, "hurt2"); break;
                case Act.Off:
                case Act.Blow: Voice(m, "hurt3"); break;
                case Act.Rise: Voice(m, "wake"); break;
                case Act.Die:
                case Act.DieDown: Voice(m, "die"); break;
            }
            m.Talk = Mathf.Max(m.Talk, 3f);
        }

        private void Sounds(Man m, string clip, AnimationState state)
        {
            var at = m.Go.transform.position;
            float t = m.ActTime;
            if (!m.Thud)
            {
                float when = clip == "neck_off" ? 1.25f : clip == "blow_a" ? 0.72f : clip == "die" ? 1.72f : clip == "bucket" ? 1.9f : clip == "climb" ? 2.35f : 99f;
                if (t > when)
                {
                    m.Thud = true;
                    moon.PlayAt(clip == "bucket" ? "pb_bucket" : "pb_thud", at, 2.5f, 26f, 0.9f, Random.Range(0.92f, 1.08f));
                }
            }
            if (!m.Swish && (m.Act == Act.Swing || m.Act == Act.Swing2) && t > (clip == "axe" ? 0.45f : 0.8f))
            {
                m.Swish = true;
                moon.PlayAt("pb_swish", at + Vector3.up * 1.6f, 2f, 18f, 0.9f, Random.Range(0.9f, 1.1f));
            }
            if (clip == "dig")
            {
                int round = Mathf.FloorToInt(state.time / state.length + 0.68f);
                if (round != m.Round)
                {
                    m.Round = round;
                    moon.PlayAt("pb_dig", at + m.Go.transform.forward * 0.8f, 2f, 24f, 0.8f, Random.Range(0.92f, 1.08f));
                }
            }
            m.Talk -= Time.deltaTime;
            if (m.Talk <= 0f && !m.Mouth.isPlaying && m.Face > -2 && (m.Act == Act.Go || m.Act == Act.Stand || m.Act == Act.Dig || m.Act == Act.Carry || m.Act == Act.Cart))
            {
                bool angry = m.Face >= 0;
                m.Talk = angry ? Random.Range(5f, 12f) : Random.Range(12f, 32f);
                if (!angry || m.Who.Temper != Temper.Silent)
                {
                    Voice(m, angry ? Random.value < 0.6f ? "threat" : "spot" : "breath", angry ? 1f : 0.7f);
                }
            }
        }

        // ------------------------------------------------------------------ the player of this machine

        private static float Harm => Mathf.Clamp(ModConfig.PuebloGanadoDamage.Value, 0f, 5f);

        private void Local(float dt)
        {
            var me = PlayerWarp.Local;
            if (me == null)
            {
                return;
            }
            if (holder != null)
            {
                Gripped(me, dt);
                return;
            }
            if (me.isPlayerDead || !me.isPlayerControlled || me.isInsideFactory || me.isInHangarShipRoom || me.inVehicleAnimation)
            {
                return;
            }
            var at = me.transform.position;
            foreach (var m in men)
            {
                if (m.Struck || !m.Known || (m.Act != Act.Swing && m.Act != Act.Swing2 && m.Act != Act.Catch))
                {
                    continue;
                }
                var to = at - m.Go.transform.position;
                float dy = to.y;
                to.y = 0f;
                float d = to.magnitude;
                bool ahead = d < 0.6f || Vector3.Angle(m.Go.transform.forward, to) < 50f;
                if (d > 3.4f || Mathf.Abs(dy) > 2f || !ahead)
                {
                    continue;
                }
                if (m.Act == Act.Catch)
                {
                    if (m.ActTime < 0.42f || m.ActTime > 0.95f || d > 1.55f || Between(m, me))
                    {
                        continue;
                    }
                    m.Struck = true;
                    if (Mario.MarioPlayer.IsLocalMario(me) || Leon.LeonPlayer.IsLocalLeon(me) || me.isClimbingLadder || me.inSpecialInteractAnimation)
                    {
                        // not somebody one gets by the neck: they are shoved
                        me.externalForceAutoFade += to.normalized * 9f + Vector3.up * 4f;
                        me.DamagePlayer(Mathf.RoundToInt(10 * Harm), true, true, CauseOfDeath.Mauling);
                        continue;
                    }
                    Take(m, me);
                    return;
                }
                string clip = Pick(m);
                var b = Blows[clip == "axe" ? "axe/" + (m.Job == "hatchet" || m.Job == "torch" ? m.Job : "sickle") : clip];
                if (m.ActTime < b.from || m.ActTime > b.to || d > b.reach || Between(m, me))
                {
                    continue;
                }
                m.Struck = true;
                me.externalForceAutoFade += to.normalized * 5f;
                me.DamagePlayer(Mathf.RoundToInt(b.hurt * Harm), true, true, m.Job == "torch" ? CauseOfDeath.Burning : CauseOfDeath.Stabbing, 0, false, to.normalized * 6f);
            }
        }

        private static bool Between(Man m, PlayerControllerB me) => Physics.Linecast(m.Go.transform.position + Vector3.up * 1.5f, me.transform.position + Vector3.up * 1.4f, Walls, QueryTriggerInteraction.Ignore);

        private void Take(Man m, PlayerControllerB me)
        {
            holder = m;
            confirmed = false;
            held = fight = 0f;
            choke = 0.5f;
            heldAt = me.transform.position;
            me.inSpecialInteractAnimation = true;
            HUDManager.Instance.ShakeCamera(ScreenShakeType.Big);
            StartOfRound.Instance.fearLevel = Mathf.Max(StartOfRound.Instance.fearLevel, 0.9f);
            byte id = (byte)m.Id;
            sbyte who = (sbyte)me.playerClientId;
            Net.ToHost("PbFolkGrab", w =>
            {
                w.WriteValueSafe(id);
                w.WriteValueSafe(who);
            });
        }

        private void LetGo(bool tell, bool fought = false)
        {
            if (holder == null)
            {
                return;
            }
            byte id = (byte)holder.Id;
            holder = null;
            var me = PlayerWarp.Local;
            if (me == null)
            {
                return;
            }
            me.inSpecialInteractAnimation = false;
            me.fallValue = me.fallValueUncapped = 0f;
            sbyte who = (sbyte)me.playerClientId;
            if (tell)
            {
                Net.ToHost("PbFolkFree", w =>
                {
                    w.WriteValueSafe(id);
                    w.WriteValueSafe(who);
                    w.WriteValueSafe(fought);
                });
            }
        }

        private void Gripped(PlayerControllerB me, float dt)
        {
            var m = holder;
            held += dt;
            bool mine = m.Victim == (sbyte)me.playerClientId;
            confirmed |= mine;
            if (me.isPlayerDead || !me.isPlayerControlled || (me.transform.position - heldAt).sqrMagnitude > 25f)
            {
                // dead, or something stronger took them away: the ship's teleporter
                LetGo(true);
                return;
            }
            if (confirmed ? !mine : held > 1.2f)
            {
                LetGo(false);
                return;
            }
            var ahead = m.Go.transform.forward;
            if (m.Act == Act.Throw && m.ActTime > 0.98f)
            {
                LetGo(true);
                me.externalForceAutoFade += ahead * 17f + Vector3.up * 9f;
                me.DamagePlayer(Mathf.RoundToInt(20 * Harm), true, true, CauseOfDeath.Bludgeoning, 0, false, ahead * 9f);
                return;
            }
            bool on = me.thisController.enabled;
            me.thisController.enabled = false;
            var to = m.Go.transform.position + ahead * 0.92f + Vector3.up * 0.08f;
            me.transform.position = Vector3.Lerp(me.transform.position, to, 1f - Mathf.Exp(-dt * 14f));
            me.transform.rotation = Quaternion.Slerp(me.transform.rotation, Quaternion.LookRotation(-ahead), 1f - Mathf.Exp(-dt * 9f));
            me.thisController.enabled = on;
            me.fallValue = me.fallValueUncapped = 0f;
            heldAt = me.transform.position;
            if (m.Act == Act.Throw)
            {
                return;
            }
            if ((choke -= dt) <= 0f)
            {
                choke = 0.5f;
                me.DamagePlayer(Mathf.RoundToInt(4 * Harm), held < 1f, true, CauseOfDeath.Strangulation);
                if (me.isPlayerDead)
                {
                    LetGo(true);
                    return;
                }
            }
            Hints.Key("Break free : [Tap E]");
            var key = IngamePlayerSettings.Instance.playerInput.actions.FindAction("Interact");
            if (key == null || me.isTypingChat || me.quickMenuManager.isMenuOpen)
            {
                return;
            }
            float before = fight;
            fight = Mathf.Max(0f, fight + (key.WasPressedThisFrame() ? 0.12f : 0f) + (key.IsPressed() ? 0.16f : -0.05f) * dt);
            if (Mathf.FloorToInt(fight * 4f) > Mathf.FloorToInt(before * 4f))
            {
                HUDManager.Instance.ShakeCamera(ScreenShakeType.Small);
            }
            if (fight >= 1f)
            {
                LetGo(true, true);
                me.externalForceAutoFade += ahead * 6f;
            }
        }
    }
}
