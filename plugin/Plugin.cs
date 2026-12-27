using BepInEx;
using BepInEx.Logging;
using BowserMod.Boss;
using BowserMod.World;
using HarmonyLib;

namespace BowserMod
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(LethalLib.Plugin.ModGUID)]
    [BepInDependency(World.OtherMods.Casino, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(World.OtherMods.Things, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(World.OtherMods.ThingsNew, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "SucoDeUva";
#if STORE
        public const string Name = "Suco de Uva";
#else
        public const string Name = "BowserMod";
#endif
        public const string Version = "1.0.0";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        private readonly Harmony harmony = new Harmony(Guid);

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            ModConfig.Bind(Config);
            ConfigSync.Init(Config);
            ConfigSync.Register();

            PlayerWarp.Register();
            FacilityPipe.Register();
            ArenaManager.Register();
            Items.ScrapValue.Register();
            Items.BowserRewards.Register();
            Items.AbyssSoulItem.Register();
            Items.BackroomsScrap.Register();
            Items.IsaacFigure.Register();
            Items.PenguinItem.Register();
            Items.JacketItem.Register();
            Items.MarioCapItem.Register();
            Items.Re4GrenadeItem.Register();
            Items.BombchuItem.Register();
            Items.MjolnirItem.Register();
            Items.ArtefactItem.Register();
            Items.HeartContainerItem.Register();
            Pyre.PyChoirHoard.Register();
            Pyre.PenanceBell.Register();
            Items.LateJoinSync.Register();
            Midas.MidasGold.Register();
            Midas.MidasCurse.Register();
            Midas.MidasStatueItem.Register();
            BowserController.RegisterMessages();
            World.TestTour.RegisterMessages();
            World.CruiserJoin.RegisterMessages();
            Mario.MarioNet.RegisterMessages();
            Mario.EnemyKnockback.RegisterMessages();
            Mario.EnemySquish.RegisterMessages();
            Mario.OldBirdBreak.RegisterMessages();
            Items.PenguinItem.RegisterMessages();
            Leon.LeonNet.RegisterMessages();
            Leon.LeonCase.RegisterMessages();
            DarkSouls.AbyssWatcher.Register();
            Persona.Reaper.Register();
            Umamusume.KitasanBlack.Register();
            BackroomsManager.Register();
            Zelda.BongoArena.Register();
            Company.CompanyDrill.Register();
            Company.CompanyFacility.Register();
            Company.FreightLift.Register();
            Company.DepthsManager.RegisterSwitches();
            Company.DepthsManager.RegisterInteract();
            Halcyon.HcLevel.Register();
            Vesper.VpLevel.Register();
            Votive.VtLevel.Register();
            Pyre.PyLevel.Register();
            Pueblo.PbLevel.Register();
            Gallifrey.GaLevel.Register();
            Gallifrey.GaArk.Register();
            Sump.SuPipes.Register();
            World.OrbitCleanup.Register();
            World.ZapGun.Register();
            World.MirageVoices.Register();

            harmony.PatchAll();
            World.OtherMods.Mend(harmony);
            Log.LogInfo($"{Name} {Version} loaded");
        }
    }
}
