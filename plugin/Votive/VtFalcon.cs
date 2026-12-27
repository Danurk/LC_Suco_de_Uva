using BowserMod.World;
using GameNetcodeStuff;
using UnityEngine;

namespace BowserMod.Votive
{
    /// <summary>
    /// What the Company has clamped its cables to under 171 Votive: a falcon of gold and stones with the sun on its head. Its disc is a lamp that never goes out, which is worth a lot down
    /// there with both hands full. Outside, in the dark, it answers the light of The Ancient: whoever carries it is noticed twice as fast, and looked for first.
    /// </summary>
    internal class VtFalcon : OwnSource
    {
        public static Item Def { get; private set; }

        private GameObject up, down, flat;

        public VtFalcon()
        {
            HeldScale = 0.56f;
            HeldAt = new Vector3(0.16f, 0.18f, 0.47f);
            HeldTurn = new Vector3(2f, 189f, -3f);
            OtherAt = new Vector3(0f, 0.02f, 0.16f);
        }

        protected override string ModelName => "Falcon";

        protected override int Worth => ModConfig.VotiveFalconValue.Value;

        public static void Register() => Def = Make<VtFalcon>("SunFalcon", "Sun Falcon", 1.24f, new Vector3(0.85f, 0.85f, 0.35f));

        public static GameObject Prepare(GameObject vanilla)
        {
            var made = Like(Def, vanilla, "Falcon", true);
            if (made != null)
            {
                Def.itemIcon = Def.itemIcon != null ? Def.itemIcon : SourceIcons.Falcon();
            }
            return made;
        }

        public static bool With(PlayerControllerB p) => With<VtFalcon>(p);

        /// <summary>The place is made for the game's own apparatus, which hangs on its side: this one hangs upright from its chain and looks the way the mark looks.</summary>
        protected override void Dock()
        {
            var ahead = transform.up;
            transform.rotation = Quaternion.LookRotation(new Vector3(ahead.x, 0f, ahead.z));
        }

        protected override void Built()
        {
            up = model.Find("ChainUp").gameObject;
            down = model.Find("ChainDown").gameObject;
            flat = model.Find("ChainFlat").gameObject;
        }

        protected override void Taken() => VtCrypt.Instance?.SourceTaken();

        public override void LateUpdate()
        {
            base.LateUpdate();
            if (model == null)
            {
                return;
            }
            Hold();
            Show(up, isLungDocked);
            Show(down, isHeld);
            Show(flat, !isLungDocked && !isHeld);
            Lamp(isInShipRoom ? 0.45f : 1f, new Vector3(0f, 0.10f, 1.0f));
        }

        private static void Show(GameObject g, bool on)
        {
            if (g.activeSelf != on)
            {
                g.SetActive(on);
            }
        }
    }
}
