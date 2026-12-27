using System;
using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.World
{
    /// <summary>As três lutas do SM64. O host escolhe pela classe de risco da lua.</summary>
    internal enum BowserStage : byte
    {
        DarkWorld = 1,
        FireSea = 2,
        Sky = 3,
    }

    /// <summary>O que muda de uma arena para outra (posições em unidades do SM64).</summary>
    internal class StageInfo
    {
        public BowserStage Stage;
        public string Title;
        public string ArenaModel;
        public string Music;
        /// <summary>Altura do chão onde a luta acontece (onde o Mario começa).</summary>
        public float FloorY;
        /// <summary>Onde o jogador aparece ao entrar (o Bowser fica do outro lado).</summary>
        public Vector3 Spawn;
        public float SpawnSpread;
        /// <summary>Cano de saída que existe desde o começo (CanoDeSaidaSempre).</summary>
        public Vector3 EdgePipe;
        /// <summary>Cano de saída que aparece no centro quando o Bowser some.</summary>
        public Vector3 CenterPipe;
        public Color LightColor;
        public Color RimLightColor;

        public int Health => Stage == BowserStage.DarkWorld ? ModConfig.HealthBowser1.Value
            : Stage == BowserStage.FireSea ? ModConfig.HealthBowser2.Value : ModConfig.HealthBowser3.Value;

        public static readonly StageInfo DarkWorld = new StageInfo
        {
            Stage = BowserStage.DarkWorld,
            Title = "Bowser in the Dark World",
            ArenaModel = "bowser_1_arena",
            Music = "music_bowser",
            FloorY = 307f,
            Spawn = new Vector3(0f, 307f, 1700f),
            SpawnSpread = 500f,
            EdgePipe = new Vector3(0f, 307f, 2550f),
            CenterPipe = new Vector3(0f, 307f, 0f),
            LightColor = new Color(0.85f, 0.8f, 1f),
            RimLightColor = new Color(1f, 0.78f, 0.45f),
        };

        public static readonly StageInfo FireSea = new StageInfo
        {
            Stage = BowserStage.FireSea,
            Title = "Bowser in the Fire Sea",
            ArenaModel = "bowser_2_arena",
            Music = "music_bowser",
            FloorY = 1229f,
            Spawn = new Vector3(0f, 1229f, 1700f),
            SpawnSpread = 500f,
            // ficam presos na plataforma que inclina (coordenadas da plataforma)
            EdgePipe = new Vector3(0f, 1229f, 2300f),
            CenterPipe = new Vector3(0f, 1229f, 0f),
            LightColor = new Color(1f, 0.75f, 0.6f),
            RimLightColor = new Color(1f, 0.45f, 0.15f),
        };

        public static readonly StageInfo Sky = new StageInfo
        {
            Stage = BowserStage.Sky,
            Title = "Bowser in the Sky",
            ArenaModel = "bowser_3_arena",
            Music = "music_bowser_final",
            FloorY = 307f,
            // o miolo da estrela não cai: entra e sai por ele
            Spawn = new Vector3(0f, 307f, 650f),
            SpawnSpread = 250f,
            EdgePipe = new Vector3(-700f, 307f, 500f),
            CenterPipe = new Vector3(0f, 307f, 0f),
            LightColor = new Color(0.8f, 0.75f, 1f),
            RimLightColor = new Color(0.75f, 0.5f, 1f),
        };

        public static StageInfo Get(BowserStage stage)
        {
            switch (stage)
            {
                case BowserStage.FireSea: return FireSea;
                case BowserStage.Sky: return Sky;
                default: return DarkWorld;
            }
        }

        /// <summary>
        /// Fase para a lua atual: ForcarFase, senão a tabela FasePorRisco pela classe de risco
        /// que o terminal mostra (D, C, B, A, S, S+...).
        /// </summary>
        public static BowserStage ForCurrentMoon()
        {
            int forced = ModConfig.ForceStage.Value;
            if (forced >= 1 && forced <= 3)
            {
                return (BowserStage)forced;
            }
            var level = StartOfRound.Instance != null ? StartOfRound.Instance.currentLevel : null;
            bool eclipsed = level != null && level.currentWeather == LevelWeatherType.Eclipsed;
            if (ModConfig.SkyOnlyOnEclipse.Value && eclipsed)
            {
                return BowserStage.Sky;
            }
            string risk = level != null ? (level.riskLevel ?? "").Trim() : "";
            var table = ParseRiskTable(ModConfig.StageByRisk.Value);
            if (!table.TryGetValue(risk, out var stage))
            {
                // classes que não estão na tabela: qualquer S vira a fase mais difícil
                stage = risk.StartsWith("S", StringComparison.OrdinalIgnoreCase) ? BowserStage.Sky : BowserStage.DarkWorld;
            }
            // o Sky fica reservado para o eclipse
            if (ModConfig.SkyOnlyOnEclipse.Value && stage == BowserStage.Sky)
            {
                stage = BowserStage.FireSea;
            }
            return stage;
        }

        private static Dictionary<string, BowserStage> ParseRiskTable(string text)
        {
            var result = new Dictionary<string, BowserStage>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in (text ?? "").Split(','))
            {
                var kv = part.Split('=');
                if (kv.Length == 2 && int.TryParse(kv[1].Trim(), out int n) && n >= 1 && n <= 3)
                {
                    result[kv[0].Trim()] = (BowserStage)n;
                }
            }
            return result;
        }
    }
}
