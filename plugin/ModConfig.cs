using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;

namespace BowserMod
{
    internal enum FallOffBehavior
    {
        Kill,
        ReturnToFacility,
    }

    /// <summary>Quanto da arena do Bowser in the Sky desaba na última fase.</summary>
    internal enum SkyCollapse
    {
        /// <summary>Como no SM64: os 10 pedaços caem e sobra só a estrela do meio.</summary>
        All,
        /// <summary>Cai um pedaço de cada par: sobra uma ponte até cada bomba.</summary>
        Half,
        /// <summary>Nada cai.</summary>
        None,
    }

    /// <summary>Configuração do mod. Tudo o que aparece para o jogador (chaves e descrições) fica em inglês.</summary>
    internal static class ModConfig
    {
        public static ConfigEntry<float> PipeSpawnChance;
        public static ConfigEntry<bool> ExitPipeBeforeDefeat;
        public static ConfigEntry<FallOffBehavior> FallOff;
        public static ConfigEntry<SkyCollapse> SkyFinalCollapse;
        public static ConfigEntry<int> HealthBowser1;
        public static ConfigEntry<int> HealthBowser2;
        public static ConfigEntry<int> HealthBowser3;
        public static ConfigEntry<int> ForceStage;
        public static ConfigEntry<string> StageByRisk;
        public static ConfigEntry<bool> SkyOnlyOnEclipse;
        public static ConfigEntry<int> LavaDamage;
        public static ConfigEntry<int> ShockwaveDamage;
        public static ConfigEntry<int> ContactDamage;
        public static ConfigEntry<int> FlameDamage;
        public static ConfigEntry<int> LandingDamage;
        public static ConfigEntry<float> ArenaLightIntensity;
        public static ConfigEntry<float> SpinUpSeconds;
        public static ConfigEntry<bool> ForgivingThrow;
        public static ConfigEntry<float> MineHitRadius;
        public static ConfigEntry<float> ThrowLift;
        public static ConfigEntry<float> AimAssist;
        public static ConfigEntry<bool> DebugKeys;
        public static ConfigEntry<bool> HintPopups;
        public static ConfigEntry<float> InteriorTraps;
        public static ConfigEntry<int> InteriorDoors;
        public static ConfigEntry<bool> HalcyonShadow;
        public static ConfigEntry<float> HalcyonMoonChance;
        public static ConfigEntry<bool> HalcyonShadowLeavesBody;
        public static ConfigEntry<bool> HalcyonRelics;
        public static ConfigEntry<int> HalcyonHeartValue, VotiveFalconValue;
        public static ConfigEntry<float> HalcyonHeartTideSeconds, VotiveInteriorMusicUntil;
        public static ConfigEntry<float> HalcyonShadowAggression;
        public static ConfigEntry<float> HalcyonFoxChance, RespiteFoxChance;
        public static ConfigEntry<bool> SkinwalkerVoices, MirageVoices;
        public static ConfigEntry<int> HalcyonMaxJaguars;
        public static ConfigEntry<int> HalcyonMaxHawks;
        public static ConfigEntry<int> HalcyonInteriorWeight;
        public static ConfigEntry<bool> HalcyonTrap;
        public static ConfigEntry<float> HalcyonTrapSeconds;
        public static ConfigEntry<bool> HalcyonLeviathan;
        public static ConfigEntry<float> HalcyonLeviathanAggression;
        public static ConfigEntry<float> HalcyonInteriorMusicUntil;
        public static ConfigEntry<float> HalcyonAloneMinutes;
        public static ConfigEntry<float> GravitySuitChance;
        public static ConfigEntry<int> TankPrice;
        public static ConfigEntry<float> TankSeconds;
        public static ConfigEntry<float> HalcyonMusicVolume;
        public static ConfigEntry<float> HalcyonAmbienceVolume;
        public static ConfigEntry<float> RespiteNightLength;
        public static ConfigEntry<int> RespiteInteriorWeight;
        public static ConfigEntry<bool> RespiteDimmingLamps;
        public static ConfigEntry<int> RespiteTownLoot;
        public static ConfigEntry<int> RespiteRainChance, RespiteFogChance;
        public static ConfigEntry<float> RespiteMusicVolume;
        public static ConfigEntry<float> RespiteAmbienceVolume;
        public static ConfigEntry<float> VotiveAmbienceVolume, VotiveMusicVolume;
        public static ConfigEntry<int> VotiveOutsideLoot;
        public static ConfigEntry<int> VotiveInteriorWeight;
        public static ConfigEntry<bool> VotiveWalker;
        public static ConfigEntry<bool> VotiveIdol;
        public static ConfigEntry<float> VotiveIdolMercy;
        public static ConfigEntry<int> OldBirdDays;
        public static ConfigEntry<int> PyreChoirChance, PyreSolitudeChance, PyreMultitudeDoors, PyreCinderValue;
        public static ConfigEntry<float> PyreMultitudePace, PyreMultitudeMusic;
        public static ConfigEntry<float> PyreSolitudeSeconds, PyreSolitudeGrip;
        public static ConfigEntry<bool> PyreSolitudeScreams;
        public static ConfigEntry<float> PyreChoirHunger, PyreChoirVolume;
        public static ConfigEntry<int> PyreInteriorWeight;
        public static ConfigEntry<int> SumpInteriorWeight;
        public static ConfigEntry<int> SumpTitanWeight;
        public static ConfigEntry<float> SumpAmbienceVolume, SumpMusicVolume, SumpMusicUntil;
        public static ConfigEntry<bool> SumpDrownedMachines;
        public static ConfigEntry<bool> SumpDuctNoises;
        public static ConfigEntry<float> SumpFanSeconds, SumpFallingPipesVolume;
        public static ConfigEntry<int> SumpFallingPipes;
        public static ConfigEntry<float> SumpDrySeconds;
        public static ConfigEntry<int> PyreJetDamage;
        public static ConfigEntry<float> PyreSluiceSeconds;
        public static ConfigEntry<float> VotiveFloorSeconds;
        public static ConfigEntry<float> GallifreyAmbienceVolume, GallifreyMusicVolume, GallifreyInteriorMusicUntil;
        public static ConfigEntry<float> GallifreyDayLength;
        public static ConfigEntry<int> GallifreyOutsideLoot;
        public static ConfigEntry<int> GallifreyInteriorWeight, GallifreyAngels, GallifreyAngelMercy, GallifreyAngelCompany, GallifreyBellWakes, GallifreyEyeValue;
        public static ConfigEntry<float> GallifreyBlinkSeconds, GallifreyBellSeconds, GallifreyGangwaySeconds, GallifreyOrrerySeconds, GallifreyPendulumSeconds, GallifreyBrakeSeconds, GallifreyBoxFollower;
        public static ConfigEntry<bool> GallifreyMachines;
        public static ConfigEntry<float> PuebloAmbienceVolume, PuebloMusicVolume;
        public static ConfigEntry<int> PuebloOutsideLoot;
        public static ConfigEntry<int> PuebloFireDamage;
        public static ConfigEntry<int> PuebloGanados, PuebloGanadoHealth;
        public static ConfigEntry<float> PuebloGanadoDamage, PuebloGanadoSpeed;
        public static ConfigEntry<float> PyreAmbienceVolume, PyreMusicVolume, PyreInteriorMusicUntil;
        public static ConfigEntry<int> PyreOutsideLoot;
        public static ConfigEntry<int> PyreBurnDamage;
        public static ConfigEntry<bool> PyreRisingLava;
        public static ConfigEntry<int> PyreSpringHealing;
        public static ConfigEntry<bool> PaleOneEnabled;
        public static ConfigEntry<int> PaleOneChance, PaleOneCompany;
        public static ConfigEntry<float> PaleOneSpeed;
        public static ConfigEntry<float> PaleOneAggression;
        public static ConfigEntry<bool> PaleOneOutside;
        public static ConfigEntry<float> PaleOneStruggle;
        public static ConfigEntry<float> PaleOneStruggleAlone;
        public static ConfigEntry<float> PaleOneGrip;
        public static ConfigEntry<bool> PaleOneDeathFrees;
        public static ConfigEntry<bool> AbyssWatcherEnabled;
        public static ConfigEntry<float> AbyssWatcherChance;
        public static ConfigEntry<float> AbyssWatcherNightStart;
        public static ConfigEntry<int> AbyssWatcherHealth;
        public static ConfigEntry<int> AbyssWatcherDamage;
        public static ConfigEntry<int> AbyssWatcherPoise;
        public static ConfigEntry<int> AbyssWatcherCompanions;
        public static ConfigEntry<int> AbyssWatcherCompanionHealth;
        public static ConfigEntry<int> AbyssWatcherInfightDamage;
        public static ConfigEntry<bool> AbyssWatcherFightsMonsters;
        public static ConfigEntry<int> AbyssWatcherMonsterDamage;
        public static ConfigEntry<int> SoulValueMin;
        public static ConfigEntry<int> SoulValueMax;
        public static ConfigEntry<bool> SoulAttractsMonsters;
        public static ConfigEntry<bool> ReaperEnabled;
        public static ConfigEntry<float> ReaperDayFraction;
        public static ConfigEntry<float> ReaperSpeed;
        public static ConfigEntry<int> ReaperDamage;
        public static ConfigEntry<int> ReaperShotDamage;
        public static ConfigEntry<float> ReaperHeatRiserSeconds;
        public static ConfigEntry<float> ReaperHeatRiserRate;
        public static ConfigEntry<float> BackroomsChance;
        public static ConfigEntry<float> BackroomsLightIntensity;
        public static ConfigEntry<bool> BackroomsLightFlicker;
        public static ConfigEntry<float> BackroomsHumVolume;
        public static ConfigEntry<float> BackroomsAmbienceVolume;
        public static ConfigEntry<float> BackroomsMusicVolume;
        public static ConfigEntry<float> BackroomsMusicSeconds;
        public static ConfigEntry<int> BackroomsScrapCount;
        public static ConfigEntry<float> BackroomsScrapValue;
        public static ConfigEntry<int> BackroomsMoonScrapCount;
        public static ConfigEntry<int> BackroomsExitCount;
        public static ConfigEntry<float> BackroomsRadioStatic;
        public static ConfigEntry<float> BackroomsCameraStatic;
        public static ConfigEntry<bool> BackroomsMonitorRoute;
        public static ConfigEntry<bool> GodModeUnseen;
        public static ConfigEntry<int> BackroomsMonsterCount;
        public static ConfigEntry<float> BackroomsFirstMonster;
        public static ConfigEntry<float> BackroomsMonsterInterval;
        public static ConfigEntry<bool> BackroomsBarber;
        public static ConfigEntry<bool> BackroomsBracken;
        public static ConfigEntry<bool> BackroomsDressGirl;
        public static ConfigEntry<bool> BackroomsMasked;
        public static ConfigEntry<float> BackroomsDressGirlWeight;
        public static ConfigEntry<bool> BackroomsCoilHead;
        public static ConfigEntry<bool> BackroomsThumper;
        public static ConfigEntry<bool> BackroomsHoardingBug;
        public static ConfigEntry<bool> BackroomsSpider;
        public static ConfigEntry<bool> BackroomsSnareFlea;
        public static ConfigEntry<bool> BackroomsHygrodere;
        public static ConfigEntry<bool> BackroomsNutcracker;
        public static ConfigEntry<bool> BackroomsButler;
        public static ConfigEntry<bool> BackroomsJester;
        public static ConfigEntry<float> BackroomsTeleporterFail;
        public static ConfigEntry<float> BackroomsPortalChance;
        public static ConfigEntry<bool> BackroomsRadioVoice;
        public static ConfigEntry<float> BackroomsPortalBrightness;
        public static ConfigEntry<bool> PortalView;
        public static ConfigEntry<float> PortalResolution;
        public static ConfigEntry<float> PortalViewRange;
        public static ConfigEntry<bool> BackroomsForceYellowRoom;
        public static ConfigEntry<bool> KitasanEnabled;
        public static ConfigEntry<bool> MidasTempleEnabled;
        public static ConfigEntry<bool> CompanyDrillEnabled;
        public static ConfigEntry<float> CompanyDrillSpinUp;
        public static ConfigEntry<float> CompanyDrillSpeed;
        public static ConfigEntry<int> DepthsVariation;
        public static ConfigEntry<float> CompanyDrillSeconds;
        public static ConfigEntry<float> CompanyDrillVolume;
        public static ConfigEntry<bool> DepthsDistantSiren;
        public static ConfigEntry<int> GrenadePrice;
        public static ConfigEntry<int> MjolnirRarity, MjolnirValueMin, MjolnirValueMax, MjolnirForce;
        public static ConfigEntry<float> MjolnirCharge, MjolnirRadius;
        public static ConfigEntry<bool> MjolnirFlash, MjolnirInside;
        public static ConfigEntry<int> ArtefactRarity, ArtefactValueMin, ArtefactValueMax;
        public static ConfigEntry<float> ArtefactSeek, ArtefactRest, ArtefactGirlRange, ArtefactGirlAway;
        public static ConfigEntry<float> GrenadeFuse;
        public static ConfigEntry<float> GrenadeThrowSpeed;
        public static ConfigEntry<float> GrenadeKillRadius;
        public static ConfigEntry<float> GrenadeDamageRadius;
        public static ConfigEntry<int> GrenadeDamage;
        public static ConfigEntry<int> BombchuPrice;
        public static ConfigEntry<float> BombchuFuse;
        public static ConfigEntry<float> BombchuSpeed;
        public static ConfigEntry<float> BombchuKillRadius;
        public static ConfigEntry<float> BombchuDamageRadius;
        public static ConfigEntry<int> BombchuDamage;
        public static ConfigEntry<bool> BombchuBlink;

