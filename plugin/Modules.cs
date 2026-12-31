using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;

namespace BowserMod
{
    /// <summary>What the mod is made of. In the store each of them is a package of its own; the code is all in the base.</summary>
    internal enum Module
    {
        Base,
        Halcyon,
        Respite,
        Votive,
        Pyre,
        Pueblo,
        Gallifrey,

        /// <summary>What turns up on any moon: Bowser's pipe, Bongo Bongo's pit, the Midas temple, the Backrooms, The Undertow, the rare visitors.</summary>
        Events,

        /// <summary>Mario's cap and Leon's badge.</summary>
        Transformations,
        Items,
    }

    /// <summary>
    /// Which packages are installed. Each one brings a folder "assets" with a small file, suco_de_uva.NAME.txt, that holds the number of its content.
    /// What is not installed stays out altogether: nothing registered, no hooks in the game, no settings in the file.
    /// The build on our own PC has one folder with everything and none of these files: then all of it is there.
    /// </summary>
    internal static class Modules
    {
        private const string Mark = "suco_de_uva.";

        /// <summary>Raise a number together with the one in tools/release.py when the code needs something new in that package.</summary>
        private static int Needed(Module m) => 1;

        private static readonly Dictionary<Module, string> folders = new Dictionary<Module, string>();
        private static string[] all = new string[0];

        public static void Find(string plugin)
        {
            folders.Clear();
            foreach (var file in Directory.EnumerateFiles(BepInEx.Paths.PluginPath, Mark + "*.txt", SearchOption.AllDirectories))
            {
                // a package that is switched off in the mod manager has .old behind the name of each file
                string name = Path.GetFileName(file);
                if (!name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || !Enum.TryParse(name.Substring(Mark.Length, name.Length - Mark.Length - 4), true, out Module m))
                {
                    continue;
                }
                if (!int.TryParse(File.ReadAllText(file).Trim(), out int number) || number < Needed(m))
                {
                    Plugin.Log.LogError($"The package {m} of Suco de Uva is too old for this version of the base: update it in the mod manager.");
                }
                folders[m] = Path.GetDirectoryName(file);
            }
            if (folders.Count == 0)
            {
                string own = Path.Combine(plugin, "assets");
                foreach (Module m in Enum.GetValues(typeof(Module)))
                {
                    folders[m] = own;
                }
            }
            all = folders.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            Plugin.Log.LogInfo("Installed: " + string.Join(", ", folders.Keys.OrderBy(m => m)) + ".");
            if (folders.Keys.All(m => m == Module.Base))
            {
                Plugin.Log.LogWarning("Only the base is installed. It does nothing by itself: add at least one of the Suco de Uva packages.");
            }
        }

        public static bool Has(Module m) => folders.ContainsKey(m);

        /// <summary>The folder "assets" of a package (one that is not there: a folder that does not exist either).</summary>
        public static string Folder(Module m) => folders.TryGetValue(m, out var f) ? f : Path.Combine(BepInEx.Paths.PluginPath, "suco_de_uva_missing");

        /// <summary>Every folder there is, for what is read as a whole (sounds).</summary>
        public static IEnumerable<string> Folders => all;

        /// <summary>A file of whichever package has it. If none has: where it would be in the first.</summary>
        public static string File_(params string[] parts)
        {
            string name = Path.Combine(parts);
            return all.Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists) ?? Path.Combine(all.Length > 0 ? all[0] : BepInEx.Paths.PluginPath, name);
        }

        private static readonly Dictionary<string, Module> spaces = new Dictionary<string, Module>
        {
            ["Halcyon"] = Module.Halcyon, ["Vesper"] = Module.Respite, ["Votive"] = Module.Votive, ["Pyre"] = Module.Pyre, ["Pueblo"] = Module.Pueblo, ["Gallifrey"] = Module.Gallifrey,
            ["Sump"] = Module.Events, ["Midas"] = Module.Events, ["Zelda"] = Module.Events, ["DarkSouls"] = Module.Events, ["Persona"] = Module.Events, ["Umamusume"] = Module.Events, ["Boss"] = Module.Events,
            ["Mario"] = Module.Transformations, ["Leon"] = Module.Transformations,
        };

        /// <summary>The hooks of what is installed. Folder of the source = package; the rest (World, Items...) is shared and always there.</summary>
        public static void Patch(Harmony harmony)
        {
            int n = 0, left = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(Modules).Assembly))
            {
                if (!type.IsDefined(typeof(HarmonyPatch), false))
                {
                    continue;
                }
                string space = type.Namespace != null && type.Namespace.StartsWith("BowserMod.") ? type.Namespace.Substring(10).Split('.')[0] : "";
                // the test tools stand in Halcyon's folder and serve all of it
                if (spaces.TryGetValue(space, out var m) && !Has(m) && !type.Name.StartsWith("HcDebug"))
                {
                    left++;
                    continue;
                }
                harmony.CreateClassProcessor(type).Patch();
                n++;
            }
            if (left > 0)
            {
                Plugin.Log.LogInfo($"{n} groups of hooks set, {left} left out with the packages that are not installed.");
            }
        }

        private static readonly Dictionary<string, Module> sections = new Dictionary<string, Module>
        {
            ["Halcyon"] = Module.Halcyon, ["Respite"] = Module.Respite, ["Votive"] = Module.Votive, ["Pyre"] = Module.Pyre, ["Pueblo"] = Module.Pueblo, ["Gallifrey"] = Module.Gallifrey,
            ["Pipe"] = Module.Events, ["Stages"] = Module.Events, ["Arena"] = Module.Events, ["Bowser"] = Module.Events, ["Throw"] = Module.Events, ["Rewards"] = Module.Events,
            ["Midas"] = Module.Events, ["AbyssWatcher"] = Module.Events, ["Reaper"] = Module.Events, ["Kitasan"] = Module.Events, ["BongoBongo"] = Module.Events,
            ["Backrooms"] = Module.Events, ["Undertow"] = Module.Events, ["Mario"] = Module.Transformations, ["Leon"] = Module.Transformations,
            ["Isaac"] = Module.Items, ["Penguin"] = Module.Items, ["Grenade"] = Module.Items, ["Bombchu"] = Module.Items, ["Mjolnir"] = Module.Items, ["Artefact"] = Module.Items,
        };

        /// <summary>Whether a section of the settings belongs to something that is installed.</summary>
        public static bool Section(string name) => !sections.TryGetValue(name, out var m) || Has(m);
    }
}
