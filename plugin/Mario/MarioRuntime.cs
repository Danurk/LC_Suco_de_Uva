using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Estado global do libsm64: carrega a sm64.dll (ao lado do BowserMod.dll) e a ROM US do
    /// jogador uma vez só. A ROM vem de [Mario] RomPath ou de qualquer .z64/.n64/.v64 na pasta
    /// BepInEx/config cujo SHA-1 seja o da versão US.
    /// </summary>
    internal static class MarioRuntime
    {
        /// <summary>SHA-1 da ROM US (formato .z64, big-endian).</summary>
        private const string UsSha1 = "9bef1128717f958171a4afac3ed78ee2bb4e86ce";

        /// <summary>Metros por unidade do SM64 fora da arena: o Mario (~160 unidades) fica com ~1,85 m.</summary>
        public const float Scale = 0.0115f;

        public static bool Ready { get; private set; }
        public static string Error { get; private set; }

        /// <summary>Atlas de texturas do Mario tirado da ROM (RGBA, 704 x 64).</summary>
        public static byte[] RawTexture { get; private set; }

        /// <summary>Um som do SM64 foi tocado (bits do som); a voz do Mario atrai monstros.</summary>
        public static event Action<uint> SoundPlayed;

        private static bool tried;
        private static LibSm64.DebugPrint debugPrint;
        private static LibSm64.PlaySound playSound;

        public static bool Init()
        {
            if (tried)
            {
                return Ready;
            }
            tried = true;
            try
            {
                string dir = Path.GetDirectoryName(Plugin.Instance.Info.Location);
                if (!LibSm64.Preload(Path.Combine(dir, "sm64.dll"), out string err))
                {
                    return Fail("could not load sm64.dll (" + err + ")");
                }
                var rom = LoadRom(out string romError);
                if (rom == null)
                {
                    return Fail(romError);
                }
                // os delegates ficam em campos estáticos para o GC não recolher enquanto a DLL os usa
                // o libsm64 imprime cada cópia de DMA do áudio: ignorado (lotava o log)
                debugPrint = s => { };
                playSound = (bits, pos) => SoundPlayed?.Invoke(bits);
                LibSm64.sm64_register_debug_print_function(debugPrint);
                LibSm64.sm64_register_play_sound_function(playSound);

                RawTexture = new byte[LibSm64.TextureWidth * LibSm64.TextureHeight * 4];
                LibSm64.sm64_global_init(rom, RawTexture);
                LibSm64.sm64_audio_init(rom);
                ApplyLeniency();
                Ready = true;
                Plugin.Log.LogInfo("libsm64 ready (Mario cap).");
            }
            catch (Exception e)
            {
                return Fail(e.ToString());
            }
            return Ready;
        }

        /// <summary>
        /// Com teclado e a câmera do Lethal, as janelas do SM64 ficam apertadas demais; aqui elas são
        /// alargadas (ForgivingMoves). Original: wall kick em 2 frames (5 depois do bonk), pulo
        /// duplo/triplo na janela da tabela de aterrissagem e triple jump só acima de velocidade 20.
        /// </summary>
        public static void ApplyLeniency()
        {
            // os mapas do Lethal têm paredes internas finas (duas faces de costas) e vãos baixos
            // (embaixo da nave, dutos): paredes só empurram quem está na frente, e rastejando o Mario
            // passa com ~92 cm de espaço em vez de 1,85 m; no fundo de um "V" de rampas íngremes ele fica de pé
            // (no SM64 escorregaria de um lado para o outro para sempre)
            LibSm64.sm64_set_lc_collision(1, 80f, 1);
            // BLJ facilitado: degrau/rampa até 40 unidades (~0,46 m) abaixo conta como aterrissagem no pulo longo para trás
            LibSm64.sm64_set_lc_blj(ModConfig.MarioEasyBlj.Value ? 40f : 0f);
            if (ModConfig.MarioForgivingMoves.Value)
            {
                LibSm64.sm64_set_leniency(6, 10, 2f, 12f);
            }
            else
            {
                LibSm64.sm64_set_leniency(2, 5, 1f, 20f);
            }
        }

        private static bool Fail(string message)
        {
            Error = message;
            Plugin.Log.LogError("Mario cap disabled: " + message);
            return false;
        }

        /// <summary>
        /// Pacote que acompanha o mod (assets/mario/sm64_data.bin): só os trechos da ROM US que o libsm64 lê
        /// (texturas, animações, áudio), gerado uma vez com tools/mario/test ("pack") e conferido bit a bit
        /// contra a ROM ("digest"). Assim ninguém precisa ter a ROM; ela fica só como alternativa.
        /// </summary>
        private static byte[] LoadDataPack()
        {
            string path = Path.Combine(Assets.ModAssets.Folder, "mario", "sm64_data.bin");
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                using (var f = File.OpenRead(path))
                using (var gz = new System.IO.Compression.GZipStream(f, System.IO.Compression.CompressionMode.Decompress))
                using (var r = new BinaryReader(gz))
                {
                    if (r.ReadUInt32() != 0x4B504D53u || r.ReadInt32() != 1)
                    {
                        Plugin.Log.LogWarning("Mario data pack has an unknown format: " + path);
                        return null;
                    }
                    var rom = new byte[r.ReadInt32()];
                    int regions = r.ReadInt32();
                    for (int i = 0; i < regions; i++)
                    {
                        int start = r.ReadInt32();
                        int length = r.ReadInt32();
                        int read = 0;
                        while (read < length)
                        {
                            int k = r.Read(rom, start + read, length - read);
                            if (k <= 0)
                            {
                                throw new EndOfStreamException();
                            }
                            read += k;
                        }
                    }
                    Plugin.Log.LogInfo("Using the bundled Mario data pack.");
                    return rom;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not read the Mario data pack ({e.Message}).");
                return null;
            }
        }

        private static byte[] LoadRom(out string error)
        {
            error = null;
            // o pacote do mod primeiro; a ROM só se ele faltar
            var pack = LoadDataPack();
            if (pack != null)
            {
                return pack;
            }
            var candidates = new System.Collections.Generic.List<string>();
            string configured = ModConfig.MarioRomPath.Value?.Trim().Trim('"');
            if (!string.IsNullOrEmpty(configured))
            {
                if (Directory.Exists(configured))
                {
                    candidates.AddRange(RomFiles(configured));
                }
                else
                {
                    candidates.Add(configured);
                }
            }
            candidates.AddRange(RomFiles(BepInEx.Paths.ConfigPath));
            foreach (var path in candidates.Distinct())
            {
                if (!File.Exists(path))
                {
                    continue;
                }
                var data = ToBigEndian(File.ReadAllBytes(path));
                if (data != null && Sha1(data) == UsSha1)
                {
                    Plugin.Log.LogInfo("Using SM64 ROM: " + path);
                    return data;
                }
            }
            error = "Mario's data is missing (assets/mario/sm64_data.bin). Reinstall the mod, or set [Mario] RomPath to a Super Mario 64 US ROM.";
            return null;
        }

        private static string[] RomFiles(string dir)
        {
            try
            {
                return Directory.GetFiles(dir).Where(f =>
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext == ".z64" || ext == ".n64" || ext == ".v64";
                }).ToArray();
            }
            catch
            {
                return new string[0];
            }
        }

        /// <summary>.z64 é big-endian; .v64 troca bytes de 2 em 2 e .n64 é little-endian de 4 em 4.</summary>
        private static byte[] ToBigEndian(byte[] rom)
        {
            if (rom.Length < 4)
            {
                return null;
            }
            if (rom[0] == 0x80 && rom[1] == 0x37)
            {
                return rom;
            }
            var o = new byte[rom.Length];
            if (rom[0] == 0x37 && rom[1] == 0x80)
            {
                for (int i = 0; i + 1 < rom.Length; i += 2)
                {
                    o[i] = rom[i + 1];
                    o[i + 1] = rom[i];
                }
                return o;
            }
            if (rom[0] == 0x40 && rom[1] == 0x12)
            {
                for (int i = 0; i + 3 < rom.Length; i += 4)
                {
                    o[i] = rom[i + 3];
                    o[i + 1] = rom[i + 2];
                    o[i + 2] = rom[i + 1];
                    o[i + 3] = rom[i];
                }
                return o;
            }
            return null;
        }

        private static string Sha1(byte[] data)
        {
            using (var sha = SHA1.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            }
        }

        // ------------------------------------------------------------------
        // Coordenadas: SM64 <-> Unity (espelho em X, como na arena do Bowser)
        // ------------------------------------------------------------------

        /// <summary>
        /// Ponto do mundo que é o (0, 0, 0) do SM64. Fica perto do Mario: o código do SM64 ignora
        /// chão abaixo de -11000 unidades (FLOOR_LOWER_LIMIT) e a instalação fica a ~-210 m, que
        /// seriam -18000 unidades a partir do zero do mundo.
        /// </summary>
        public static Vector3 Anchor = Vector3.zero;

        public static Vector3 ToWorld(float x, float y, float z) => Anchor + new Vector3(-x, y, z) * Scale;

        public static Vector3 ToSm64(Vector3 world)
        {
            var d = world - Anchor;
            return new Vector3(-d.x, d.y, d.z) / Scale;
        }

        /// <summary>Ângulo do SM64 em radianos (faceAngle) para o yaw do Unity em graus.</summary>
        public static float FaceAngleToYaw(float radians) => -radians * Mathf.Rad2Deg;
    }
}
