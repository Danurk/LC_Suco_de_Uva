using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Everything the mod writes on the screen goes through here. In real play there are no popups at all (they are for
    /// tests only); keys of transformations and items stand in white at the top right, under the game's own lines and in
    /// the same type, and so do the few short answers a player needs ("Leon's hands are full").
    /// </summary>
    public sealed class Hints : MonoBehaviour
    {
        /// <summary>The popups are on during the quick check, or when the config asks for them.</summary>
        public static bool Testing => TestTour.Running || ModConfig.HintPopups.Value;

        private static readonly List<string> asked = new List<string>(), shown = new List<string>();
        private static readonly List<(string text, float until)> notes = new List<(string, float)>();
        private readonly List<TextMeshProUGUI> lines = new List<TextMeshProUGUI>();
        private static string[] mario, leon, suit;
        private int under = -1;

        public static void Create(GameObject on) => on.AddComponent<Hints>();

        /// <summary>A popup that explains something: only while testing.</summary>
        public static void Tip(string title, string text, bool isWarning = false)
        {
            if (Testing && HUDManager.Instance != null)
            {
                HUDManager.Instance.DisplayTip(title, text, isWarning);
            }
        }

        /// <summary>A key line for as long as this is called every frame: "Break free : [Tap E]".</summary>
        public static void Key(string line)
        {
            if (!asked.Contains(line))
            {
                asked.Add(line);
            }
        }

        /// <summary>A short answer to something the player just tried, in the same corner for a few seconds.</summary>
        public static void Note(string text, float seconds = 4f)
        {
            notes.RemoveAll(n => n.text == text);
            notes.Add((text, Time.time + seconds));
        }

        private static string Hold(string what) => $"{what} : [Hold {Items.TakeOffHold.KeyName}]";

        private static void Transformations(GameNetcodeStuff.PlayerControllerB me)
        {
            if (Mario.MarioPlayer.Local != null)
            {
                mario = mario ?? new[] { "Jump : [Space]", "Punch : [LMB]", "Crouch / Pound : [Ctrl]", Hold("Take off cap") };
                asked.AddRange(mario);
            }
            else if (Leon.LeonPlayer.Local != null)
            {
                leon = leon ?? new[]
                {
                    "Turn : [A/D]", "Aim : [RMB]", "Shoot : [LMB]", "Reload : [R]", $"Switch gun : [{ModConfig.LeonSwitchWeaponKey.Value}]",
                    "Knife : [Hold Q]", $"Case : [{ModConfig.LeonCaseKey.Value}]", Hold("Take off badge"),
                };
                asked.AddRange(leon);
            }
            else if (Halcyon.HcSuit.Of(me) != null)
            {
                suit = suit ?? new[] { Hold("Take off suit") };
                asked.AddRange(suit);
            }
        }

        private void LateUpdate()
        {
            var hud = HUDManager.Instance;
            var me = GameNetworkManager.Instance != null ? GameNetworkManager.Instance.localPlayerController : null;
            if (hud == null || me == null || hud.controlTipLines == null || hud.controlTipLines.Length < 2)
            {
                asked.Clear();
                return;
            }
            if (me.isPlayerDead)
            {
                asked.Clear();
                notes.Clear();
            }
            else
            {
                Transformations(me);
            }
            for (int i = notes.Count - 1; i >= 0; i--)
            {
                if (Time.time > notes[i].until)
                {
                    notes.RemoveAt(i);
                }
            }
            foreach (var n in notes)
            {
                asked.Add(n.text);
            }
            // the game's own lines come first: ours start below the last one that says something
            int first = 0;
            for (int i = 0; i < hud.controlTipLines.Length; i++)
            {
                if (!string.IsNullOrEmpty(hud.controlTipLines[i].text))
                {
                    first = i + 1;
                }
            }
            bool same = first == under && asked.Count == shown.Count && (asked.Count == 0 || lines.Count > 0 && lines[0] != null);
            for (int i = 0; same && i < asked.Count; i++)
            {
                same = asked[i] == shown[i];
            }
            if (!same)
            {
                Write(hud, first);
            }
            asked.Clear();
        }

        private void Write(HUDManager hud, int first)
        {
            under = first;
            shown.Clear();
            shown.AddRange(asked);
            lines.RemoveAll(l => l == null);
            var top = hud.controlTipLines[0];
            var step = hud.controlTipLines[1].rectTransform.localPosition - top.rectTransform.localPosition;
            for (int i = 0; i < Mathf.Max(shown.Count, lines.Count); i++)
            {
                if (i >= lines.Count)
                {
                    var made = Instantiate(top.gameObject, top.transform.parent).GetComponent<TextMeshProUGUI>();
                    made.name = "BowserModKey" + i;
                    lines.Add(made);
                }
                var line = lines[i];
                line.text = i < shown.Count ? shown[i] : "";
                line.rectTransform.localPosition = top.rectTransform.localPosition + step * (first + i);
            }
        }

        /// <summary>For the test copies: what stands in the corner now.</summary>
        public static string Report()
        {
            var hud = HUDManager.Instance;
            var a = hud.controlTipLines;
            return $"hints: testing {Testing}, game [{string.Join(" | ", System.Array.ConvertAll(a, l => l.text))}], mod [{string.Join(" | ", shown)}], lines at {a[0].rectTransform.localPosition} and {a[1].rectTransform.localPosition} under {a[0].transform.parent.name}";
        }
    }
}
