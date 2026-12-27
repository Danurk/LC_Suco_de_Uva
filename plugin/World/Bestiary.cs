using System.Collections.Generic;
using System.IO;
using System.Linq;
using BowserMod.Assets;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>
    /// Fichas do mod no bestiário do terminal (Bowser, Abyss Watchers, Reaper, Kitasan Black, Bongo Bongo, the Orderly), do mesmo jeito que o LethalLib registra os
    /// monstros dele: um TerminalNode com creatureFileID, a palavra ligada ao verbo "info", e o ID no scan node para
    /// o scan liberar a ficha. A imagem é a maquete girando (BowserMod/tools/bestiary_render.py,
    /// DarkSouls/tools/bestiary_aw.py), uma folha de quadros animada pelo uvRect.
    /// </summary>
    [HarmonyPatch]
    internal static class Bestiary
    {
        internal sealed class Entry
        {
            public string Word;
            public string CreatureName;
            public string Sheet;
            public string Text;
            public int FileId = -1;
            public TerminalNode Node;
            public Texture2D Texture;
            public int FrameW, FrameH, Frames, Columns;
            public float Fps;
        }

        public static readonly Entry Bowser = new Entry
        {
            Word = "bowser",
            CreatureName = "Bowser",
            Sheet = "bestiary_bowser",
            Text =
                "BOWSER\n\n" +
                "Sigurd's danger level: 95%\n\n" +
                "Scientific name: Rex koopa\n\n" +
                "A huge bipedal reptile with a spiked shell, living in floating arenas that are connected to the " +
                "facilities through green pipes. Anyone who steps into the opening of one of these pipes gets sucked in " +
                "instantly. There is no record of an employee going in on purpose.\n\n" +
                "Its shell and hide shrug off every known weapon. The only documented weakness is the tail: grab it, " +
                "spin (A/D) until you build up speed and let go so the creature lands on one of the bombs around the " +
                "arena. Weak throws don't go far; wait for full power.\n\n" +
                "Observed behavior depends on the moon's risk level:\n" +
                "- Calm moons: walks slowly, breathes fire and makes short jumps that knock down anyone nearby.\n" +
                "- Dangerous moons: the arena floats over a sea of lava and tilts when it jumps. It teleports, " +
                "charges at you and spits fireballs that chase their target.\n" +
                "- Eclipsed moons: takes three bombs, rains blue fire from the sky, releases shockwaves when it lands " +
                "(jump over them) and, when hurt, breaks its own arena into pieces.\n\n" +
                "Once defeated, a pipe back to the facility appears in the middle of the arena. Employees report a " +
                "distinctive laugh whenever someone dies in there.\n",
        };

        public static readonly Entry AbyssWatchers = new Entry
        {
            Word = "watcher",
            CreatureName = "Abyss Watchers",
            Sheet = "bestiary_abyss_watcher",
            Text =
                "ABYSS WATCHERS\n\n" +
                "Sigurd's danger level: 90%\n\n" +
                "Scientific name: Legio farronis\n\n" +
                "A tall swordsman in a pointed hat and a tattered cloak, carrying a greatsword in one hand and a dagger " +
                "in the other. Only ever seen outside, after nightfall, and very rarely. Crews hear sad, swelling music " +
                "before they see it.\n\n" +
                "It hunts anyone outside the facility and the ship, and when nobody is around it turns on the other " +
                "outdoor creatures. Its attacks are long, acrobatic combos that cover a lot of ground: leaping slams, " +
                "spinning slashes and lunges from several meters away. Each blow can take a third of a healthy " +
                "employee's life.\n\n" +
                "It can be hurt by ordinary weapons. It always pauses for a moment after finishing a combo; that is " +
                "the time to strike. Hitting it enough in a short time makes it stagger. Stay behind or beside it: it " +
                "only cuts what is in front of it. Going inside the ship makes it lose interest.\n\n" +
                "They are never alone. Others of the legion appear with the first and turn on each other on sight, " +
                "until someone comes too close. When the strongest falls, the rest fall with it, and it leaves " +
                "behind a burning soul that sells for a fortune. The soul calls out, and things answer.\n\n" +
                "Its blood is said to burn.\n",
        };

        public static readonly Entry Reaper = new Entry
        {
            Word = "reaper",
            CreatureName = "Reaper",
            Sheet = "bestiary_reaper",
            Text =
                "REAPER\n\n" +
                "Sigurd's danger level: 100%\n\n" +
                "Scientific name: Unknown\n\n" +
                "A tall figure wrapped in bandages and chains, with a long-barreled gun in each hand. It does not " +
                "live in the facility. It comes for whoever stays inside for too long, and it walks in through the " +
                "main entrance like an employee clocking in.\n\n" +
                "It cannot be hurt. Shovels, shotguns and prayer have all been tried. It moves slowly, but it never " +
                "stops: it opens doors, locked ones too, rides the elevator, and secure doors open when the ship's " +
                "terminal starts typing by itself. A blow from it is close to fatal, and it shoots at anyone it " +
                "can see.\n\n" +
                "Crews describe the edges of their vision going dark shortly before it shows up. After that, listen " +
                "for the chains.\n\n" +
                "The only way to survive is to leave the building: it does not follow you outside. Sigurd's advice " +
                "is to not be the last one in.\n",
        };

        public static readonly Entry Kitasan = new Entry
        {
            Word = "kitasan",
            CreatureName = "Kitasan Black",
            Sheet = "bestiary_kitasan",
            Text =
                "KITASAN BLACK\n\n" +
                "Sigurd's danger level: 15%\n\n" +
                "Scientific name: Equus puella\n\n" +
                "A girl with horse ears and a tail, in a black and red racing outfit, running faster than any employee " +
                "can. Nobody knows what she is doing in the facility. She seems to think it is a training track.\n\n" +
                "You will hear her long before you see her: a cheerful \"Harikitte ikou!\" echoing through the halls, " +
                "a little closer every time. Then it goes quiet. Then she is there.\n\n" +
                "What happens next is anyone's guess. Sometimes she runs straight through you and celebrates. " +
                "Sometimes she grabs you for a \"training session\" and drags you across the building, and you drop " +
                "whatever you were holding. Sometimes she just runs past, screaming, and leaves.\n\n" +
                "She cannot be hurt, but she does not like being hit: one swing of a shovel and she runs off, letting " +
                "go of whoever she was carrying. She will run around gaps rather than jump them, if she can.\n\n" +
                "Sigurd's notes: she is not dangerous. She is just very, very motivated.\n",
        };

        public static readonly Entry BongoBongo = new Entry
        {
            Word = "bongo",
            CreatureName = "Bongo Bongo",
            Sheet = "bestiary_bongo",
            Text =
                "BONGO BONGO\n\n" +
                "Sigurd's danger level: 85%\n\n" +
                "Scientific name: Umbra tympanistes\n\n" +
                "Some facilities have a hole in the floor that should not be there. It is darker than it has any right " +
                "to be, and something down there keeps a slow beat on a drum. Look into it and you will see a huge drum " +
                "floating in the dark. Step into it and you will land on it.\n\n" +
                "The drummer is a giant pair of disembodied hands and a single eye on a long, hanging body. The hands " +
                "do the work: they beat the drum to throw you off your feet, slap it to send out shockwaves (jump over " +
                "them), punch, sweep across the skin (crouch under it, or jump), clap you between them, or grab you and " +
                "squeeze. Falling off the drum is not fatal, but it hurts.\n\n" +
                "Hurt both hands and the eye drops low enough to reach. Hit it as many times as you can before it " +
                "recovers. Ranged weapons work well on the hands. When it melts away, a blue light appears that leads " +
                "back up, and it leaves behind a heart-shaped container that heals whoever picks it up first.\n\n" +
                "The hole closes once the drumming stops.\n",
        };

        public static readonly Entry Orderly = new Entry
        {
            Word = "orderly",
            CreatureName = "The Orderly",
            Sheet = "bestiary_orderly",
            Text =
                "THE ORDERLY\n\n" +
                "Sigurd's danger level: 60%\n\n" +
                "Scientific name: Homo curans\n\n" +
                "Only ever seen at 146 Respite. It is tall, thin and the colour of old plaster, and it still wears the " +
                "wristband of a patient. The hospital was emptied years ago. Nobody told it, or it did not agree.\n\n" +
                "It walks on walls and ceilings as easily as on the floor, so look up. It makes its rounds and " +
                "listens. It hears people run through a wall and walk across a room. It does not hear them crouch. When its neck " +
                "cracks and it stands still, so should you. When the old loudspeakers start playing a waltz, it is close. It is " +
                "slow in the morning. That does not last.\n\n" +
                "It has never killed anyone. It covers your face so that you cannot see the way, carries you to a room " +
                "of its own and ties you to a bed. It believes you are ill and need rest. The ship leaves at " +
                "midnight all the same.\n\n" +
                "The room is behind one of the doors that were nailed shut. Follow the drag marks. Ropes can be untied by a " +
                "friend, or worked loose alone, slowly, but it listens. Hit it while it carries somebody and it lets go. " +
                "Whoever fights its grip hard enough on the way gets out of it too. It can be killed.\n\n" +
                "After dark it leaves the building too. If you hear it scream on the way back to the ship, do not look " +
                "for it.\n",
        };

        public static readonly Entry Ancient = new Entry
        {
            Word = "ancient",
            CreatureName = "The Ancient",
            Sheet = "bestiary_ancient",
            Text =
                "THE ANCIENT\n\n" +
                "Sigurd's danger level: 90%\n\n" +
                "Scientific name: unknown. Nobody has seen enough of it at once.\n\n" +
                "It sleeps over the great well at 171 Votive, folded up so high that people take it for part of the " +
                "ruins. The city was built around its feet. When the sun is covered it gets up and walks the gorge from one " +
                "end to the other, all evening. On the days when the sun rises black it does not sleep at all.\n\n" +
                "It has no face. It carries a light instead, and it only knows what that light touches. Stay in a " +
                "shadow and you are not there. If the light stops on you, you have about a second to leave it, and " +
                "about three before a leg comes down. The leg follows you while it rises. It does not follow you on the " +
                "way down.\n\n" +
                "It will not strike at somebody under a roof, but the light burns whoever stands in it, doorways included. " +
                "The legs are the size of towers. Do not stand where they are going to be.\n\n" +
                "The people here put a sun on everything they were proud of. It still turns its head for one.\n\n" +
                "It cannot be killed. We do not think it has noticed us yet.\n",
        };

        public static readonly Entry Undermoon = new Entry
        {
            Word = "undermoon",
            CreatureName = "The Undermoon",
            Sheet = "bestiary_undermoon",
            Text =
                "THE UNDERMOON\n\n" +
                "Sigurd's danger level: 90%\n\n" +
                "Scientific name: none. The office sent our form back and asked for the name of an animal.\n\n" +
                "Over 113 Halcyon hangs a second moon. It is not on any chart. In the morning it is far out behind the temple " +
                "with its eyes shut, and people take pictures of it. It is closer every time you look. Around dusk it opens its eyes.\n\n" +
                "What you see in the lagoon is only its shadow. Stay out of that. It minds people who are in the water, and people " +
                "who run in it most of all. Pearls shine when it is near. They are also the reason that it is.\n\n" +
                "It does not come every day. We have not found out what decides that.\n\n" +
                "The temple is full of its face. In all of them the eyes are open. Nobody has asked who had the time to carve that.\n",
        };

        public static readonly Entry Fathom = new Entry
        {
            Word = "fathom",
            CreatureName = "Old Fathom",
            Sheet = "bestiary_fathom",
            Text =
                "OLD FATHOM\n\n" +
                "Sigurd's danger level: 80%\n\n" +
                "Scientific name: Anguilla abyssi\n\n" +
                "An eel. That is what we tell the new ones. It is as long as the ship, it has cold lights down both " +
                "sides, and it lives in the flooded halls under 113 Halcyon, in the deepest hole there is.\n\n" +
                "It is close to blind. It feels the water move. Walk on the bottom and it turns your way; run and it " +
                "comes. It swims around you first, closer every time. Stand still and it forgets you. That is hard to do.\n\n" +
                "Do not fall in front of it and do not touch it. It does not circle then.\n\n" +
                "It keeps away from the houses with the lit windows down there. We do not know who lit them. It has never " +
                "come up to the causeway, so stay on the causeway. Some halls have a round window to the open water. If " +
                "you look through it for long enough, something looks back.\n\n" +
                "Nothing we have sells well enough to kill it.\n",
        };

        public static readonly Entry Ganado = new Entry
        {
            Word = "ganado",
            CreatureName = "Ganado",
            Sheet = "bestiary_ganado",
            Text =
                "GANADO\n\n" +
                "Sigurd's danger level: 50%\n\n" +
                "Scientific name: Homo sapiens. Something else is in there with it.\n\n" +
                "The people of 104 Pueblo. They carry water, turn the hay and push a cart that never has anything new in " +
                "it. No two mornings there are alike. We have found them at work, around the fire, walking the roads in " +
                "pairs, in the church, and once standing in the dark inside their houses, all of them, without a word.\n\n" +
                "They do not all shout when they see you. Some stare first. Some run to fetch the others. Some say nothing " +
                "at all and come around the back of the house. As a rule two of them go for the same person and the rest " +
                "wait for their turn. A pitchfork reaches further than you think. The ones with empty hands want your neck: " +
                "fight, and you get loose.\n\n" +
                "Three or four blows with a shovel and they stay down. They are slower than somebody who runs, and they do " +
                "not follow you to the ship.\n\n" +
                "Listen for the church. When the big bell calls they drop what they hold and go, and the village is yours. " +
                "It does not call every day. Three short strokes mean they are coming out again.\n",
        };

        public static readonly Entry Angel = new Entry
        {
            Word = "angel",
            CreatureName = "Weeping Angel",
            Sheet = "bestiary_angel",
            Text =
                "WEEPING ANGEL\n\n" +
                "Sigurd's danger level: 85%\n\n" +
                "Scientific name: Lapis lacrimans. They are stone, but only while you look.\n\n" +
                "The halls under the city of 63 Gallifrey are full of statues of women with wings. Most of them are statues. " +
                "Nobody has found out how to tell the others. If you pass an empty plinth, count again.\n\n" +
                "They cannot move while anybody sees them, and nobody has ever seen one move. Turn your back, or walk around " +
                "a corner, and they cross a hall in the time it takes to say so. So keep your eyes on them. Two people can take " +
                "turns. Alone, you will have to blink. When the edges of your sight go dark, be somewhere else.\n\n" +
                "Hands over the eyes means it rests, or has not chosen you yet. If it points at you, it has.\n\n" +
                "They say the first touch does not kill. It sends you away, to some other place in there, and what you carried " +
                "stays behind. Nobody could tell us about the second touch.\n\n" +
                "There is a bell in the control room. As long as it tolls they are only stone, all of them. It also wakes the " +
                "others.\n",
        };

        public static readonly Entry Choir = new Entry
        {
            Word = "choir",
            CreatureName = "The Choir",
            Sheet = "bestiary_choir",
            Text =
                "THE CHOIR\n\n" +
                "Sigurd's danger level: 85%\n\n" +
                "Scientific name: Quattuor cantantes\n\n" +
                "Four mouths and one long body of black hair, no eyes. It lies under the ash of 132 Pyre and comes out on some days, " +
                "never before noon. Nobody has seen it cross open lava. When the rain turns the lava to glass, it does.\n\n" +
                "It hunts by smell, and what it smells is what you carry. A pocket full of gold is noticed from one end of a bridge to the other; " +
                "somebody with empty hands can walk past it, but not touch it.\n\n" +
                "Each mouth sings one voice. Count them. As long as you can hear them it has not made up its mind. When they all stop at once, jump.\n\n" +
                "The first bite takes the dearest thing you have. The next one takes the next. If you have nothing left, it takes you.\n\n" +
                "It cannot be killed. It can be fed: put a piece of scrap on the ground and one mouth will be busy, and quiet for a few minutes after. " +
                "The dearer the piece, the longer it chews. Once all four are full it lies down and sleeps, with everything it ate in one of its open mouths. " +
                "You may reach in. If you feel the teeth tremble, let go.\n\n" +
                "I got four hundred out of it once. I write this with my left hand.\n",
        };

        public static readonly Entry Solitude = new Entry
        {
            Word = "solitude",
            CreatureName = "Solitude",
            Sheet = "bestiary_solitude",
            Text =
                "SOLITUDE\n\n" +
                "Sigurd's danger level: 80%\n\n" +
                "Scientific name: Homo solus\n\n" +
                "It lives in the keep under 132 Pyre. Red, thin, as tall as the room allows. If you see it at the end of a corridor and it only stands there, " +
                "look to your side. Somebody is with you. That is why.\n\n" +
                "It hunts whoever is alone. You will know that you were chosen, because the place goes quiet.\n\n" +
                "Its arms are longer than they look. When it spreads its hands and draws in air, get behind something. Once it has you, pull. " +
                "Anybody who strikes the arms makes it let go.\n\n" +
                "Not every dark doorway is a doorway. A passage does not draw in sparks, and it has no face above the arch. If you have seen it, back away. It will know.\n\n" +
                "It does not chew. Rich was in there for a minute and we heard him the whole time, from three rooms away. " +
                "There is an iron wheel in its back. Get behind it, both hands, turn. Fire works as well, it hates fire.\n\n" +
                "Whoever is in there should look around. He came out with a bell. It rings when he is alone. He does not like to be alone any more.\n",
        };

        public static readonly Entry Multitude = new Entry
        {
            Word = "multitude",
            CreatureName = "The Multitude",
            Sheet = "bestiary_multitude",
            Text =
                "THE MULTITUDE\n\n" +
                "Sigurd's danger level: 100%\n\n" +
                "Scientific name: Caro innumerabilis\n\n" +
                "At the bottom of 132 Pyre there are people in the walls. Burnt clay, hooded, thousands. I counted to three hundred and stopped. I thought they were the thing to be afraid of. " +
                "They are what it left over.\n\n" +
                "It sleeps in the rock until somebody takes the heart from the stone.\n\n" +
                "Some days it comes after it. It is meat, from wall to wall and up to the ceiling, with eyes, and all the eyes are on whoever has the heart. In the middle there is a mouth with ribs for teeth. " +
                "There is no standing aside in a room, it takes the pillars with it. A side passage is another matter. Get into one and it goes by, and the way behind it is free. " +
                "It follows the heart, not you. Throw it to a friend and it turns to your friend. It walks where you walked, every wrong turn of it, so it is always behind you. Do not go back.\n\n" +
                "Other days it does not come. Every door down there grows a mouth and shuts it, from the deepest one up, and then the rooms behind the doors fill. Whoever is still looking for scrap down there should not be. Further up it leaves the rooms open, but do not sit down with the heart. It finds the room you rest in.\n\n" +
                "The heart tells you how near it is. Everything else down there hears it as well.\n\n" +
                "Once it is outside it is only a stone. They paid well for it. Do not let it touch you. Desmond is in it now. I saw his hand, third row, on the left.\n",
        };

        private static readonly Entry[] Entries = { Bowser, AbyssWatchers, Reaper, Kitasan, BongoBongo, Orderly, Ancient, Fathom, Ganado, Angel, Choir, Solitude, Multitude, Undermoon };

        /// <summary>Índice do Bowser em Terminal.enemyFiles (-1 até o terminal carregar).</summary>
        public static int BowserFileId => Bowser.FileId;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Terminal), "Start")]
        private static void AfterTerminalStart(Terminal __instance)
        {
            foreach (var e in Entries)
            {
                try
                {
                    Register(__instance, e);
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogError($"Failed to add {e.CreatureName} to the bestiary: {ex}");
                }
            }
            if (__instance.GetComponent<BestiaryAnimator>() == null)
            {
                __instance.gameObject.AddComponent<BestiaryAnimator>().terminal = __instance;
            }
        }

        /// <summary>
        /// The game reads one word at a time and is content with its first three letters, so "old fathom" opened the page of the Old Birds and "weeping"
        /// the weed killer. A name of ours that is typed as a whole, or nearly so, is looked for first.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Terminal), "ParsePlayerSentence")]
        private static bool ByName(Terminal __instance, ref TerminalNode __result)
        {
            var t = __instance;
            if (t.screenText == null || t.currentNode != null && t.currentNode.overrideOptions || t.textAdded <= 0 || t.textAdded > t.screenText.text.Length)
            {
                return true;
            }
            var node = Named(t, t.screenText.text.Substring(t.screenText.text.Length - t.textAdded));
            if (node == null)
            {
                return true;
            }
            __result = node;
            return false;
        }

        private static string Plain(string s) => string.Join(" ", new string(s.Where(c => !char.IsPunctuation(c)).ToArray()).ToLowerInvariant()
            .Split(new[] { ' ', '\n', '\r', '\t' }, System.StringSplitOptions.RemoveEmptyEntries).Where(w => w != "the" && w != "info"));

        private static TerminalNode Named(Terminal t, string typed)
        {
            string s = Plain(typed);
            if (s.Length < 4)
            {
                return null;
            }
            var ours = Entries.Where(e => e.Node != null).ToArray();
            var exact = ours.FirstOrDefault(e => Plain(e.CreatureName) == s);
            if (exact != null)
            {
                return exact.Node;
            }
            var theirs = t.enemyFiles.Where(n => n != null && !string.IsNullOrEmpty(n.creatureName) && ours.All(e => e.Node != n)).Select(n => Plain(n.creatureName))
                .Concat(t.terminalNodes.allKeywords.Where(k => k != null && !string.IsNullOrEmpty(k.word) && ours.All(e => e.Word != k.word)).Select(k => k.word)).ToArray();
            // the beginning of a name, if nothing of the game begins like that
            var begins = ours.Where(e => Plain(e.CreatureName).StartsWith(s)).ToArray();
            if (begins.Length == 1 && !theirs.Any(n => n.StartsWith(s)))
            {
                return begins[0].Node;
            }
            if (!s.Contains(' '))
            {
                return null;
            }
            // two words with a slip in them: the nearest name, if it is one of ours
            var near = ours.OrderBy(e => Slips(s, Plain(e.CreatureName))).First();
            string name = Plain(near.CreatureName);
            int far = Slips(s, name);
            return name.Contains(' ') && far <= name.Length * 0.35f && theirs.All(n => Slips(s, n) > far) ? near.Node : null;
        }

        private static int Slips(string a, string b)
        {
            // written the way it sounds
            a = a.Replace("ph", "f").Replace("th", "t");
            b = b.Replace("ph", "f").Replace("th", "t");
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int corner = row[0];
                row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int up = row[j];
                    row[j] = System.Math.Min(System.Math.Min(row[j] + 1, row[j - 1] + 1), corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                    corner = up;
                }
            }
            return row[b.Length];
        }

        /// <summary>Test: what the terminal answers to these words.</summary>
        public static string Typed(Terminal t, string words)
        {
            var (text, added) = (t.screenText.text, t.textAdded);
            t.screenText.SetTextWithoutNotify(text + words);
            t.textAdded = words.Length;
            var node = (TerminalNode)AccessTools.Method(typeof(Terminal), "ParsePlayerSentence").Invoke(t, null);
            t.screenText.SetTextWithoutNotify(text);
            t.textAdded = added;
            return $"typed '{words}' -> {(node == null ? "nothing" : node.creatureFileID >= 0 && node.creatureFileID < t.enemyFiles.Count ? "page of " + t.enemyFiles[node.creatureFileID].creatureName : node.name)}";
        }

        private static void Register(Terminal terminal, Entry e)
        {
            LoadSheet(e);
            var existing = terminal.enemyFiles.FindIndex(n => n != null && n.creatureName == e.CreatureName);
            if (existing >= 0)
            {
                e.FileId = existing;
                e.Node = terminal.enemyFiles[existing];
                return;
            }
            var info = terminal.terminalNodes.allKeywords.FirstOrDefault(k => k.word == "info");
            if (info == null)
            {
                Plugin.Log.LogWarning($"Terminal has no \"info\" verb; {e.CreatureName} was not added to the bestiary.");
                return;
            }

            var node = ScriptableObject.CreateInstance<TerminalNode>();
            node.name = e.CreatureName.Replace(" ", "") + "File";
            node.displayText = e.Text;
            node.clearPreviousText = true;
            node.maxCharactersToType = 35;
            node.creatureName = e.CreatureName;
            node.creatureFileID = terminal.enemyFiles.Count;
            node.displayTexture = e.Texture;
            node.loadImageSlowly = true;
            terminal.enemyFiles.Add(node);
            e.Node = node;
            e.FileId = node.creatureFileID;

            var keyword = terminal.terminalNodes.allKeywords.FirstOrDefault(k => k.word == e.Word);
            if (keyword == null)
            {
                keyword = ScriptableObject.CreateInstance<TerminalKeyword>();
                keyword.name = e.Word;
                keyword.word = e.Word;
                keyword.isVerb = false;
                terminal.terminalNodes.allKeywords = terminal.terminalNodes.allKeywords.Append(keyword).ToArray();
            }
            // digitar só a palavra usa o verbo padrão "info"
            keyword.defaultVerb = info;
            var nouns = (info.compatibleNouns ?? new CompatibleNoun[0]).Where(n => n.noun == null || n.noun.word != e.Word).ToList();
            nouns.Add(new CompatibleNoun(keyword, node));
            info.compatibleNouns = nouns.ToArray();

            Plugin.Log.LogInfo($"{e.CreatureName} added to the bestiary (ID {e.FileId}).");
        }

        private static void LoadSheet(Entry e)
        {
            if (e.Texture != null)
            {
                return;
            }
            string dir = Path.Combine(ModAssets.Folder, "textures");
            string png = Path.Combine(dir, e.Sheet + ".png");
            string json = Path.Combine(dir, e.Sheet + ".json");
            if (!File.Exists(png) || !File.Exists(json))
            {
                Plugin.Log.LogWarning($"Bestiary image {e.Sheet} not found; the {e.CreatureName} entry will be text only.");
                return;
            }
            var meta = JObject.Parse(File.ReadAllText(json));
            e.FrameW = (int)meta["frameWidth"];
            e.FrameH = (int)meta["frameHeight"];
            e.Frames = (int)meta["frames"];
            e.Columns = (int)meta["columns"];
            e.Fps = (float)meta["fps"];
            e.Texture = new Texture2D(2, 2, TextureFormat.RGB24, false);
            e.Texture.LoadImage(File.ReadAllBytes(png), true);
            e.Texture.name = e.Sheet;
            e.Texture.wrapMode = TextureWrapMode.Clamp;
            e.Texture.filterMode = FilterMode.Bilinear;
        }

        /// <summary>A ficha cuja maquete está na tela do terminal agora, ou null.</summary>
        public static Entry Showing(Terminal t)
        {
            if (t.terminalImage == null || !t.terminalImage.enabled)
            {
                return null;
            }
            foreach (var e in Entries)
            {
                if (e.Texture != null && t.terminalImage.texture == e.Texture)
                {
                    return e;
                }
            }
            return null;
        }

        /// <summary>Recorte da folha para o quadro atual (a folha tem a linha 0 em cima).</summary>
        public static Rect FrameRect(Entry e, float time)
        {
            int f = (int)(time * e.Fps) % e.Frames;
            int row = f / e.Columns, col = f % e.Columns;
            float w = (float)e.FrameW / e.Texture.width, h = (float)e.FrameH / e.Texture.height;
            return new Rect(col * w, 1f - (row + 1) * h, w, h);
        }
    }

    /// <summary>Anima a maquete enquanto uma ficha do mod está na tela e devolve o uvRect depois.</summary>
    internal class BestiaryAnimator : MonoBehaviour
    {
        public Terminal terminal;
        private Bestiary.Entry animating;
        private float startTime;

        private void LateUpdate()
        {
            if (terminal == null || terminal.terminalImage == null)
            {
                return;
            }
            var showing = Bestiary.Showing(terminal);
            if (showing != null)
            {
                if (showing != animating)
                {
                    animating = showing;
                    startTime = Time.time;
                }
                terminal.terminalImage.uvRect = Bestiary.FrameRect(showing, Time.time - startTime);
            }
            else if (animating != null)
            {
                // as outras fichas e imagens usam a textura inteira
                animating = null;
                terminal.terminalImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            }
        }
    }
}