        public static ConfigEntry<float> BongoPitChance;
        public static ConfigEntry<int> BongoHealth;
        public static ConfigEntry<float> BongoVulnerableSeconds;
        public static ConfigEntry<float> BongoDamageScale;
        public static ConfigEntry<float> BongoDrumBounce;
        public static ConfigEntry<int> BongoFallDamage;
        public static ConfigEntry<bool> BongoExitBeforeDefeat;
        public static ConfigEntry<int> BongoHeartValueMin;
        public static ConfigEntry<int> BongoHeartValueMax;
        public static ConfigEntry<float> BongoLightIntensity;

        public static ConfigEntry<string> MidasBaseTile;
        public static ConfigEntry<bool> MidasForceMines;
        public static ConfigEntry<float> MidasCurseChance, MidasCurseGlint;
        public static ConfigEntry<int> MidasCreatureValueMin, MidasCreatureValueMax;
        public static ConfigEntry<int> MidasStatueValueMin;
        public static ConfigEntry<int> MidasStatueValueMax;
        public static ConfigEntry<float> KitasanDayChance;
        public static ConfigEntry<int> KitasanCalls;
        public static ConfigEntry<int> KitasanDamage;
        public static ConfigEntry<float> KitasanSpeed;
        public static ConfigEntry<float> KitasanScale;
        public static ConfigEntry<float> MusicVolume;
        public static ConfigEntry<float> SfxVolume;
        public static ConfigEntry<bool> MarioVoice;
        public static ConfigEntry<float> PipeRimHeight;
        public static ConfigEntry<float> PipePull;
        public static ConfigEntry<string> MarioRomPath;
        public static ConfigEntry<float> MarioVolume;
        public static ConfigEntry<int> MarioDamagePerWedge;
        public static ConfigEntry<float> MarioCapRecoverSeconds;
        public static ConfigEntry<int> MarioCapPrice;
        public static ConfigEntry<int> MarioHitForce;
        public static ConfigEntry<float> MarioHitKnockback;
        public static ConfigEntry<int> MarioGrabDamage;
        public static ConfigEntry<int> MarioDogBiteDamage;
        public static ConfigEntry<int> MarioDogHits;
        public static ConfigEntry<int> MarioGiantHits;
        public static ConfigEntry<int> MarioOldBirdHits;
        public static ConfigEntry<int> MarioKickDamage;
        public static ConfigEntry<int> MarioMaxWedgesPerHit;
        public static ConfigEntry<float> MarioHitStun;
        public static ConfigEntry<float> MarioSquishMaxHeight;
        public static ConfigEntry<float> MarioSquishStunSeconds;
        public static ConfigEntry<bool> MarioForgivingMoves;
        public static ConfigEntry<bool> MarioEasyBlj;
        public static ConfigEntry<bool> RewardsEnabled;
        public static ConfigEntry<int> IsaacRarity;
        public static ConfigEntry<int> IsaacValueMin;
        public static ConfigEntry<int> IsaacValueMax;
        public static ConfigEntry<float> IsaacVolume;
        public static ConfigEntry<float> IsaacDanceSpeed;
        public static ConfigEntry<bool> IsaacAttractsMonsters;
        public static ConfigEntry<UnityEngine.InputSystem.Key> TakeOffKey;
        public static ConfigEntry<int> LeonJacketPrice;
        public static ConfigEntry<int> LeonMagazine;
        public static ConfigEntry<int> LeonGunDamage;
        public static ConfigEntry<int> LeonKnifeDamage;
        public static ConfigEntry<int> LeonKickDamage;
        public static ConfigEntry<int> LeonSuplexDamage;
        public static ConfigEntry<float> LeonStunChance;
        public static ConfigEntry<float> LeonAimSensitivity;
        public static ConfigEntry<int> LeonShotgunShells;
        public static ConfigEntry<int> LeonShotgunDamage;
        public static ConfigEntry<float> LeonShotgunStunChance;
        public static ConfigEntry<UnityEngine.InputSystem.Key> LeonSwitchWeaponKey;
        public static ConfigEntry<UnityEngine.InputSystem.Key> LeonCaseKey;
        public static ConfigEntry<float> LeonBowserStunHits;
        public static ConfigEntry<float> LeonBowserStunSeconds;
        public static ConfigEntry<float> LeonBowserRideSeconds;
        public static ConfigEntry<int> LeonBowserStabs;
        public static ConfigEntry<int> LeonBowserShakeOffDamage;
        public static ConfigEntry<float> LeonBowserRideHeight;
        public static ConfigEntry<int> PenguinRarity;
        public static ConfigEntry<int> PenguinValueMin;
        public static ConfigEntry<int> PenguinValueMax;
        public static ConfigEntry<float> PenguinPatienceSeconds;
        public static ConfigEntry<float> PenguinOverRockSeconds;
        public static ConfigEntry<bool> PenguinWanders;
        public static ConfigEntry<int> KeyValueDarkWorldMin;
        public static ConfigEntry<int> KeyValueDarkWorldMax;
        public static ConfigEntry<int> KeyValueFireSeaMin;
        public static ConfigEntry<int> KeyValueFireSeaMax;
        public static ConfigEntry<int> StarValueMin;
        public static ConfigEntry<int> StarValueMax;

        /// <summary>Settings of packages that are not installed go where nobody sees them, with their defaults.</summary>
        private class Sorted
        {
            public ConfigFile Mine, Unused;

            public ConfigEntry<T> Bind<T>(string section, string key, T value, string text) => (Modules.Section(section) ? Mine : Unused).Bind(section, key, value, text);

            public ConfigEntry<T> Bind<T>(string section, string key, T value, ConfigDescription text) => (Modules.Section(section) ? Mine : Unused).Bind(section, key, value, text);
        }

