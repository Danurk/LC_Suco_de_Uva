using System.Collections.Generic;
using BepInEx.Configuration;
using Unity.Netcode;

namespace BowserMod
{
    /// <summary>
    /// O host manda a config dele para cada cliente quando a partida carrega (junto com o SyncReq do LateJoinSync):
    /// dano, vida, chances, regras... ficam iguais para todos. Preferências de cada um (volumes, luz, teclas,
    /// tremulação das luzes, caminho da ROM, teclas de teste) continuam locais.
    /// Os valores do host valem só na memória: o .cfg do cliente não é gravado e volta ao normal ao sair da partida.
    /// </summary>
    internal static class ConfigSync
    {
        // cabe no limite de 1024 bytes do Net, contando como o Netcode escreve: 2 bytes por letra + 4 do tamanho
        private const int ChunkBytes = 900;

        private static ConfigFile file;
        private static Dictionary<ConfigDefinition, string> localValues;

        /// <summary>Preferências pessoais: nunca vêm do host.</summary>
        private static HashSet<ConfigEntryBase> localOnly;

        private static HashSet<ConfigEntryBase> LocalOnly() => localOnly ?? (localOnly = new HashSet<ConfigEntryBase>
        {
            ModConfig.DebugKeys, ModConfig.MirageVoices, ModConfig.GodModeUnseen, ModConfig.MarioRomPath,
            ModConfig.PortalView, ModConfig.PortalResolution, ModConfig.PortalViewRange,
            ModConfig.MusicVolume, ModConfig.SfxVolume, ModConfig.MarioVolume, ModConfig.MarioVoice, ModConfig.IsaacVolume,
            ModConfig.BackroomsHumVolume, ModConfig.BackroomsAmbienceVolume, ModConfig.BackroomsMusicVolume, ModConfig.BackroomsMusicSeconds,
            ModConfig.BackroomsRadioStatic, ModConfig.BackroomsCameraStatic,
            ModConfig.ArenaLightIntensity, ModConfig.BackroomsLightIntensity, ModConfig.BackroomsLightFlicker, ModConfig.BackroomsPortalBrightness,
            ModConfig.TakeOffKey, ModConfig.LeonSwitchWeaponKey, ModConfig.LeonCaseKey, ModConfig.LeonAimSensitivity,
            ModConfig.MarioForgivingMoves, ModConfig.MarioEasyBlj, ModConfig.CompanyDrillVolume, ModConfig.DepthsDistantSiren, ModConfig.BombchuBlink, ModConfig.MjolnirFlash, ModConfig.SumpFallingPipesVolume,
            ModConfig.BongoLightIntensity, ModConfig.HalcyonMusicVolume, ModConfig.HalcyonAmbienceVolume, ModConfig.RespiteMusicVolume, ModConfig.RespiteAmbienceVolume, ModConfig.VotiveAmbienceVolume, ModConfig.VotiveMusicVolume, ModConfig.SumpAmbienceVolume, ModConfig.SumpMusicVolume, ModConfig.SumpMusicUntil, ModConfig.PyreAmbienceVolume, ModConfig.PyreMusicVolume, ModConfig.PyreInteriorMusicUntil, ModConfig.PyreSolitudeScreams, ModConfig.PyreMultitudeMusic, ModConfig.PyreChoirVolume, ModConfig.PuebloAmbienceVolume, ModConfig.PuebloMusicVolume, ModConfig.GallifreyAmbienceVolume, ModConfig.GallifreyMusicVolume, ModConfig.GallifreyInteriorMusicUntil,
        });

        public static void Init(ConfigFile cfg) => file = cfg;

        public static void Register()
        {
            Net.On("CfgSync", (s, r) =>
            {
                if (Net.IsHost)
                {
                    return;
                }
                r.ReadValueSafe(out bool last);
                r.ReadValueSafe(out ushort count);
                for (int i = 0; i < count; i++)
                {
                    r.ReadValueSafe(out string section);
                    r.ReadValueSafe(out string key);
                    r.ReadValueSafe(out string value);
                    Apply(section, key, value);
                }
                if (last)
                {
                    Vesper.VpWeather.HostSettingsArrived();
                    Plugin.Log.LogInfo("Config: using the host's settings for this game (your .cfg file is not changed).");
                }
            });
        }

        /// <summary>Começo de cada partida (antes de pedir a config): volta aos valores do próprio .cfg.</summary>
        public static void RestoreLocal()
        {
            if (file == null || localValues == null)
            {
                return;
            }
            foreach (var kv in localValues)
            {
                Find(kv.Key)?.SetSerializedValue(kv.Value);
            }
            localValues = null;
            file.SaveOnConfigSet = true;
            Plugin.Log.LogInfo("Config: back to your own settings.");
        }

        /// <summary>Host -> um cliente: todas as opções de jogo, em pedaços.</summary>
        public static void SendTo(ulong client)
        {
            if (file == null || !Net.IsHost)
            {
                return;
            }
            var local = LocalOnly();
            var batch = new List<(string, string, string)>();
            int bytes = 0, sent = 0;
            var entries = new List<ConfigEntryBase>();
            foreach (var kv in file)
            {
                entries.Add(kv.Value);
            }
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (local.Contains(e))
                {
                    continue;
                }
                var item = (e.Definition.Section, e.Definition.Key, e.GetSerializedValue());
                int size = 12 + 2 * (item.Item1.Length + item.Item2.Length + item.Item3.Length);
                if (bytes + size > ChunkBytes && batch.Count > 0)
                {
                    Send(client, batch, false);
                    batch.Clear();
                    bytes = 0;
                }
                batch.Add(item);
                bytes += size;
                sent++;
            }
            Send(client, batch, true);
            Plugin.Log.LogInfo($"Config: sent {sent} settings to client {client}.");
        }

        private static void Send(ulong client, List<(string, string, string)> batch, bool last)
        {
            var copy = batch.ToArray();
            Net.ToClient("CfgSync", client, w =>
            {
                w.WriteValueSafe(last);
                w.WriteValueSafe((ushort)copy.Length);
                foreach (var (section, key, value) in copy)
                {
                    w.WriteValueSafe(section);
                    w.WriteValueSafe(key);
                    w.WriteValueSafe(value);
                }
            });
        }

        private static ConfigEntryBase Find(ConfigDefinition def) =>
            file != null && file.ContainsKey(def) ? file[def] : null;

        private static void Apply(string section, string key, string value)
        {
            var def = new ConfigDefinition(section, key);
            var entry = Find(def);
            if (entry == null || LocalOnly().Contains(entry))
            {
                return;
            }
            if (localValues == null)
            {
                localValues = new Dictionary<ConfigDefinition, string>();
                // daqui em diante nada é gravado no .cfg do cliente
                file.SaveOnConfigSet = false;
            }
            if (!localValues.ContainsKey(def))
            {
                localValues[def] = entry.GetSerializedValue();
            }
            try
            {
                entry.SetSerializedValue(value);
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"Config: could not use the host's {section}.{key} = '{value}': {e.Message}");
            }
        }
    }
}
