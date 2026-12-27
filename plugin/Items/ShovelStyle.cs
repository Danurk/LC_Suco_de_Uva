using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BowserMod.Items
{
    /// <summary>
    /// O jeito da pá do jogo (ou da placa de pare) para as armas do mod que herdam dela: a chave do Bowser e o Mjolnir.
    /// </summary>
    internal static class ShovelStyle
    {
        private static readonly HashSet<Item> copied = new HashSet<Item>();

        /// <summary>A forma da pá já foi lida.</summary>
        public static bool HasShape { get; private set; }
        /// <summary>Para onde aponta a lâmina, no espaço do item.</summary>
        public static Vector3 Blade { get; private set; }
        public static Vector3 Center { get; private set; }
        public static float Length { get; private set; }

        /// <summary>Onde uma arma do jogo fica na mão, no espaço do item: para onde aponta, o meio e o comprimento.</summary>
        internal struct Shape
        {
            public bool Has;
            public Vector3 Blade, Center;
            public float Length;

            public static Shape Read(Item vanilla)
            {
                var s = new Shape();
                if (vanilla == null || vanilla.spawnPrefab == null)
                {
                    return s;
                }
                // a caixa fica no espaço da raiz da arma, que tem escala própria (a das nossas é 1)
                var b = TrophyModel.LocalBounds(vanilla.spawnPrefab.transform, vanilla.spawnPrefab);
                var rootScale = vanilla.spawnPrefab.transform.localScale;
                b = new Bounds(Vector3.Scale(b.center, rootScale), Vector3.Scale(b.size, rootScale));
                var size = b.size;
                int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
                var dir = Vector3.zero;
                // a lâmina fica do lado em que a caixa passa mais do ponto de pegar (a origem)
                dir[axis] = b.center[axis] >= 0f ? 1f : -1f;
                s.Blade = dir;
                s.Center = b.center;
                s.Length = size[axis];
                s.Has = s.Length > 0.05f;
                return s;
            }
        }

        /// <summary>Segurada com uma mão só, como a faca de cozinha do jogo (depois de Copy).</summary>
        public static Shape OneHand(Item item)
        {
            var knife = StartOfRound.Instance != null ? StartOfRound.Instance.allItemsList.itemsList.FirstOrDefault(i => i != null && i.itemName == "Kitchen knife") : null;
            if (knife == null)
            {
                return new Shape();
            }
            item.twoHanded = knife.twoHanded;
            item.twoHandedAnimation = knife.twoHandedAnimation;
            item.grabAnim = knife.grabAnim;
            item.grabAnimationTime = knife.grabAnimationTime;
            item.useAnim = knife.useAnim;
            item.pocketAnim = knife.pocketAnim;
            item.throwAnim = knife.throwAnim;
            item.positionOffset = knife.positionOffset;
            item.rotationOffset = knife.rotationOffset;
            return Shape.Read(knife);
        }

        private static Item FindShovel()
        {
            if (StartOfRound.Instance == null)
            {
                return null;
            }
            var all = StartOfRound.Instance.allItemsList.itemsList;
            return all.FirstOrDefault(i => i != null && i.itemName == "Shovel")
                ?? all.FirstOrDefault(i => i != null && i.itemName == "Stop sign");
        }

        /// <summary>
        /// Segura e usa como a pá / a placa de pare: as mesmas animações, deslocamentos na mão, peso
        /// e uso. A forma da pá diz para onde aponta a lâmina e o comprimento; a arma entra no lugar dela.
        /// </summary>
        public static Item Copy(Item item)
        {
            var shovel = FindShovel();
            if (shovel == null || !copied.Add(item))
            {
                return shovel;
            }
            item.twoHanded = shovel.twoHanded;
            item.twoHandedAnimation = shovel.twoHandedAnimation;
            item.grabAnim = shovel.grabAnim;
            item.grabAnimationTime = shovel.grabAnimationTime;
            item.useAnim = shovel.useAnim;
            item.pocketAnim = shovel.pocketAnim;
            item.throwAnim = shovel.throwAnim;
            item.positionOffset = shovel.positionOffset;
            item.rotationOffset = shovel.rotationOffset;
            item.disableHandsOnWall = shovel.disableHandsOnWall;
            item.holdButtonUse = shovel.holdButtonUse;
            item.itemIsTrigger = shovel.itemIsTrigger;
            item.requiresBattery = false;
            item.automaticallySetUsingPower = shovel.automaticallySetUsingPower;
            item.syncUseFunction = shovel.syncUseFunction;
            item.syncDiscardFunction = shovel.syncDiscardFunction;
            item.isDefensiveWeapon = shovel.isDefensiveWeapon;
            item.toolTips = shovel.toolTips;
            item.weight = shovel.weight;

            var shape = Shape.Read(shovel);
            HasShape = shape.Has;
            Blade = shape.Blade;
            Center = shape.Center;
            Length = shape.Length;
            Plugin.Log.LogInfo($"{item.itemName} works like the {shovel.itemName} (length {Length:F2} m, blade {Blade}, " +
                               $"twoHanded {shovel.twoHanded}, twoHandedAnimation {shovel.twoHandedAnimation}, grabAnim '{shovel.grabAnim}', " +
                               $"root scale {shovel.spawnPrefab?.transform.localScale}).");
            return shovel;
        }

        /// <summary>Sons e força da pá do jogo, e uma fonte de áudio igual à dela.</summary>
        public static void CopyParts(Shovel me, Item vanilla)
        {
            var src = vanilla != null && vanilla.spawnPrefab != null ? vanilla.spawnPrefab.GetComponent<Shovel>() : null;
            if (src != null)
            {
                me.reelUp = src.reelUp;
                me.swing = src.swing;
                me.hitSFX = src.hitSFX;
                me.shovelHitForce = src.shovelHitForce;
            }
            if (me.shovelAudio == null)
            {
                me.shovelAudio = me.gameObject.AddComponent<AudioSource>();
                me.shovelAudio.playOnAwake = false;
                me.shovelAudio.spatialBlend = 1f;
                if (src != null && src.shovelAudio != null)
                {
                    me.shovelAudio.outputAudioMixerGroup = src.shovelAudio.outputAudioMixerGroup;
                    me.shovelAudio.rolloffMode = src.shovelAudio.rolloffMode;
                    me.shovelAudio.minDistance = src.shovelAudio.minDistance;
                    me.shovelAudio.maxDistance = src.shovelAudio.maxDistance;
                    me.shovelAudio.volume = src.shovelAudio.volume;
                }
            }
            if (me.hitSFX == null)
            {
                me.hitSFX = new AudioClip[0];
            }
        }
    }
}