        public static void Bind(ConfigFile file)
        {
            var unused = new ConfigFile(System.IO.Path.Combine(BepInEx.Paths.CachePath, "SucoDeUva.unused"), false) { SaveOnConfigSet = false };
            var cfg = new Sorted { Mine = file, Unused = unused };
            // test switches and what is not finished: in the store's build they keep their defaults and stand in nobody's file
            var lab = file;
#if STORE
            lab = unused;
#endif
            PipeSpawnChance = cfg.Bind("Pipe", "SpawnChance", 0.35f,
                "Chance (0 to 1) that the green pipe spawns inside the facility on each moon. Decided by the host.");
            PipeRimHeight = cfg.Bind("Pipe", "RimHeight", 0.2f,
                "Height (m) of the facility pipe rim above the floor. Anyone who steps into the opening gets sucked into the arena.");
            PipePull = cfg.Bind("Pipe", "PullStrength", 1f,
                "How strongly the facility pipe pulls in players walking nearby (0 = off).");

            ForceStage = cfg.Bind("Stages", "ForceStage", 0,
                "0 = pick by moon. 1, 2 or 3 = always that fight (Dark World, Fire Sea, Sky).");
            StageByRisk = cfg.Bind("Stages", "StageByRiskLevel", "Safe=1,D=1,C=1,B=2,A=2,S=3,S+=3,S++=3,S+++=3",
                "Moon risk level (as shown in the terminal) = Bowser fight. Levels not listed: S... becomes 3, anything else 1.");
            SkyOnlyOnEclipse = cfg.Bind("Stages", "SkyOnlyOnEclipse", true,
                "If true, Bowser in the Sky only shows up on eclipsed moons (any risk level), and moons that would get it otherwise " +
                "get the Fire Sea instead.");

            ExitPipeBeforeDefeat = cfg.Bind("Arena", "ExitPipeAlways", false,
                "If true, the arena has an exit pipe from the start (for testing). Normally the only way out is the center pipe " +
                "that appears when Bowser is defeated.");
            FallOff = cfg.Bind("Arena", "OnFallOff", FallOffBehavior.Kill,
                "What happens to players who fall off the platform: Kill or ReturnToFacility (back to the facility pipe).");
            // chave nova (antes SkyFinalCollapse, padrão Half): volta ao colapso original
            SkyFinalCollapse = cfg.Bind("Arena", "SkyCollapse", SkyCollapse.All,
                "How much of the Bowser in the Sky arena breaks apart in the final phase. All = like SM64 (only the center star is left, " +
                "the bombs are far away). Half = one piece next to each bomb stays, so you can walk up to it. None = nothing falls.");
            ArenaLightIntensity = cfg.Bind("Arena", "LightIntensity", 1f,
                "Multiplier for the arena lights, in case it looks too dark or too bright.");

            HealthBowser1 = cfg.Bind("Bowser", "HealthDarkWorld", 1, "Bombs needed to defeat Bowser in the Dark World (original: 1).");
            HealthBowser2 = cfg.Bind("Bowser", "HealthFireSea", 1, "Bombs needed to defeat Bowser in the Fire Sea (original: 1).");
            HealthBowser3 = cfg.Bind("Bowser", "HealthSky", 3, "Bombs needed to defeat Bowser in the Sky (original: 3).");
            ContactDamage = cfg.Bind("Bowser", "ContactDamage", 30, "Damage for touching Bowser.");
            FlameDamage = cfg.Bind("Bowser", "FlameDamage", 20, "Damage per flame.");
            LandingDamage = cfg.Bind("Bowser", "LandingDamage", 25, "Damage from his jump landing when you are close (Dark World).");
            LavaDamage = cfg.Bind("Bowser", "LavaDamage", 30, "Damage for touching the lava in the Fire Sea (you get launched upwards).");
            ShockwaveDamage = cfg.Bind("Bowser", "ShockwaveDamage", 25, "Damage from the Sky shockwave (jump over it).");

            SpinUpSeconds = cfg.Bind("Throw", "SecondsToFullSpin", 3.5f,
                "Seconds holding A or D until the spin reaches full strength. It starts slow and builds momentum. Higher = heavier Bowser.");
            ForgivingThrow = cfg.Bind("Throw", "ForgivingThrow", true,
                "In SM64 the throw only gets its big 2.5x boost above ~94% spin. If true, the boost ramps up smoothly from 70% instead.");
            MineHitRadius = cfg.Bind("Throw", "BombHitRadius", 1000f,
                "How close (in SM64 units) a thrown Bowser has to get to a bomb to set it off. Original: 800.");
            ThrowLift = cfg.Bind("Throw", "ThrowArc", 55f,
                "Upward speed of a full-strength throw, in SM64 units per frame (weaker throws get less). 0 = flat like the original.");
            AimAssist = cfg.Bind("Throw", "AimAssistDegrees", 20f,
                "If a bomb is within this many degrees of the direction you let go, Bowser flies towards it. 0 = off.");

            RewardsEnabled = cfg.Bind("Rewards", "Enabled", true,
                "Defeating Bowser drops a scrap item: Bowser's Key (Dark World, Fire Sea) or the Grand Star (Sky).");
            KeyValueDarkWorldMin = cfg.Bind("Rewards", "KeyValueDarkWorldMin", 80, "Minimum value of the key from Bowser in the Dark World.");
            KeyValueDarkWorldMax = cfg.Bind("Rewards", "KeyValueDarkWorldMax", 130, "Maximum value of the key from Bowser in the Dark World.");
            KeyValueFireSeaMin = cfg.Bind("Rewards", "KeyValueFireSeaMin", 160, "Minimum value of the key from Bowser in the Fire Sea.");
            KeyValueFireSeaMax = cfg.Bind("Rewards", "KeyValueFireSeaMax", 240, "Maximum value of the key from Bowser in the Fire Sea.");
            StarValueMin = cfg.Bind("Rewards", "GrandStarValueMin", 350, "Minimum value of the Grand Star from Bowser in the Sky.");
            StarValueMax = cfg.Bind("Rewards", "GrandStarValueMax", 500, "Maximum value of the Grand Star from Bowser in the Sky.");

            IsaacRarity = cfg.Bind("Isaac", "Rarity", 12,
                "How often the dancing Isaac shows up as scrap inside the facility, on every moon (vanilla scrap uses roughly 1 to 100; 0 = never). Needs a restart.");
            IsaacValueMin = cfg.Bind("Isaac", "ValueMin", 250,
                "Minimum value, on the same scale as vanilla items (the game multiplies it by about 0.4, so 250 is ~100 credits). Needs a restart.");
            IsaacValueMax = cfg.Bind("Isaac", "ValueMax", 500, "Maximum value, same scale as ValueMin. Needs a restart.");
            // chave nova (antes Volume, 0.8): a música ficou mais baixa por padrão
            IsaacVolume = cfg.Bind("Isaac", "SongVolume", 0.45f, "Volume of the Specialist song Isaac is always playing.");
            IsaacAttractsMonsters = cfg.Bind("Isaac", "AttractsMonsters", true,
                "If true, monsters can hear Isaac's music, like a boombox that is switched on.");
            LeonJacketPrice = cfg.Bind("Leon", "BadgePrice", 350,
                "Price of Leon's R.P.D. badge in the store (needs a restart). Hold [LMB] with it to pin it on and play as Leon from the original " +
                "Resident Evil 4 (tank controls, over-the-shoulder aiming); hold TakeOffKey ([H] by default) to take it off; it goes back to your inventory.");
            LeonMagazine = cfg.Bind("Leon", "PunisherMagazine", 10, "Rounds in the Punisher's magazine ([R] reloads; the reserve is unlimited).");
            LeonGunDamage = cfg.Bind("Leon", "GunDamage", 1, "Damage of a Punisher shot on a monster (the shovel does 1). A shot goes through up to 2 monsters.");
            LeonKnifeDamage = cfg.Bind("Leon", "KnifeDamage", 1, "Damage of a knife slash.");
            LeonKickDamage = cfg.Bind("Leon", "KickDamage", 2, "Damage of the roundhouse kick on a stunned monster (it also pushes monsters back).");
            LeonSuplexDamage = cfg.Bind("Leon", "SuplexDamage", 4, "Damage of the suplex on a stunned monster (from behind).");
            LeonStunChance = cfg.Bind("Leon", "StunChance", 0.35f, "Chance (0-1) that a shot stuns a monster for 2.5 s, so Leon can kick or suplex it with [E].");
            LeonAimSensitivity = cfg.Bind("Leon", "AimSensitivity", 1f, "Mouse sensitivity while aiming or turning with the knife, on top of the game's own setting.");
            LeonShotgunShells = cfg.Bind("Leon", "ShotgunShells", 6, "Shells in the Shotgun ([R] reloads them all at once; the reserve is unlimited).");
            LeonShotgunDamage = cfg.Bind("Leon", "ShotgunDamage", 4,
                "Damage of a Shotgun blast when all 13 pellets hit a monster up close (the shovel does 1). Fewer pellets do less, " +
                "and pellets lose strength past 6 m (none past 12 m). Every hit has at least 1.");
            LeonShotgunStunChance = cfg.Bind("Leon", "ShotgunStunChance", 0.6f,
                "Chance (0-1) that a Shotgun blast stuns a monster it hits for 2.5 s, so Leon can kick or suplex it with [E].");
            LeonCaseKey = cfg.Bind("Leon", "CaseKey", UnityEngine.InputSystem.Key.I,
                "Opens Leon's attaché case (10x6 blocks, like Resident Evil 4). Holding an item, it opens with that item ready to be put away. " +
                "Leon picks items up with [E] (Take) and places them in the case himself; the case has no slot limit, only its blocks.");
            LeonBowserStunHits = cfg.Bind("Leon", "BowserStunHits", 12f,
                "Leon fights Bowser like El Gigante in Resident Evil 4: this many Punisher hits knock Bowser down " +
                "(a headshot counts double, a point-blank Shotgun blast about 4, a knife slash 1, a kick 2). The count slowly goes back down " +
                "(one hit every 1.5 s), so keep shooting.");
            LeonBowserStunSeconds = cfg.Bind("Leon", "BowserStunSeconds", 6f,
                "How long Bowser stays down after Leon knocks him over. Press [E] next to him to climb on his shell.");
            LeonBowserRideSeconds = cfg.Bind("Leon", "BowserRideSeconds", 5f,
                "Once Leon climbs on Bowser's shell he has at least this long to finish stabbing before Bowser gets up.");
            LeonBowserStabs = cfg.Bind("Leon", "BowserStabs", 6,
                "Knife stabs ([LMB]) on Bowser's shell to take one of his lives (like a bomb). Too slow and Bowser shakes Leon off.");
            LeonBowserShakeOffDamage = cfg.Bind("Leon", "BowserShakeOffDamage", 20,
                "Damage Leon takes when Bowser gets up with him still on the shell.");
            LeonBowserRideHeight = cfg.Bind("Leon", "BowserRideHeight", 1.6f,
                "How high (meters) Leon stands on top of the fallen Bowser.");
            LeonSwitchWeaponKey = cfg.Bind("Leon", "SwitchWeaponKey", UnityEngine.InputSystem.Key.X,
                "Switches between the Punisher and the Shotgun (not while aiming). Leon carries the Shotgun in his hands, like in Resident Evil 4.");
            PenguinRarity = cfg.Bind("Penguin", "Rarity", 15,
                "How often the baby penguin (SM64's Tuxie) shows up as two-handed scrap inside the facility, on every moon " +
                "(vanilla scrap uses roughly 1 to 100; 0 = never). Needs a restart.");
            // chaves novas (antes ValueMin 120 / ValueMax 220): ele ficou bem mais trabalhoso e vale bem mais
            PenguinValueMin = cfg.Bind("Penguin", "RewardMin", 450,
                "Minimum value, on the same scale as vanilla items (the game multiplies it by about 0.4, so 450 is ~180 credits). " +
                "High on purpose: the penguin is a lot of work. Needs a restart.");
            PenguinValueMax = cfg.Bind("Penguin", "RewardMax", 750, "Maximum value, same scale as RewardMin. Needs a restart.");
            PenguinPatienceSeconds = cfg.Bind("Penguin", "PatienceSeconds", 15f,
                "The baby penguin wants attention all the time, anywhere (the ship too): only rocking it counts ([LMB] held while carrying it). " +
                "After this many seconds without being rocked, on the floor or in your arms, it starts crying (monsters hear it). " +
                "Once it cries, rocking it for 2.5 s calms it down. Getting hurt while holding it scares it. Put away in Leon's attaché case it is ignored too.");
            PenguinOverRockSeconds = cfg.Bind("Penguin", "OverRockSeconds", 4f,
                "Rocking it non-stop for longer than this makes it cry too: rock it in short bursts.");
            PenguinWanders = cfg.Bind("Penguin", "Wanders", true,
                "If true, the penguin waddles around on its own when put down (in the ship too), like Tuxie in SM64 (faster while crying).");
            IsaacDanceSpeed = cfg.Bind("Isaac", "DanceSpeed", 0.5f,
                "Dance speed. 0.5 matches The Binding of Isaac (30 animation frames per second); 1 is twice as fast.");

            MusicVolume = cfg.Bind("Audio", "MusicVolume", 0.6f, "Arena music volume (0 = off).");
            SfxVolume = cfg.Bind("Audio", "SoundVolume", 1f, "Volume of the SM64 sound effects (Bowser, bombs, pipes).");
            MarioVoice = cfg.Bind("Audio", "MarioVoice", true,
                "Whoever grabs and throws Bowser speaks like Mario (\"Hrmm\", \"So long-a Bowser!\").");

            MarioRomPath = cfg.Bind("Mario", "RomPath", "",
                "Optional, only used if Mario's data bundled with the mod (assets/mario) is missing. " +
                "Path to a Super Mario 64 US ROM (.z64/.n64/.v64), or a folder with it.");
            MarioVolume = cfg.Bind("Mario", "Volume", 0.7f, "Volume of Mario's voice and sounds.");
            MarioForgivingMoves = cfg.Bind("Mario", "ForgivingMoves", true,
                "Wider timing for wall kicks (6 frames instead of 2), double/triple jumps (twice the landing window), " +
                "triple jump from a lower speed (12 instead of 20), and a short jump buffer. False = exact SM64 timing.");
            MarioEasyBlj = cfg.Bind("Mario", "EasyBLJ", true,
                "Backwards long jump (BLJ), the SM64 speed glitch: long jump, hold back in the air, then hold Crouch and keep Jump held " +
                "while going backwards up stairs or a ramp. Lethal's steps are tiny for Mario and many stairs are smooth ramps, so " +
                "true = rising ground behind Mario counts as a landing (like SM64's big steps) and holding Jump re-jumps on every landing. " +
                "Flat ground still doesn't build speed. False = only SM64's original code (you must mash Jump; rarely works on Lethal stairs).");
            // chave nova (antes DamagePerWedge, 15): um golpe comum tirava duas fatias
            MarioDamagePerWedge = cfg.Bind("Mario", "WedgeDamage", 25,
                "Mario has SM64's power meter (8 wedges). A hit takes one wedge per this much Lethal damage (rounded up, at least 1) " +
                "and knocks Mario back with a moment of invincibility, without touching the player's health. When a hit or a fall " +
                "would empty the meter (or an instant kill), the cap is destroyed and the player takes that damage (a fall: this much per wedge). " +
                "Instant kills still kill. Wearing the cap inside the ship heals one wedge every 2 seconds.");
            MarioCapRecoverSeconds = cfg.Bind("Mario", "CapRecoverSeconds", 15f,
                "A cap taken off with TakeOffKey keeps Mario's power meter (putting it back on doesn't refill it). " +
                "While nobody wears it, it recovers one wedge every this many seconds.");
            MarioHitForce = cfg.Bind("Mario", "HitForce", 1,
                "Damage of Mario's punches, kicks, stomps and dives on monsters (the shovel does 1). Ground pound does double.");
            MarioSquishMaxHeight = cfg.Bind("Mario", "SquishMaxHeight", 2.6f,
                "A ground pound landing on top of a monster up to this tall (meters) squishes it flat like a Goomba: " +
                "it dies if it can die, otherwise it stays flat and stunned for SquishStunSeconds. Taller monsters only take the double damage.");
            MarioSquishStunSeconds = cfg.Bind("Mario", "SquishStunSeconds", 4f,
                "How long a squished monster that can't die stays flat and stunned.");
            MarioHitKnockback = cfg.Bind("Mario", "HitKnockback", 2f,
                "How far (meters) Mario's punches, kicks and dives push a monster back, like SM64's Bullies, with their sound. " +
                "Big monsters are pushed less. 0 = no push (the sound still plays).");
            MarioGrabDamage = cfg.Bind("Mario", "GrabDamage", 45,
                "A Forest Keeper can't grab Mario: the grab becomes a hit that takes power meter wedges (one per WedgeDamage) " +
                "and throws Mario back. If that would empty the meter, the cap is destroyed and the employee takes this damage instead of being eaten.");
            MarioDogBiteDamage = cfg.Bind("Mario", "DogBiteDamage", 50,
                "An Eyeless Dog can't kill Mario on touch: it bites for this much (wedges, one per WedgeDamage) and throws him back, at most once every 2 seconds. " +
                "If that would empty the meter, the cap is destroyed and the employee takes this damage instead of dying on the spot.");
            MarioKickDamage = cfg.Bind("Mario", "NutcrackerKickDamage", 40,
                "A Nutcracker's kick doesn't kill Mario: it hits for this much (wedges, one per WedgeDamage) and throws him back. " +
                "If that would empty the meter, the cap is destroyed and the employee takes this damage.");
            MarioMaxWedgesPerHit = cfg.Bind("Mario", "MaxWedgesPerHit", 4,
                "The most wedges (out of 8) a single hit can take, however strong it is, like a Nutcracker's shotgun blast. " +
                "A hit that takes the last wedges still destroys the cap and hurts the employee for its full damage.");
            MarioHitStun = cfg.Bind("Mario", "HitStunSeconds", 0.8f,
                "Seconds a monster is stunned by Mario's punches, kicks and dives (big monsters less; at most once every 3 seconds per monster). 0 = no stun.");
            MarioDogHits = cfg.Bind("Mario", "EyelessDogHits", 3, "Hits for Mario to kill an Eyeless Dog (ground pounds count double). 0 = normal damage.");
            MarioGiantHits = cfg.Bind("Mario", "ForestKeeperHits", 5, "Hits for Mario to kill a Forest Keeper (ground pounds count double). 0 = normal damage.");
            MarioOldBirdHits = cfg.Bind("Mario", "OldBirdHits", 4, "Hits for Mario to blow up an Old Bird, which nothing else can destroy (ground pounds count double).");
            // chave nova (antes CapPrice, 250): o boné ficou bem mais forte
            MarioCapPrice = cfg.Bind("Mario", "CapCost", 600,
                "Price of Mario's cap in the store (needs a restart). Hold [LMB] with it to put it on and become Mario; " +
                "if Mario's power meter runs out the cap is destroyed, holding TakeOffKey ([H] by default) takes it off and it goes back to your inventory.");

            TakeOffKey = cfg.Bind("Controls", "TakeOffKey", UnityEngine.InputSystem.Key.H,
                "Hold this key for a second to take off Mario's cap or Leon's badge (separate from [G], which drops the held item). " +
                "None = can't take them off.");

            AbyssWatcherEnabled = cfg.Bind("AbyssWatcher", "Enabled", true,
                "The Abyss Watcher from Dark Souls III can show up outside the facility at night (rarely).");
            AbyssWatcherChance = cfg.Bind("AbyssWatcher", "NightChance", 0.03f,
                "Chance (0-1) per day that he shows up once night falls, somewhere outside away from the ship.");
            AbyssWatcherNightStart = cfg.Bind("AbyssWatcher", "NightStart", 0.7f,
                "Time of day (0 = landing, 1 = midnight) after which he may show up.");
            AbyssWatcherHealth = cfg.Bind("AbyssWatcher", "Health", 40,
                "His health, in shovel hits (a shovel hit is 1; the vanilla shotgun and Leon's weapons hit harder).");
            AbyssWatcherDamage = cfg.Bind("AbyssWatcher", "HitDamage", 35,
                "Damage of each of his sword hits on a player (100 = full health). He also hits outdoor monsters.");
            AbyssWatcherPoise = cfg.Bind("AbyssWatcher", "Poise", 6,
                "Damage he takes before he staggers (and stops attacking for a moment).");
            AbyssWatcherCompanions = cfg.Bind("AbyssWatcher", "Companions", 2,
                "Extra Watchers (0-4) that spawn with him and fight him and each other; they only turn on players who get close.");
            AbyssWatcherCompanionHealth = cfg.Bind("AbyssWatcher", "CompanionHealth", 15, "Health of each extra Watcher, in shovel hits.");
            AbyssWatcherInfightDamage = cfg.Bind("AbyssWatcher", "InfightDamage", 2,
                "Damage of a Watcher's hit on another Watcher. They can't take the main one below half health on their own.");
            AbyssWatcherFightsMonsters = cfg.Bind("AbyssWatcher", "FightsMonsters", true, "Watchers attack the outdoor monsters that can die (and Old Birds).");
            AbyssWatcherMonsterDamage = cfg.Bind("AbyssWatcher", "MonsterDamage", 4,
                "Damage of a Watcher's hit on a monster (Eyeless Dog has 12 health, Forest Keeper 38). Old Birds use [Mario] OldBirdHits instead.");
            SoulValueMin = cfg.Bind("AbyssWatcher", "SoulValueMin", 450, "Lowest sell value of the soul he drops when he dies.");
            SoulValueMax = cfg.Bind("AbyssWatcher", "SoulValueMax", 700, "Highest sell value of the soul he drops when he dies.");
            SoulAttractsMonsters = cfg.Bind("AbyssWatcher", "SoulAttractsMonsters", true, "The soul calls out: monsters hear it while it is out of your pockets.");

            ReaperEnabled = cfg.Bind("Reaper", "Enabled", true,
                "The Reaper from Persona 3 comes for any player who stays inside the facility for too long.");
            ReaperDayFraction = cfg.Bind("Reaper", "DayFractionInside", 0.75f,
                "How much of a whole day (8 AM to midnight) a player can stay inside the facility without leaving before the Reaper comes for them. " +
                "0.75 = three quarters of the day. Leaving resets it. Follows the moon's clock speed.");
            ReaperSpeed = cfg.Bind("Reaper", "Speed", 2.2f,
                "How fast he moves (m/s). Players walk at about 4.6 and sprint at about 7.");
            ReaperDamage = cfg.Bind("Reaper", "HitDamage", 90,
                "Damage of each of his hits (100 = full health). He cannot be killed: leave the facility.");
            ReaperShotDamage = cfg.Bind("Reaper", "ShotDamage", 45,
                "Damage of his aimed revolver shot. If he can see his target 4-25 m away he aims instead of firing into the air; " +
                "the aim locks just before the shot, so stepping out of the line dodges it.");
            ReaperHeatRiserSeconds = cfg.Bind("Reaper", "HeatRiserSeconds", 60f,
                "Seconds after he shows up until he casts Heat Riser, once per hunt. 0 = never.");
            ReaperHeatRiserRate = cfg.Bind("Reaper", "HeatRiserRate", 1.25f,
                "After Heat Riser he moves, swings and shoots this many times faster (1 to 2.5).");

            BackroomsChance = cfg.Bind("Backrooms", "DoorChance", 0.03f,
                "Chance (0-1) that using a facility door (main entrance or fire exit, either way) drops you in the Backrooms instead. 0 = never.");
            BackroomsLightIntensity = cfg.Bind("Backrooms", "LightIntensity", 1f, "Multiplier for the ceiling lights, in case it looks too dark or too bright.");
            BackroomsLightFlicker = cfg.Bind("Backrooms", "LightFlicker", true,
                "A few old lamps breathe slowly. False = all lamps stay steady, for players sensitive to changing light.");
            BackroomsScrapCount = cfg.Bind("Backrooms", "ScrapCount", 14, "Scrap spread through the Backrooms the first time someone falls in that day.");
            BackroomsExitCount = cfg.Bind("Backrooms", "ExitCount", 3, "How many exit doors (1 to 8), spread far apart. The hum, the cat, the ORACLE and the monitor line lead to the nearest one.");
            BackroomsMoonScrapCount = cfg.Bind("Backrooms", "NormalScrapCount", 8,
                "Normal scrap from the current moon (same items, rarity and value as in the facility) spread through the Backrooms the first time someone falls in that day. 0 = only Backrooms scrap.");
            BackroomsScrapValue = cfg.Bind("Backrooms", "ScrapValue", 1f, "Multiplier for the value of the Backrooms scrap (it is worth more than facility scrap by default).");
            BackroomsRadioStatic = cfg.Bind("Backrooms", "RadioStatic", 0.5f, "Volume of the walkie-talkie static when one side is in the Backrooms. 0 = clean radio.");
            GodModeUnseen = lab.Bind("Debug", "GodModeUnseen", false,
                "With god mode on (End key), monsters ignore you completely. Off: they still hunt you, but can't hurt you. Reloaded by F1.");
            BackroomsMonsterCount = cfg.Bind("Backrooms", "MonsterCount", 4, "How many monsters come into the Backrooms per day, one at a time, while someone is inside. 0 = none.");
            BackroomsFirstMonster = cfg.Bind("Backrooms", "FirstMonsterSeconds", 45f, "Seconds after the first fall of the day until the first monster.");
            BackroomsMonsterInterval = cfg.Bind("Backrooms", "MonsterIntervalSeconds", 75f, "Seconds between monsters.");
            BackroomsBarber = cfg.Bind("Backrooms", "Barber", true, "The Barber can show up in the Backrooms.");
            BackroomsBracken = cfg.Bind("Backrooms", "Bracken", true, "The Bracken can show up in the Backrooms.");
            BackroomsDressGirl = cfg.Bind("Backrooms", "DressGirl", true, "The Dress Girl can show up in the Backrooms (only if she isn't already on the moon, and never as the first monster).");
            BackroomsMasked = cfg.Bind("Backrooms", "Masked", true, "The Masked can show up in the Backrooms.");
            BackroomsDressGirlWeight = cfg.Bind("Backrooms", "DressGirlWeight", 0.3f,
                "How likely the Dress Girl is compared with the other monsters (each of them counts as 1). 0.3 = about a third as often.");
            BackroomsCoilHead = cfg.Bind("Backrooms", "CoilHead", true, "The Coil-Head can show up in the Backrooms.");
            BackroomsThumper = cfg.Bind("Backrooms", "Thumper", true, "The Thumper can show up in the Backrooms.");
            BackroomsHoardingBug = cfg.Bind("Backrooms", "HoardingBug", true, "The Hoarding Bug can show up in the Backrooms (it hoards the Backrooms scrap too).");
            BackroomsSpider = cfg.Bind("Backrooms", "BunkerSpider", true, "The Bunker Spider can show up in the Backrooms.");
            BackroomsSnareFlea = cfg.Bind("Backrooms", "SnareFlea", true, "The Snare Flea can show up in the Backrooms.");
            BackroomsHygrodere = cfg.Bind("Backrooms", "Hygrodere", true, "The Hygrodere (slime) can show up in the Backrooms.");
            BackroomsNutcracker = cfg.Bind("Backrooms", "Nutcracker", true, "The Nutcracker can show up in the Backrooms.");
            BackroomsButler = cfg.Bind("Backrooms", "Butler", true, "The Butler can show up in the Backrooms.");
            BackroomsJester = cfg.Bind("Backrooms", "Jester", false, "The Jester can show up in the Backrooms (very deadly with exits this far apart).");
            MidasTempleEnabled = cfg.Bind("Midas", "Temple", true, "The Midas temple room can be generated in the mines (one per map).");
            MidasBaseTile = cfg.Bind("Midas", "BaseCave", "auto",
                "Which mines cave the temple is built from (auto = the roomiest one; or a name like CaveWaterTile, listed in the log).");
            MidasCurseChance = cfg.Bind("Midas", "CurseChance", 0.35f,
                "Chance per moon that one scrap inside the facility is cursed: whoever picks it up turns into a gold statue and dies. Its dot on the ship monitor is gold.");
            MidasCurseGlint = cfg.Bind("Midas", "CurseGlint", 1f, "How much gold dust rises around a cursed item, and how strongly it shines on the floor (0 = nothing gives it away but its gold dot on the ship monitor, 2 = plain to see).");
            MidasStatueValueMin = cfg.Bind("Midas", "StatueValueMin", 250, "Minimum credits for the gold statue a cursed player leaves behind.");
            MidasStatueValueMax = cfg.Bind("Midas", "StatueValueMax", 400, "Maximum credits for the gold statue.");
            MidasCreatureValueMin = cfg.Bind("Midas", "CreatureStatueValueMin", 100, "Minimum credits for the gold statue of a creature (hoarding bug, baboon hawk) that picked up a cursed item.");
            MidasCreatureValueMax = cfg.Bind("Midas", "CreatureStatueValueMax", 180, "Maximum credits for the gold statue of a creature.");
            MidasForceMines = lab.Bind("Midas", "DebugForceMines", false, "Test only (needs DebugKeys): every moon gets the mines interior, so the temple can be checked.");
            CompanyDrillEnabled = lab.Bind("CompanyDrill", "Enabled", false,
                "Unfinished, closed for now: the Company building stays as the game has it. On: the giant drill in its basement (down the hatch) can be powered with 2 apparatus, rolls down its rail and digs through the wall to what lies behind. The apparatus are used up.");
            CompanyDrillSpinUp = lab.Bind("CompanyDrill", "SpinUpSeconds", 6f, "Seconds the drill takes to spin up after the switch is pulled.");
            CompanyDrillSpeed = lab.Bind("CompanyDrill", "Speed", 0.35f, "Speed (m/s) of the drill along its rail to the wall (about 23 m).");
            CompanyDrillSeconds = lab.Bind("CompanyDrill", "DrillSeconds", 25f, "Seconds the drill takes to dig through the wall once it reaches it.");
            CompanyDrillVolume = lab.Bind("CompanyDrill", "Volume", 1f, "Volume of the drill (engine, grinding, crumbling wall).");
            DepthsDistantSiren = lab.Bind("CompanyDrill", "DepthsDistantSiren", true,
                "Hear the intruder siren from upstairs, muffled, for about 30 seconds after entering the Company depths (then it fades out). False = never hear it down there.");
            DepthsVariation = lab.Bind("CompanyDrill", "DebugDepthsMap", 0,
                "Test only: which handmade Company depths map to build (1, 2, ...). 0 = picked by the moon seed. Taken from the host.");
            MjolnirRarity = cfg.Bind("Mjolnir", "Rarity", 4, "How often Mjolnir, the hammer that calls lightning, is among the scrap of a facility (the baby penguin: 15). 0 = never. Needs a restart.");
            MjolnirValueMin = cfg.Bind("Mjolnir", "RewardMin", 250, "Minimum value, in the scale of the game's items: the value drawn is multiplied by about 0.4. Needs a restart.");
            MjolnirValueMax = cfg.Bind("Mjolnir", "RewardMax", 450, "Maximum value, same scale as RewardMin. Needs a restart.");
            MjolnirCharge = cfg.Bind("Mjolnir", "ChargeSeconds", 1.7f, "Seconds the key has to be held before the lightning falls.");
            MjolnirRadius = cfg.Bind("Mjolnir", "Radius", 8f, "Every creature closer than this to the caller is struck, unless a wall stands between them.");
            MjolnirForce = cfg.Bind("Mjolnir", "Force", 40, "Strength of the lightning on the monsters of this mod that have health (a shovel hits with 1).");
            MjolnirInside = cfg.Bind("Mjolnir", "WorksInside", true, "The lightning also answers inside the facility, down from the ceiling. Off = inside it only hits like a shovel and keeps its charge for the open sky.");
            MjolnirFlash = cfg.Bind("Mjolnir", "Flash", true, "The bolt lights up the surroundings once, swelling and fading. Off = only the bolt itself is seen.");
            ArtefactRarity = cfg.Bind("Artefact", "Rarity", 4, "How often the mysterious artefact is among the scrap of a facility (the baby penguin: 15). 0 = never. Needs a restart.");
            ArtefactValueMin = cfg.Bind("Artefact", "RewardMin", 375, "Minimum value, in the scale of the game's items: the value drawn is multiplied by about 0.4. Needs a restart.");
            ArtefactValueMax = cfg.Bind("Artefact", "RewardMax", 625, "Maximum value, same scale as RewardMin. Needs a restart.");
            ArtefactSeek = cfg.Bind("Artefact", "SeekSeconds", 45f, "Seconds the light leads the way before it goes out by itself.");
            ArtefactRest = cfg.Bind("Artefact", "RestSeconds", 8f, "Seconds before another light can be sent out.");
            ArtefactGirlRange = cfg.Bind("Artefact", "GirlRange", 9f, "The artefact in a hand looks after its holder and everybody closer than this. A girl who runs at them is stopped at this distance.");
            ArtefactGirlAway = cfg.Bind("Artefact", "GirlAwaySeconds", 75f, "Seconds the ghost girl stays away after the artefact drove her off.");
            GrenadePrice = cfg.Bind("Grenade", "Price", 90, "Store price of the hand grenade (Resident Evil 4).");
            GrenadeFuse = cfg.Bind("Grenade", "Fuse", 1.5f, "Seconds from the throw to the blast (RE4: 45 frames = 1.5 s).");
            GrenadeThrowSpeed = cfg.Bind("Grenade", "ThrowSpeed", 14f, "Throw speed in m/s (aim higher to throw farther).");
            GrenadeKillRadius = cfg.Bind("Grenade", "KillRadius", 2.5f, "Anyone closer than this to the blast dies, the thrower included.");
            GrenadeDamageRadius = cfg.Bind("Grenade", "DamageRadius", 6f, "Anyone closer than this gets hurt (RE4 blast radius: 6 m).");
            GrenadeDamage = cfg.Bind("Grenade", "Damage", 50, "Damage between the kill radius and the damage radius.");
            BombchuPrice = cfg.Bind("Bombchu", "Price", 70, "Store price of the bombchu (Ocarina of Time).");
            BombchuFuse = cfg.Bind("Bombchu", "Fuse", 6f, "Seconds from the release to the blast if it touches nothing (OoT: 120 frames = 6 s).");
            BombchuSpeed = cfg.Bind("Bombchu", "Speed", 2.7f, "Crawling speed in m/s (OoT: 8 units per frame).");
            BombchuKillRadius = cfg.Bind("Bombchu", "KillRadius", 2f, "Anyone closer than this to the blast dies, the owner included.");
            BombchuDamageRadius = cfg.Bind("Bombchu", "DamageRadius", 5f, "Anyone closer than this gets hurt.");
            BombchuDamage = cfg.Bind("Bombchu", "Damage", 50, "Damage between the kill radius and the damage radius.");
            BombchuBlink = cfg.Bind("Bombchu", "Blink", true, "The bombchu body slowly pulses red while the fuse runs (never faster than 2 times per second). Off = steady color.");

            BongoPitChance = cfg.Bind("BongoBongo", "PitChance", 0.25f, "Chance (0-1) per moon that a dark pit opens somewhere in the facility. Falling in takes you to Bongo Bongo (Ocarina of Time).");
            BongoHealth = cfg.Bind("BongoBongo", "Health", 12, "Hits Bongo Bongo takes while knocked down before dying (shovel = 1 per hit; stronger weapons count more).");
            BongoVulnerableSeconds = cfg.Bind("BongoBongo", "VulnerableSeconds", 5f, "How long Bongo Bongo stays on the drum after you hit his eye (OoT: 2.5 s).");
            BongoDamageScale = cfg.Bind("BongoBongo", "DamageScale", 1.25f, "Damage to players per 1/16 heart of the original (slam/clap/grab 2 hearts = 40, sweep/punch 1 heart = 20, crush 10 per second).");
            BongoDrumBounce = cfg.Bind("BongoBongo", "DrumBounce", 1f, "How hard the drum throws players up when a hand beats it (0 = off).");
            BongoFallDamage = cfg.Bind("BongoBongo", "FallDamage", 10, "Damage for falling off the drum into the dark (you are put back on the drum).");
            BongoExitBeforeDefeat = cfg.Bind("BongoBongo", "ExitBeforeDefeat", false, "Show the blue warp out of the arena from the start (normally it only appears after Bongo Bongo dies).");
            BongoHeartValueMin = cfg.Bind("BongoBongo", "HeartValueMin", 180, "Minimum scrap value of the Heart Container.");
            BongoHeartValueMax = cfg.Bind("BongoBongo", "HeartValueMax", 320, "Maximum scrap value of the Heart Container.");
            BongoLightIntensity = cfg.Bind("BongoBongo", "LightIntensity", 1f, "Brightness of the lights over the drum (local).");

            KitasanEnabled = cfg.Bind("Kitasan", "Enabled", true, "Kitasan Black (Umamusume) can show up inside the facility.");
            KitasanDayChance = cfg.Bind("Kitasan", "DayChance", 0.35f, "Chance per day that she shows up (once per day at most).");
            KitasanCalls = cfg.Bind("Kitasan", "Calls", 4, "How many times you hear \"Harikitte ikou!\" (getting closer) before she actually shows up.");
            KitasanDamage = cfg.Bind("Kitasan", "TrampleDamage", 30, "Damage when she runs you over.");
            KitasanSpeed = cfg.Bind("Kitasan", "Speed", 10f, "Her running speed in m/s (players sprint at about 7).");
            KitasanScale = cfg.Bind("Kitasan", "Scale", 1.3f, "Size of her model. 1 = her real height in Umamusume (1.67 m), which looks tiny next to the employees.");
            BackroomsPortalChance = cfg.Bind("Backrooms", "YellowRoomPortalChance", 1f,
                "When the facility's yellow carpet room spawns, chance (0-1) that one of its walls has a passage that looks like it continues into more yellow rooms. It is a one-way portal into the Backrooms: whoever walks through can still be seen from the room, but there is no way back through it. 0 = never.");
            PortalView = cfg.Bind("Performance", "PortalView", true,
                "Show the live view through portals (yellow room, Bongo Bongo pit, Bowser pipe). Off: they look dark, but still work. Local.");
            PortalResolution = cfg.Bind("Performance", "PortalResolution", 0.5f,
                "Resolution of the portal view, as a fraction of the screen (0.25 to 1). Lower is lighter on the GPU. Local.");
            PortalViewRange = cfg.Bind("Performance", "PortalViewRange", 25f,
                "The portal view is only drawn within this distance (meters). Local.");
            BackroomsPortalBrightness = cfg.Bind("Backrooms", "YellowRoomPortalBrightness", 1f,
                "Brightness of the view through the yellow room passage, to match the room around it (1 = as rendered).");
            BackroomsForceYellowRoom = lab.Bind("Backrooms", "DebugForceYellowRoom", false,
                "Test only (needs DebugKeys): every interior that has the yellow carpet room gets one on the main path, to test the portal (Shift+F1).");
            BackroomsRadioVoice = cfg.Bind("Backrooms", "RadioVoiceAcross", false,
                "Walkie-talkie voices get through (muffled) between someone in the Backrooms and someone outside. Off = only static gets through, no voice.");
            BackroomsTeleporterFail = cfg.Bind("Backrooms", "TeleporterFailChance", 0.35f,
                "Chance that the ship teleporter loses the signal when the target is in the Backrooms (the beam starts and fades, nobody is taken). 0 = always works, 1 = never.");
            BackroomsMonitorRoute = cfg.Bind("Backrooms", "MonitorRoute", true,
                "The ship monitor draws the dotted line to the exit for whoever it is showing in the Backrooms, like in the facility. The floor plan always shows.");
            BackroomsCameraStatic = cfg.Bind("Backrooms", "CameraStatic", 0.3f,
                "Strength (0-1) of the fine grain on the ship monitor while it shows someone in the Backrooms. It stays at an even brightness, with no flashing. 0 = off.");
            BackroomsHumVolume = cfg.Bind("Backrooms", "HumVolume", 0.35f, "Volume of the fluorescent light hum (it gets louder and higher near the exit).");
            BackroomsAmbienceVolume = cfg.Bind("Backrooms", "AmbienceVolume", 0.5f,
                "Volume of the short sounds far off that are heard now and then: drips in the pools, a door somewhere, a knock on a pipe.");
            BackroomsMusicVolume = cfg.Bind("Backrooms", "MusicVolume", 0.8f, "Volume of the music that plays when you fall into the Backrooms.");
            BackroomsMusicSeconds = cfg.Bind("Backrooms", "MusicSeconds", 20f,
                "Seconds until the music is gone. It fades out over the last 8 seconds while the light hum comes back. Up to 40.");

            InteriorDoors = cfg.Bind("Interiors", "Doors", 6, "Most doors in the mod's own interiors. The game locks some of them every day (key or lock-picker, as always). They never stand on the only way to an exit. 0 = none.");
            InteriorTraps = cfg.Bind("Interiors", "Traps", 1f, "Turrets, landmines and spike traps in the mod's own interiors, compared with what the moon asks for. 0 = none, 1 = as many as in the game's own interiors, 2 = twice as many.");

            HalcyonShadow = cfg.Bind("Halcyon", "Shadow", true,
                "Moon 113 Halcyon (needs LethalLevelLoader): a moon with a face comes down over the lagoon during the day, and its shadow follows whoever wades in the water. Stones, sand and the temple are safe while they are above the water.");
            HalcyonMoonChance = cfg.Bind("Halcyon", "MoonChance", 0.5f, "Chance per day that the moon with the face is there. On the other days there is neither a moon in the sky nor a shadow in the lagoon. 0 = never, 1 = every day.");
            HalcyonShadowAggression = cfg.Bind("Halcyon", "ShadowAggression", 1f, "How fast it notices people in the water (0.5 = half as fast, 2 = twice). It is always slower by day and faster at night.");
            HalcyonShadowLeavesBody = cfg.Bind("Halcyon", "ShadowLeavesBody", false, "Whoever it takes leaves a body to recover. Off: the moon keeps it (what they carried is left behind either way).");
            HalcyonHeartValue = cfg.Bind("Halcyon", "HeartValue", 170, "What the power source of this interior is worth at least; up to 40 more by the day. The game's own apparatus is worth 80. Host's value counts.");
            HalcyonHeartTideSeconds = cfg.Bind("Halcyon", "HeartTideSeconds", 110f, "How many seconds the sea needs to come up once that source has been taken from its place (it goes down again if it is put back). Same value for everybody.");
            HalcyonRelics = cfg.Bind("Halcyon", "Relics", true, "The idol on the temple altar (valuable, its eyes glow more the fewer steps are left to the stone that keeps the tides, and it calls the moon) and the pearls in the lagoon (they glow when it is near, and call it).");
            HalcyonFoxChance = cfg.Bind("Halcyon", "VainShroudChance", 0.2f, "Chance per day that vain shrouds grow on the island, which is what brings the kidnapper fox. 0 = only the game's own small chance.");
            HalcyonMaxJaguars = cfg.Bind("Halcyon", "MaxFeiopars", 2, "Most Feiopars (the big cat) that can show up on the island in one day. The game's own limit, used on other moons, is 6. 0 = none.");
            HalcyonMaxHawks = cfg.Bind("Halcyon", "MaxBaboonHawks", 4, "Most baboon hawks that can show up on the island in one day. They come in pairs. The game's own limit, used on other moons, is 15. 0 = none.");
            HalcyonInteriorWeight = cfg.Bind("Halcyon", "InteriorWeight", 300, "How often the moon's own interior (flooded caves and drowned ruins) is drawn. The game's own three interiors have 100 each, so 300 = half of the days. 0 = never. Host's value counts.");
            HalcyonTrap = cfg.Bind("Halcyon", "OfferingRoom", true, "One room of the interior closes behind whoever reaches its altar, and the water starts to rise. Someone outside can open it, and there is a hidden way out from inside. Off: the room is just a room.");
            HalcyonTrapSeconds = cfg.Bind("Halcyon", "OfferingRoomSeconds", 110f, "Seconds the water takes to fill the closed room.");
            HalcyonLeviathan = cfg.Bind("Halcyon", "Leviathan", true, "Something very large lives in the deepest water of the interior. It only takes people who are in that water.");
            HalcyonLeviathanAggression = cfg.Bind("Halcyon", "LeviathanAggression", 1f, "How fast it notices people moving in the deep water (0.5 = half as fast, 2 = twice). Standing still or staying close to the lit houses calms it.");
            HalcyonInteriorMusicUntil = cfg.Bind("Halcyon", "InteriorMusicUntil", 0.36f, "The interior has its own music only early in the day. Part of the day when it stops (0 = 6 AM, 0.36 = about half past noon, 1 = midnight).");
            HalcyonAloneMinutes = cfg.Bind("Halcyon", "AloneMinutes", 4f, "Minutes someone has to spend inside with no other living player there before the other version of the music starts, for that person only. 0 = never.");
            GravitySuitChance = cfg.Bind("Halcyon", "GravitySuitChance", 0.35f, "Chance that the shrine at the end of the drowned ruins holds the gravity suit (breathe under water without limit, and walk, run and jump there as on land), on days with ruins.");
            TankPrice = cfg.Bind("Halcyon", "OxygenTankPrice", 150, "Price of the oxygen tank in the store.");
            TankSeconds = cfg.Bind("Halcyon", "OxygenTankSeconds", 180f, "Seconds of air in a full oxygen tank. Recharge it at the ship's charging coil.");
            HalcyonMusicVolume = cfg.Bind("Halcyon", "MusicVolume", 0.7f, "Volume of the island's music. Local.");
            HalcyonAmbienceVolume = cfg.Bind("Halcyon", "AmbienceVolume", 0.7f, "Volume of the island's sounds: birds, water, night and what is under it. Local.");
            RespiteNightLength = cfg.Bind("Respite", "NightLength", 2f, "How much longer the night lasts on the hospital moon (1 = like every other moon, 2 = twice as long, up to 4). The clock slows down after dark; the ship still leaves at midnight.");
            RespiteInteriorWeight = cfg.Bind("Respite", "InteriorWeight", 640, "How often the hospital's own interior is drawn. The game's interiors on this moon add up to 160, so 640 = four days out of five. 0 = never. Host's value counts.");
            RespiteDimmingLamps = cfg.Bind("Respite", "TiredLamps", true, "Some lamps in the hospital slowly lose and regain part of their light. They never flicker. Local.");
            RespiteTownLoot = cfg.Bind("Respite", "TownLoot", 9, "How many pieces of scrap lie in the houses, the motel and the shops of the hospital moon each day, besides the ones in the hospital (0 to 40). They come from the same list as the moon's other scrap. Decided by the host.");
            RespiteRainChance = cfg.Bind("Respite", "RainChance", 50, "Chance of rain on the hospital moon each day, in percent (0 to 100). Rain also makes quicksand on open ground. The hospital sounds different while it rains.");
            RespiteFogChance = cfg.Bind("Respite", "FogChance", 20, "Chance of the game's foggy weather on the hospital moon each day, in percent (0 to 100), as thick as the game ever makes it. Taken from the days without rain, so with 50 percent rain there is room for 50 at most. Host's setting.");
            RespiteMusicVolume = cfg.Bind("Respite", "MusicVolume", 0.7f, "Volume of the hospital moon's music. Local.");
            RespiteFoxChance = cfg.Bind("Respite", "VainShroudChance", 0.2f, "Chance per day that vain shrouds start to grow on the hospital moon, which is what brings the kidnapper fox. As on the game's own moons they stay and spread until somebody clears them. 0 = only the game's own small chance. Host's setting.");
            PaleOneChance = cfg.Bind("Respite", "PaleOneChance", 60, "On how many days out of a hundred it is there, on days with the hospital's own interior. Without it the hospital has as many of the game's monsters as any hard moon. Host's setting.");
            PaleOneCompany = cfg.Bind("Respite", "PaleOneOtherMonsters", 3, "How many other monsters may be inside at the same time while it is there. Host's setting.");
            PaleOneSpeed = cfg.Bind("Respite", "PaleOneSpeed", 1f, "How fast it walks and runs (0.3 to 2). It is slow in the morning and gets faster until late in the evening; this scales all of it. Host's setting.");
            PaleOneEnabled = cfg.Bind("Respite", "PaleOne", true, "The creature that keeps patients in the hospital. It lives only there, on days with the hospital's own interior. Host's setting.");
            PaleOneAggression = cfg.Bind("Respite", "PaleOneAggression", 1f, "How sharp its ears are and how soon it hunts again after it has let somebody go (0.3 to 2). It finds people by noise alone: running is heard through walls, walking only in the same room, crouching never. Host's setting.");
            PaleOneOutside = cfg.Bind("Respite", "PaleOneOutside", true, "After dark, once nobody is left in the building, it goes out as well and follows the crew on the way to the ship. Host's setting.");
            PaleOneStruggle = cfg.Bind("Respite", "PaleOneStruggleSeconds", 45f, "How many seconds somebody who is tied up has to work on the ropes to get free alone. It makes noise and the creature comes to look. 0 = only others can untie them. Host's setting.");
            PaleOneStruggleAlone = cfg.Bind("Respite", "PaleOneStruggleAloneSeconds", 18f, "The same when nobody else is alive and free to come (playing alone, or the last one caught). It also takes its time to check on you then. 0 = no way out alone. Host's setting.");
            PaleOneGrip = cfg.Bind("Respite", "PaleOneGrip", 1f, "How hard it is to break free by tapping [E] while it carries you (1 = about 5 seconds when nobody else can help, three times that in a group; each escape on the same day makes the next one harder). 0 = it cannot be done. Host's setting.");
            PaleOneDeathFrees = cfg.Bind("Respite", "PaleOneDeathFrees", false, "If it is killed, the ropes of everybody it tied up come loose at once. Off = somebody still has to untie them. Host's setting.");
            PyreAmbienceVolume = cfg.Bind("Pyre", "AmbienceVolume", 0.7f, "Volume of the lava moon's sounds: wind, the boiling lava, fires and the mountain. Local.");
            PyreMusicVolume = cfg.Bind("Pyre", "MusicVolume", 0.5f, "Volume of the lava moon's music. It plays now and then; it is another one while the lava rises, on days of rain or fog, late in the day and inside. 0 = off. Local.");
            PyreInteriorMusicUntil = cfg.Bind("Pyre", "InteriorMusicUntil", 0.36f, "The interior has its own music only early in the day. Part of the day when it stops (0 = 6 AM, 0.36 = about half past noon, 1 = midnight). Local.");
            PyreRisingLava = cfg.Bind("Pyre", "RisingLava", true, "The lava rises from 1 PM on: it covers the low road by about 4 PM, the first hollow by about 6 PM, and at night it stands just under the main bridge. On eclipsed days it rises from the morning on and ends just below the ship. In rain and storms it is cold black glass and does not rise. Off = it stays low all day. Host's setting.");
            PyreSpringHealing = cfg.Bind("Pyre", "SpringHealing", 3, "On foggy days the pits are hot springs: health per second for whoever sits in one, for the first 25 seconds (0 to 20, 0 = none). Staying longer burns. Host's value counts.");
            PyreBurnDamage = cfg.Bind("Pyre", "BurnDamage", 12, "Damage every half second for whoever stands in the ring of fire or touches the lava's edge (0 to 100). Falling into the lava always kills. Host's value counts.");
            PyreOutsideLoot = cfg.Bind("Pyre", "OutsideLoot", 7, "How many pieces of scrap lie outside on the lava moon each day, at the pits and in the hollow, besides the ones inside (0 to 30). Host's value counts.");
            PyreChoirChance = cfg.Bind("Pyre", "ChoirChance", 50, "On how many days out of a hundred The Choir comes out of the ground between midday and about 2 PM: a creature with four mouths that smells the scrap people carry outside. 0 = never. Host's setting.");
            PyreChoirHunger = cfg.Bind("Pyre", "ChoirHunger", 1f, "How far it smells what people carry (0.3 to 2). At 1 somebody with scrap worth 100 is noticed from about 32 meters, somebody with empty hands from 6. Host's setting.");
            PyreChoirVolume = cfg.Bind("Pyre", "ChoirVolume", 0.8f, "Volume of the four voices of The Choir. They tell where it is and what it is about to do. Local.");
            PyreSolitudeChance = cfg.Bind("Pyre", "SolitudeChance", 20, "On how many days out of a hundred Solitude walks the inside of the lava moon: a tall red creature that hunts whoever is far from the others and swallows them alive. 0 = never. Host's setting.");
            PyreSolitudeSeconds = cfg.Bind("Pyre", "SolitudeSeconds", 60f, "How many seconds somebody lives inside Solitude before nobody can help them any more (20 to 240). For whoever does not like narrow dark places, a short time is over sooner. Host's value counts.");
            PyreSolitudeGrip = cfg.Bind("Pyre", "SolitudeGrip", 1f, "How hard it is to break free by tapping [E] while its arms pull you in (0.2 to 5; 1 = about 14 taps, 9 when playing alone). Host's value counts.");
            PyreSolitudeScreams = cfg.Bind("Pyre", "SolitudeScreams", true, "While you are inside Solitude the others hear your real voice. On = your character also screams by itself when you have been silent for a few seconds. Off = only when you press the key for it (left mouse button) or speak. Your own choice, local.");
            SkinwalkerVoices = cfg.Bind("OtherMods", "SkinwalkersVoices", true, "With the mod Skinwalkers installed, the monsters of this mod repeat the voices of the crew as well, as often as that mod has it and only while its option for other enemies is on. Without it this does nothing.");
            MirageVoices = cfg.Bind("OtherMods", "MirageVoices", true, "With the mod Mirage installed, the monsters of this mod repeat the voices of the crew as well; everybody hears the same line. Everybody in the crew needs Mirage. Its own settings hold: the chance for enemies other than the Masked, hearing yourself while alive, your volume and whether you are recorded. With Skinwalkers there too, that one speaks. Off for you = your voice is not used and you hear none; off for the host = nobody hears any. Local.");
            OldBirdDays = cfg.Bind("Moons", "OldBirdDays", 15, "On how many days out of a hundred an Old Bird may stand on the moons of this mod (0 = never). There is never more than one on them. The game's own moons are not touched. Host's setting.");
            PyreMultitudeDoors = cfg.Bind("Pyre", "MultitudeDoors", 50, "What happens when the Cinder Heart is taken inside the lava moon. On so many days out of a hundred the Multitude swallows the rooms at the bottom one after the other, from the deepest up, and the doors around whoever carries the heart bite; on the others it walks after the heart as a wall. 0 = always the wall, 100 = always the doors. Host's setting.");
            PyreMultitudePace = cfg.Bind("Pyre", "MultitudePace", 1f, "How quick the wall that follows the Cinder Heart is, and how quick the rooms are swallowed on the other days (0.5 to 1.6). At 1 somebody who runs with little to carry is quicker, somebody loaded and tired is not. Host's setting.");
            PyreMultitudeMusic = cfg.Bind("Pyre", "MultitudeMusicVolume", 0.5f, "Volume of the music that plays inside the lava moon while the Multitude is awake (0 to 1, 0 = off). It also follows the general MusicVolume. Local.");
            PyreCinderValue = cfg.Bind("Pyre", "CinderHeartValue", 170, "What the Cinder Heart is worth at least; up to 40 more by the day. The game's own apparatus is worth 80. Host's value counts.");
            PyreInteriorWeight = cfg.Bind("Pyre", "InteriorWeight", 800, "How often the lava moon's own interior is drawn. The game's interiors on this moon add up to 200, so 800 = four days out of five. 0 = never. Host's value counts.");
            PyreJetDamage = cfg.Bind("Pyre", "FireMouthDamage", 35, "In the hall of the stone faces: damage for whoever stands in the fire, about twice a second (0 to 100). Host's value counts.");
            PyreSluiceSeconds = cfg.Bind("Pyre", "SluiceSeconds", 15f, "How many seconds the basin stays empty once somebody has opened the sluice, before the lava comes back (8 to 45). Host's value counts.");
            GallifreyDayLength = cfg.Bind("Gallifrey", "DayLength", 1.75f, "How much longer the day lasts on 63 Gallifrey, because the way to the temple is so long (1 = like every other moon, up to 3). The clock runs slower; the ship still leaves at midnight. The host's value counts.");
            GallifreyMusicVolume = cfg.Bind("Gallifrey", "MusicVolume", 0.5f, "Volume of the music of 63 Gallifrey, outside and inside. It plays now and then; the night has its own. 0 = off. Local.");
            GallifreyInteriorMusicUntil = cfg.Bind("Gallifrey", "InteriorMusicUntil", 0.36f, "The interior has its own music only early in the day. Part of the day when it stops (0 = 6 AM, 0.36 = about half past noon, 1 = midnight). Local.");
            GallifreyAmbienceVolume = cfg.Bind("Gallifrey", "AmbienceVolume", 0.7f, "Volume of the sounds of 63 Gallifrey: wind, the city, water, the hum of the beam and the bell. Local.");
            GallifreyOutsideLoot = cfg.Bind("Gallifrey", "OutsideLoot", 10, "How many pieces of scrap lie in the halls, the garden and the terraces of the city each day, besides the ones inside the facility (0 to 30). Host's value counts.");
            GallifreyInteriorWeight = cfg.Bind("Gallifrey", "InteriorWeight", 1360, "How often the inside of the TARDIS and the Capitol under it (The Cloisters) is drawn on 63 Gallifrey. The game's own interiors have 340 together there, so 1360 is four days out of five. Host's value counts.");
            GallifreyAngels = cfg.Bind("Gallifrey", "Angels", 4, "How many Weeping Angels may be awake inside by the evening (0 = none, up to 8). Never more than the living players plus one. They only move while nobody looks. Host's value counts.");
            GallifreyAngelMercy = cfg.Bind("Gallifrey", "AngelMercy", 1, "How many times a day an angel's touch only sends you somewhere else inside, without what you carried. After that a touch kills. Host's value counts.");
            GallifreyAngelCompany = cfg.Bind("Gallifrey", "AngelCompany", 3, "How many other monsters may be inside at the same time as the angels. Host's value counts.");
            GallifreyBlinkSeconds = cfg.Bind("Gallifrey", "BlinkSeconds", 10f, "How many seconds you can stare at an angel that hunts you before you have to blink. The edges of the picture darken first, then it goes dark once, softly, for a third of a second. 0 = never. Host's value counts.");
            GallifreyMachines = cfg.Bind("Gallifrey", "Machines", true, "The levers, the pendulums, the stopped explosion and the two blue boxes inside. Host's value counts.");
            GallifreyBellSeconds = cfg.Bind("Gallifrey", "BellSeconds", 20f, "How long the bell of the console holds every angel still (once a day). Host's value counts.");
            GallifreyBellWakes = cfg.Bind("Gallifrey", "BellWakes", 2, "How many more statues are awake once the bell is silent again. Host's value counts.");
            GallifreyGangwaySeconds = cfg.Bind("Gallifrey", "GangwaySeconds", 35f, "How long the gangway to the island of books stays down. Host's value counts.");
            GallifreyOrrerySeconds = cfg.Bind("Gallifrey", "OrrerySeconds", 40f, "How long the planets of the orrery turn, and the vault behind them stands open. Host's value counts.");
            GallifreyPendulumSeconds = cfg.Bind("Gallifrey", "PendulumSeconds", 14f, "How long the pendulums of the great clock can be held. Host's value counts.");
            GallifreyBrakeSeconds = cfg.Bind("Gallifrey", "BrakeSeconds", 30f, "How long the brake turns the stopped explosion back. Host's value counts.");
            GallifreyBoxFollower = cfg.Bind("Gallifrey", "BoxFollower", 0.35f, "Chance that an angel that was close behind comes out of the other blue box too, a few seconds later (0 to 1). Host's value counts.");
            GallifreyEyeValue = cfg.Bind("Gallifrey", "EyeValue", 140, "What the heart of the star (the Eye of Harmony, the power source of this interior) is worth at least. Host's value counts.");
            PuebloMusicVolume = cfg.Bind("Pueblo", "MusicVolume", 0.5f, "Volume of the village moon's music. A calm tune comes and goes; the drums take over while villagers are after you. 0 = off. Local.");
            PuebloAmbienceVolume = cfg.Bind("Pueblo", "AmbienceVolume", 0.7f, "Volume of the village moon's sounds: wind, old wood, the bonfire and the church bell. Local.");
            PuebloOutsideLoot = cfg.Bind("Pueblo", "OutsideLoot", 8, "How many pieces of scrap lie in the houses, the barn and the churchyard of the village each day, besides the ones inside the facility (0 to 18). Host's value counts.");
            PuebloFireDamage = cfg.Bind("Pueblo", "BonfireDamage", 10, "Damage every half second for whoever stands in the bonfire on the square (0 to 100). Host's value counts.");
            PuebloGanados = cfg.Bind("Pueblo", "Ganados", 7, "How many villagers there can be in 104 Pueblo on one day (0 to 8, 0 = the village stays empty). How many come, what they do, where, with what in their hands and how they take it when they see you is drawn anew every day. Host's setting.");
            PuebloGanadoHealth = cfg.Bind("Pueblo", "GanadoHealth", 3, "How many shovel hits a villager takes (1 to 20). About half of them take one more. Host's setting.");
            PuebloGanadoDamage = cfg.Bind("Pueblo", "GanadoDamage", 1f, "Damage of their blows, as a factor (1 = 20 with a sickle, 25 with a hatchet, 30 with a pitchfork, 15 with a torch, 8 a second by the neck; 0 to 5). Host's setting.");
            PuebloGanadoSpeed = cfg.Bind("Pueblo", "GanadoSpeed", 1f, "How fast they come after you, as a factor (1 = a little faster than you walk, slower than you run; 0.3 to 2). Host's setting.");
            SumpInteriorWeight = cfg.Bind("Undertow", "InteriorWeight", 60, "How often the pipes (an interior without a moon of its own) are drawn on the game's own moons and on 104 Pueblo (8 Titan has its own setting below). The game's interiors there add up to about 300, so 60 = about one day in six. 0 = never. Host's value counts.");
            SumpTitanWeight = cfg.Bind("Undertow", "TitanInteriorWeight", 320, "The same for 8 Titan alone, where the pipes are drawn more often. The game's interiors there add up to 472, so 320 = two days out of five. 0 = never. Host's value counts.");
            SumpMusicVolume = cfg.Bind("Undertow", "MusicVolume", 0.5f, "Volume of the music in the pipes. It plays now and then. 0 = off. Local.");
            SumpMusicUntil = cfg.Bind("Undertow", "MusicUntil", 0.36f, "The pipes have music only early in the day. Part of the day when it stops (0 = 6 AM, 0.36 = about half past noon, 1 = midnight). Local.");
            SumpAmbienceVolume = cfg.Bind("Undertow", "AmbienceVolume", 0.7f, "Volume of what is heard in the pipes: pumps, water, iron under load. Local.");
            SumpDrownedMachines = cfg.Bind("Undertow", "DrownedMachines", true, "The huge machines under the black water turn, and the drowned hall can be pumped dry. Off = everything under water stands still (for whoever is afraid of machines under water). Host's setting.");
            SumpDuctNoises = cfg.Bind("Undertow", "DuctNoises", true, "In the crawl ducts, which are never the only way, something hits the metal behind you. Off = the ducts stay quiet (for whoever is afraid of narrow places). Host's setting.");
            SumpFanSeconds = cfg.Bind("Undertow", "FanSeconds", 25f, "How many seconds the great fan runs once somebody has pulled its lever (5 to 90). Nothing gets past the blades in one piece. Host's value counts.");
            SumpDrySeconds = cfg.Bind("Undertow", "DrySeconds", 40f, "How many seconds the drowned hall stays dry once it has been pumped out, before the water comes back (10 to 120). Host's value counts.");
            SumpFallingPipes = cfg.Bind("Undertow", "FallingPipes", 6, "About how many bundles of pipes hang over the passages on a day, beside the game's own traps (0 to 20, the day draws between half and one and a half times this). They fall on whoever walks under them. 0 = none. Host's value counts.");
            SumpFallingPipesVolume = cfg.Bind("Undertow", "FallingPipesVolume", 0.7f, "How loud the falling pipes are when they hit the floor. 0 = silent. Local.");
            VotiveAmbienceVolume = cfg.Bind("Votive", "AmbienceVolume", 0.7f, "Volume of the ruins moon's sounds: wind, the gorge, the bell and what moves below. Local.");
            VotiveMusicVolume = cfg.Bind("Votive", "MusicVolume", 0.5f, "Volume of the ruins moon's music. It plays now and then, outside: one tune while the sun is up, another in the dark. 0 = off. Local.");
            VotiveInteriorMusicUntil = cfg.Bind("Votive", "InteriorMusicUntil", 0.36f, "The interior has its own music only early in the day. Part of the day when it stops (0 = 6 AM, 0.36 = about half past noon, 1 = midnight). Local.");
            VotiveFalconValue = cfg.Bind("Votive", "FalconValue", 170, "What the power source of this interior, the Sun Falcon, is worth at least; up to 40 more by the day. The game's own apparatus is worth 80. Host's value counts.");
            VotiveInteriorWeight = cfg.Bind("Votive", "InteriorWeight", 560, "How often the ruins' own interior is drawn. The game's interiors on this moon add up to 140, so 560 = four days out of five. 0 = never. Host's value counts.");
            VotiveFloorSeconds = cfg.Bind("Votive", "FeedingFloorSeconds", 4f, "In the passage with the feeding floor: how many seconds the stone holds once somebody steps on it, before it goes piece by piece behind them (1.5 to 15). Host's value counts.");
            VotiveIdol = cfg.Bind("Votive", "IdolOffering", true, "In the hall of the idol: an item laid on its altar is gone. If the idol likes it, a way out near the ship opens and The Ancient goes back to sleep for the day; if not, the doors shut and the hall fills with sand. Same value for everybody.");
            VotiveIdolMercy = cfg.Bind("Votive", "IdolMercy", 1f, "How easily the idol is pleased: multiplies the chance, which grows with the item's value (junk about 1 in 10, 50 about every second time, 100 nearly always; tools hardly ever). 0 = never. Host's value counts.");
            VotiveWalker = cfg.Bind("Votive", "Walker", true, "The Ancient, which sleeps over the main entrance, gets up when the sun is covered and looks for people in the city. It cannot see anybody who stands in a shadow. On eclipsed days it walks all day. Host's value counts.");
            VotiveOutsideLoot = cfg.Bind("Votive", "OutsideLoot", 6, "How many pieces of scrap lie outside on the ruins moon each day, on ledges and in the wells, besides the ones inside (0 to 30). Host's value counts.");
            RespiteAmbienceVolume = cfg.Bind("Respite", "AmbienceVolume", 0.7f, "Volume of the hospital moon's sounds: wind, sea, siren, street lamps and the woods at night. Local.");

            HintPopups = lab.Bind("Debug", "HintPopups", false,
                "Show the mod's explaining popups (map hints, warnings) in normal play too. They are meant for testing; the keys of transformations and items stand at the top right either way.");
            DebugKeys = lab.Bind("Debug", "DebugKeys", false,
                "F1: go to the Backrooms / back (also reloads this config). PageDown: (host, at the Company) spawn an apparatus in front of you; Shift+PageDown: spawn Bowser's key. Delete: (host, at the Company) reset the giant drill, close the wall and lock the gate; Shift+Delete: skip straight to the drilled wall. Insert: show the ship monitor on your screen. Home: (host) next Backrooms monster now. PageUp: (host) rebuild the Backrooms with Classic + one area to test it (Pool, Pipes, Office, Garage, Hall, Narrow, Dark, then back to random) and put you in it. End: god mode (fly through walls, can't die). F3: turn into Leon / back (no jacket needed). F4: (host) spawn a baby penguin in front of you. F5: (host) +1000 credits. F6: turn into Mario / back. F7: (host) spawn a dancing Isaac in front of you. F8: (host) switch fight. F9: (host) spawn the pipe in front of you. " +
                "F10: go straight to the arena. F11: (host) reset Bowser. F12: (host) spawn the Abyss Watcher in front of you (again: remove him). F2: (host, inside) the Reaper comes for you now (again: remove him).");

            if (!Modules.Has(Module.Events))
            {
                // these ask for their chance or switch wherever they start
                PipeSpawnChance.Value = BongoPitChance.Value = MidasCurseChance.Value = AbyssWatcherChance.Value = BackroomsChance.Value = BackroomsPortalChance.Value = KitasanDayChance.Value = 0f;
                MidasTempleEnabled.Value = AbyssWatcherEnabled.Value = ReaperEnabled.Value = KitasanEnabled.Value = false;
            }

            ClearOrphans(file);
        }

        /// <summary>Tira do .cfg as chaves antigas (em português) que não existem mais.</summary>
        private static void ClearOrphans(ConfigFile cfg)
        {
            try
            {
                if (AccessTools.Property(typeof(ConfigFile), "OrphanedEntries")?.GetValue(cfg) is Dictionary<ConfigDefinition, string> orphans)
                {
                    // the settings of a package that is not there today wait for its return
                    var old = orphans.Keys.Where(k => Modules.Section(k.Section)).ToList();
                    if (old.Count > 0)
                    {
                        old.ForEach(k => orphans.Remove(k));
                        cfg.Save();
                    }
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("Could not clean old config entries: " + e.Message);
            }
        }
    }
}
