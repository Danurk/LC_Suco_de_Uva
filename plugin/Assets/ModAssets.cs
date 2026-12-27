using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BowserMod.Assets
{
    internal class AnimInfo
    {
        public string Name;
        public int Frames;
        public bool Loop;
        public int LoopStart;
    }

    /// <summary>
    /// Carrega uma única vez (depois que o HDRP do jogo está ativo) todos os modelos e dados
    /// exportados da decomp. Os arquivos ficam em BepInEx/plugins/BowserMod/assets.
    /// </summary>
    internal static class ModAssets
    {
        public static bool Loaded { get; private set; }

        public static GlbModel Bowser;
        public static GlbModel WarpPipe;
        public static GlbModel Bomb;
        public static GlbModel YellowSphere;
        public static GlbModel Key;
        public static GlbModel FireSeaPlatform;
        public static readonly GlbModel[] SkyPlatforms = new GlbModel[10];
        public static GlbModel BombStand;
        public static GlbModel ShockWave;
        public static GlbModel Star;
        public static GlbModel MarioCap;
        public static GlbModel Penguin;

        /// <summary>Arenas e o .json de cada uma (special objects, minas extras), pelo nome do modelo.</summary>
        public static readonly Dictionary<string, GlbModel> Arenas = new Dictionary<string, GlbModel>();
        public static readonly Dictionary<string, JObject> ArenaMeta = new Dictionary<string, JObject>();

        public static readonly Dictionary<string, AnimInfo> BowserAnims = new Dictionary<string, AnimInfo>();
        public static readonly List<string> BowserAnimOrder = new List<string>();
        public static string[] BowserEyeMeshes = Array.Empty<string>();

        /// <summary>Por frame da animação "breath": x, y, z, yaw, pitch (dBowserFlamesOrientationValues).</summary>
        public static int[][] FlameTable;

        public static Texture2D[] RedFlameFrames;
        public static Texture2D[] BigFlameFrames;
        public static Material[] RedFlameMaterials;
        public static Material[] BlueFlameMaterials;

        private static GameObject holder;

        /// <summary>The content (models, sounds, moons) is a package of its own in the store, in a folder beside ours: this file marks it and holds its number.</summary>
        private const string Marker = "suco_de_uva_content.txt";
        private const int ContentNeeded = 1;

        private static string folder;

        public static string Folder => folder ?? (folder = Find());

        private static string Find()
        {
            string own = Path.Combine(Path.GetDirectoryName(Plugin.Instance.Info.Location), "assets");
            if (Directory.Exists(own))
            {
                return own;
            }
            string mark = null;
            foreach (var file in Directory.EnumerateFiles(BepInEx.Paths.PluginPath, Marker, SearchOption.AllDirectories))
            {
                mark = file;
                break;
            }
            if (mark == null)
            {
                Plugin.Log.LogError("The content package (Suco_de_Uva_Content) is not installed: without it there are no moons, monsters or items. Install it in the mod manager.");
                return own;
            }
            if (!int.TryParse(File.ReadAllText(mark).Trim(), out int number) || number < ContentNeeded)
            {
                Plugin.Log.LogError($"The content package (Suco_de_Uva_Content) is too old: number {number}, needed {ContentNeeded}. Update it in the mod manager.");
            }
            return Path.GetDirectoryName(mark);
        }

        public static bool TryLoad()
        {
            if (Loaded)
            {
                return true;
            }
            if (!MaterialFactory.Ready())
            {
                Plugin.Log.LogWarning("HDRP shaders not available yet; loading postponed.");
                return false;
            }
            try
            {
                holder = new GameObject("BowserMod.Templates");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);

                Bowser = Load("bowser");
                WarpPipe = Load("warp_pipe");
                Bomb = Load("bowser_bomb");
                YellowSphere = Load("yellow_sphere");
                Key = Load("bowser_key");
                foreach (var name in new[] { "bowser_1_arena", "bowser_2_arena", "bowser_3_arena" })
                {
                    Arenas[name] = Load(name);
                    ArenaMeta[name] = ReadJson(name + ".json");
                }
                FireSeaPlatform = Load("bowser_2_platform");
                for (int i = 0; i < SkyPlatforms.Length; i++)
                {
                    SkyPlatforms[i] = Load("bowser_3_platform_" + (i + 1));
                }
                BombStand = Load("bowser_3_bomb_stand");
                ShockWave = Load("bowser_wave");
                Star = Load("star");
                MarioCap = Load("mario_cap");
                Penguin = Load("penguin");

                var bowserMeta = ReadJson("bowser.json");
                foreach (JObject a in (JArray)bowserMeta["animations"])
                {
                    string name = (string)a["name"];
                    BowserAnimOrder.Add(name);
                    if (a["skipped"] != null)
                    {
                        continue;
                    }
                    BowserAnims[name] = new AnimInfo
                    {
                        Name = name,
                        Frames = (int)a["frames"],
                        Loop = (bool)a["loop"],
                        LoopStart = (int)a["loopStart"],
                    };
                }
                var meshes = new List<string>();
                foreach (var m in (JArray)bowserMeta["meshes"])
                {
                    string n = (string)m;
                    if (n.StartsWith("switch_geo_switch_bowser_eyes", StringComparison.Ordinal))
                    {
                        meshes.Add(n);
                    }
                }
                meshes.Sort(StringComparer.Ordinal);
                BowserEyeMeshes = meshes.ToArray();


                var flames = (JArray)ReadJson("bowser_flames.json")["frames"];
                FlameTable = new int[flames.Count][];
                for (int i = 0; i < flames.Count; i++)
                {
                    var row = (JArray)flames[i];
                    FlameTable[i] = new[] { (int)row[0], (int)row[1], (int)row[2], (int)row[3], (int)row[4] };
                }

                string tex = Path.Combine(Folder, "textures");
                RedFlameFrames = new Texture2D[8];
                RedFlameMaterials = new Material[8];
                BlueFlameMaterials = new Material[8];
                for (int i = 0; i < 8; i++)
                {
                    RedFlameFrames[i] = MaterialFactory.LoadPng(Path.Combine(tex, $"flame_{i}.ia16.png"));
                    // as chamas do SM64 são texturas cinza tingidas de laranja/vermelho
                    RedFlameMaterials[i] = MaterialFactory.CreateUnlitTransparent("bowser_flame_" + i, RedFlameFrames[i],
                        new Color(4f, 1.6f, 0.35f, 1f), additive: true);
                    // MODEL_BLUE_FLAME: as mesmas texturas com a cor do ambiente azul
                    BlueFlameMaterials[i] = MaterialFactory.CreateUnlitTransparent("bowser_blue_flame_" + i, RedFlameFrames[i],
                        new Color(0.6f, 1.3f, 4f, 1f), additive: true);
                }
                BigFlameFrames = new Texture2D[14];
                for (int i = 0; i < 14; i++)
                {
                    BigFlameFrames[i] = MaterialFactory.LoadPng(Path.Combine(tex, $"bowser_flame_{i}.rgba16.png"));
                }

                Loaded = true;
                ModAudio.Load();
                Plugin.Log.LogInfo($"Assets loaded: {BowserAnims.Count} Bowser animations, {BowserEyeMeshes.Length} eye variants.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Failed to load BowserMod assets: " + e);
            }
            return Loaded;
        }

        private static GlbModel leon;
        private static GlbModel leonJacket;

        /// <summary>O Leon do RE4 (Leon/tools/Re4Tool glb): carregado na primeira vez que alguém usa (14 MB).</summary>
        public static GlbModel Leon => leon ?? (Loaded ? leon = Load("leon") : null);

        /// <summary>A jaqueta do Leon deitada no chão (Re4Tool jacket).</summary>
        // o item do Leon é o distintivo da R.P.D. (tools/leon/make_badge.py); a jaqueta (leon_jacket.glb) saiu
        public static GlbModel LeonJacket => leonJacket ?? (Loaded ? leonJacket = Load("leon_badge") : null);

        private static GlbModel abyssWatcher;

        /// <summary>O Abyss Watcher do Dark Souls III (DarkSouls/tools: flver2glb + hkanim; 85 animações), 29 MB: na primeira vez.</summary>
        public static GlbModel AbyssWatcher => abyssWatcher ?? (Loaded ? abyssWatcher = Load("abyss_watcher") : null);

        private static GlbModel reaper;

        /// <summary>O Reaper do Persona 3 Reload (Persona/tools/P3RTool glb, Em0131; 16 animações): na primeira vez.</summary>
        public static GlbModel Reaper => reaper ?? (Loaded ? reaper = Load("reaper") : null);

        private static GlbModel midasHand;

        /// <summary>A mão do Midas (tools/midas/make_midas_hand.py), em pé, palma para -Z.</summary>
        public static GlbModel MidasHand => midasHand ?? (Loaded ? midasHand = Load("midas_hand") : null);

        private static GlbModel kitasan;

        /// <summary>A Kitasan Black do Umamusume (Umamusume/tools/uma2glb.py; corrida, comemoração, caminhada): na primeira vez.</summary>
        public static GlbModel Kitasan => kitasan ?? (Loaded ? kitasan = Load("kitasan") : null);

        private static GlbModel re4CaseBody;
        private static GlbModel re4CaseLid;

        /// <summary>A maleta S do RE4 (SS/eng/ss_pzzl.dat, Re4Tool static): base e tampa, na pose aberta.</summary>
        public static GlbModel Re4CaseBody => re4CaseBody ?? (Loaded ? re4CaseBody = Load("re4_case_part0") : null);

        public static GlbModel Re4CaseLid => re4CaseLid ?? (Loaded ? re4CaseLid = Load("re4_case_part1") : null);

        private static GlbModel re4Grenade;

        /// <summary>A granada de mão do RE4 (pl00 entradas 102/103 = PL_ARC 0x6A/0x6B, Re4Tool static), 13 cm, em pé.</summary>
        public static GlbModel Re4Grenade => re4Grenade ?? (Loaded ? re4Grenade = Load("re4_grenade") : null);

        private static GlbModel ootBombchu;

        /// <summary>O bombchu do Ocarina of Time (gameplay_keep gBombchuDL, tools/oot/export_bombchu.py), 0,5 m, nariz em +Z.</summary>
        public static GlbModel OotBombchu => ootBombchu ?? (Loaded ? ootBombchu = Load("oot_bombchu") : null);

        private static GlbModel bongoHead, bongoHandL, bongoHandR, bongoDrum, bongoArena, ootHeart;

        /// <summary>Bongo Bongo do Ocarina of Time (tools/oot/build_bongo.sh): cabeça e mãos com animações, tambor, sala.</summary>
        public static GlbModel BongoHead => bongoHead ?? (Loaded ? bongoHead = Load("bongo_head") : null);
        public static GlbModel BongoHandLeft => bongoHandL ?? (Loaded ? bongoHandL = Load("bongo_hand_left") : null);
        public static GlbModel BongoHandRight => bongoHandR ?? (Loaded ? bongoHandR = Load("bongo_hand_right") : null);
        public static GlbModel BongoDrum => bongoDrum ?? (Loaded ? bongoDrum = Load("bongo_drum") : null);
        public static GlbModel BongoArena => bongoArena ?? (Loaded ? bongoArena = Load("bongo_arena") : null);
        /// <summary>A Lente da Verdade (object_gi_glasses) e o Heart Container (object_gi_hearts).</summary>
        public static GlbModel OotHeart => ootHeart ?? (Loaded ? ootHeart = Load("oot_heart_container") : null);

        private static GlbModel swallowedHoard;
        /// <summary>What The Choir of 132 Pyre has eaten, in one piece (tools/pyre/make_hoard.py).</summary>
        public static GlbModel SwallowedHoard => swallowedHoard ?? (Loaded ? swallowedHoard = Load("swallowed_hoard") : null);

        private static GlbModel penanceBell;
        /// <summary>The bell somebody left behind inside Solitude (tools/hell/make_bell.py).</summary>
        public static GlbModel PenanceBell => penanceBell ?? (Loaded ? penanceBell = Load("penance_bell") : null);

        private static GlbModel mjolnir;
        /// <summary>The hammer that calls the lightning (tools/mjolnir/make_hammer.py).</summary>
        public static GlbModel Mjolnir => mjolnir ?? (Loaded ? mjolnir = Load("mjolnir") : null);

        private static GlbModel artefact;
        /// <summary>The mysterious artefact: twelve plates around a core of light (tools/artefact/make_artefact.py).</summary>
        public static GlbModel Artefact => artefact ?? (Loaded ? artefact = Load("artefact") : null);

        private static readonly HashSet<string> failed = new HashSet<string>();

        /// <summary>
        /// Carrega um .glb sob demanda. Se falhar, avisa uma vez e devolve null daí em diante: os getters são chamados
        /// todo quadro (TrophyModel etc.) e tentar de novo a cada quadro travava o jogo.
        /// </summary>
        private static GlbModel Load(string name)
        {
            if (failed.Contains(name))
            {
                return null;
            }
            try
            {
                return GlbLoader.Load(Path.Combine(Folder, name + ".glb"), holder.transform);
            }
            catch (Exception e)
            {
                failed.Add(name);
                Plugin.Log.LogError($"Model {name}.glb failed to load (won't retry): {e}");
                return null;
            }
        }

        private static readonly Dictionary<string, GlbModel> depthsModels = new Dictionary<string, GlbModel>();

        /// <summary>
        /// Modelo CC0 da pasta assets/depths (Poly Haven, empacotado pelo tools/polyhaven/ph_pack.py), carregado na
        /// primeira vez que alguém pede. Null se não existir ou falhar (quem chama cai no prop feito à mão).
        /// </summary>
        public static GlbModel Depths(string name)
        {
            if (depthsModels.TryGetValue(name, out var m))
            {
                return m;
            }
            m = Load(Path.Combine("depths", name));
            depthsModels[name] = m;
            return m;
        }

        private static JObject ReadJson(string file)
        {
            return JObject.Parse(File.ReadAllText(Path.Combine(Folder, file)));
        }

        public static Vector3 SpecialPosition(JObject special)
        {
            var p = (JArray)special["pos_sm64"];
            return new Vector3((float)p[0], (float)p[1], (float)p[2]);
        }
    }
}
