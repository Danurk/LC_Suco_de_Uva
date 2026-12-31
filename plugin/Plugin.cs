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
            Modules.Find(System.IO.Path.GetDirectoryName(Info.Location));
            ModConfig.Bind(Config);
            ConfigSync.Init(Config);
            ConfigSync.Register();

            // in this order for good: an item's number in the saves comes from it
            PlayerWarp.Register();
            With(Module.Events, FacilityPipe.Register);
            With(Module.Events, ArenaManager.Register);
            Items.ScrapValue.Register();
            With(Module.Events, Items.BowserRewards.Register);
            With(Module.Events, Items.AbyssSoulItem.Register);
            With(Module.Events, Items.BackroomsScrap.Register);
            With(Module.Items, Items.IsaacFigure.Register);
            With(Module.Items, Items.PenguinItem.Register);
            With(Module.Transformations, Items.JacketItem.Register);
            With(Module.Transformations, Items.MarioCapItem.Register);
            With(Module.Items, Items.Re4GrenadeItem.Register);
            With(Module.Items, Items.BombchuItem.Register);
            With(Module.Items, Items.MjolnirItem.Register);
            With(Module.Items, Items.ArtefactItem.Register);
            With(Module.Events, Items.HeartContainerItem.Register);
            With(Module.Pyre, Pyre.PyChoirHoard.Register);
            With(Module.Pyre, Pyre.PenanceBell.Register);
            Items.LateJoinSync.Register();
            With(Module.Events, Midas.MidasGold.Register);
            With(Module.Events, Midas.MidasCurse.Register);
            With(Module.Events, Midas.MidasStatueItem.Register);
            With(Module.Events, BowserController.RegisterMessages);
            World.TestTour.RegisterMessages();
            World.CruiserJoin.RegisterMessages();
            With(Module.Transformations, Mario.MarioNet.RegisterMessages);
            With(Module.Transformations, Mario.EnemyKnockback.RegisterMessages);
            With(Module.Transformations, Mario.EnemySquish.RegisterMessages);
            Mario.OldBirdBreak.RegisterMessages(); // Mjolnir and the Abyss Watchers break them too
            With(Module.Items, Items.PenguinItem.RegisterMessages);
            With(Module.Transformations, Leon.LeonNet.RegisterMessages);
            With(Module.Transformations, Leon.LeonCase.RegisterMessages);
            With(Module.Events, DarkSouls.AbyssWatcher.Register);
            With(Module.Events, Persona.Reaper.Register);
            With(Module.Events, Umamusume.KitasanBlack.Register);
            With(Module.Events, BackroomsManager.Register);
            With(Module.Events, Zelda.BongoArena.Register);
            Company.CompanyDrill.Register();
            Company.CompanyFacility.Register();
            Company.FreightLift.Register();
            Company.DepthsManager.RegisterSwitches();
            Company.DepthsManager.RegisterInteract();
            Halcyon.HcDebug.Register();
            With(Module.Halcyon, Halcyon.HcLevel.Register);
            With(Module.Respite, Vesper.VpLevel.Register);
            With(Module.Votive, Votive.VtLevel.Register);
            With(Module.Pyre, Pyre.PyLevel.Register);
            With(Module.Pueblo, Pueblo.PbLevel.Register);
            With(Module.Gallifrey, Gallifrey.GaLevel.Register);
            With(Module.Gallifrey, Gallifrey.GaArk.Register);
            With(Module.Events, Sump.SuPipes.Register);
            World.OrbitCleanup.Register();
            World.ZapGun.Register();
            World.MirageVoices.Register();

            Modules.Patch(harmony);
            World.OtherMods.Mend(harmony);
            Log.LogInfo($"{Name} {Version} loaded");
        }

        /// <summary>Only if the package is installed.</summary>
        private static void With(Module module, System.Action register)
        {
            if (Modules.Has(module))
            {
                register();
            }
        }
    }
}
