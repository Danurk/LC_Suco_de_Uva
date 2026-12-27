using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BowserMod.Assets;
using BowserMod.Items;
using Unity.Netcode;
using UnityEngine;

namespace BowserMod.Midas
{
    /// <summary>
    /// A creature that picks up a cursed item (hoarding bugs, baboon hawks) ends like a player who does: it dies as a golden statue in the pose it
    /// was in, worth money to whoever carries it out. The item falls to the floor beside it, as deadly as before.
    /// The host sees it happen and tells the others; each machine takes the pose from its own copy of the creature.
    /// </summary>
    internal static class MidasCreature
    {
        /// <summary>In a statue's name: what follows is a kind of creature, not a player.</summary>
        public const string Mark = "enemy:";

        private static readonly Dictionary<ulong, Mesh> poses = new Dictionary<ulong, Mesh>();
        private static readonly Dictionary<string, Mesh> plain = new Dictionary<string, Mesh>();

        public static void Register()
        {
            Net.On("MidasCreature", (s, r) =>
            {
                r.ReadValueSafe(out ulong enemy);
                r.ReadValueSafe(out ulong item);
                Freeze(enemy, item);
            });
            Net.On("MidasCreatureStatue", (s, r) =>
            {
                r.ReadValueSafe(out ulong statue);
                r.ReadValueSafe(out ulong enemy);
                r.ReadValueSafe(out string kind);
                StartOfRound.Instance?.StartCoroutine(Dress(statue, enemy, kind));
            });
        }

        private static T Find<T>(ulong id) where T : Component
            => Net.Manager != null && Net.Manager.SpawnManager.SpawnedObjects.TryGetValue(id, out var o) && o != null ? o.GetComponentInChildren<T>() : null;

        /// <summary>Host: this creature has just taken the cursed item.</summary>
        public static void HostTouch(EnemyAI who, GrabbableObject item)
        {
            if (!Net.IsHost || who == null || who.isEnemyDead || who.NetworkObject == null || !who.NetworkObject.IsSpawned || item.NetworkObject == null)
            {
                return;
            }
            ulong enemy = who.NetworkObjectId, thing = item.NetworkObjectId;
            var pos = who.transform.position;
            float yaw = who.transform.eulerAngles.y;
            string kind = who.enemyType.enemyName;
            Net.ToAll("MidasCreature", w =>
            {
                w.WriteValueSafe(enemy);
                w.WriteValueSafe(thing);
            });
            ulong statue = MidasStatueItem.HostSpawn(pos, yaw, !who.isOutside, ModConfig.MidasCreatureValueMin.Value, ModConfig.MidasCreatureValueMax.Value);
            if (statue != 0)
            {
                Net.ToAll("MidasCreatureStatue", w =>
                {
                    w.WriteValueSafe(statue);
                    w.WriteValueSafe(enemy);
                    w.WriteValueSafe(kind);
                });
            }
            Plugin.Log.LogInfo($"Midas: {kind} took the cursed {item.itemProperties.itemName} at {pos} and turned to gold.");
            StartOfRound.Instance.StartCoroutine(Remove(who));
        }

        private static IEnumerator Remove(EnemyAI who)
        {
            // everybody has its pose by then
            yield return new WaitForSeconds(0.5f);
            if (who != null && who.NetworkObject != null && who.NetworkObject.IsSpawned)
            {
                RoundManager.Instance.DespawnEnemyOnServer(who.NetworkObject);
            }
        }

        private static void Freeze(ulong enemy, ulong thing)
        {
            var who = Find<EnemyAI>(enemy);
            var item = Find<GrabbableObject>(thing);
            if (who != null)
            {
                var pose = Bake(who.gameObject);
                if (pose != null)
                {
                    poses[enemy] = pose;
                }
                var at = who.transform.position + Vector3.up * 0.8f;
                ModAudio.PlayAt("midas_chime", at, 1f, 3f, 35f);
                var flash = new GameObject("BowserMod.MidasFlash");
                flash.transform.position = at;
                flash.AddComponent<MidasFlash>();
                // gone for everybody at once; the host takes it off the list a moment later
                who.enabled = false;
                if (who.agent != null)
                {
                    who.agent.enabled = false;
                }
                foreach (var r in who.GetComponentsInChildren<Renderer>(true))
                {
                    r.enabled = false;
                }
                foreach (var c in who.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;
                }
                foreach (var a in who.GetComponentsInChildren<AudioSource>(true))
                {
                    a.Stop();
                }
            }
            if (item != null)
            {
                LetGo(who, item);
                StartOfRound.Instance.StartCoroutine(LetGoAgain(item));
            }
        }

        /// <summary>The item falls from its hands, the way the game lets a creature drop something.</summary>
        private static void LetGo(EnemyAI who, GrabbableObject item)
        {
            if (item.isHeld)
            {
                return;
            }
            if (who is HoarderBugAI bug)
            {
                bug.heldItem = null;
            }
            else if (who is BaboonBirdAI bird)
            {
                bird.heldScrap = null;
            }
            item.parentObject = null;
            item.isHeldByEnemy = false;
            item.transform.SetParent(StartOfRound.Instance.propsContainer, true);
            item.EnablePhysics(true);
            // a step in front of the statue, so that it does not stand inside it
            var aside = item.transform.position;
            if (who != null)
            {
                var ahead = who.transform.position + who.transform.forward * 0.9f + Vector3.up * 0.6f;
                if (!Physics.Linecast(who.transform.position + Vector3.up * 0.6f, ahead, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    aside = ahead;
                }
            }
            item.fallTime = 0f;
            item.hasHitGround = false;
            item.startFallingPosition = item.transform.parent.InverseTransformPoint(item.transform.position);
            item.targetFloorPosition = item.transform.parent.InverseTransformPoint(item.GetItemFloorPosition(aside));
            item.floorYRot = -1;
            item.DiscardItemFromEnemy();
        }

        /// <summary>The news that the creature took it can come after the news that it died: then the item hangs in no hand at all.</summary>
        private static IEnumerator LetGoAgain(GrabbableObject item)
        {
            yield return new WaitForSeconds(1.2f);
            if (item != null && !item.isHeld && item.parentObject == null && item.propColliders != null && item.propColliders.Any(c => c != null && !c.enabled && !c.CompareTag("InteractTrigger")))
            {
                LetGo(null, item);
            }
        }

        private static IEnumerator Dress(ulong id, ulong enemy, string kind)
        {
            MidasStatueItem statue = null;
            for (float t = 0f; t < 5f && (statue == null || !statue.Ready); t += 0.1f)
            {
                statue = Find<MidasStatueItem>(id);
                if (statue == null || !statue.Ready)
                {
                    yield return new WaitForSeconds(0.1f);
                }
            }
            if (statue == null)
            {
                yield break;
            }
            if (poses.TryGetValue(enemy, out var pose))
            {
                poses.Remove(enemy);
                statue.SetMesh(pose);
            }
            statue.SetName(Mark + kind);
        }

        // ------------------------------------------------------------------ its body

        /// <summary>The whole body in one mesh as it stands now, feet at the origin, looking along +Z.</summary>
        private static Mesh Bake(GameObject body)
        {
            var toBody = Matrix4x4.TRS(body.transform.position, Quaternion.Euler(0f, body.transform.eulerAngles.y, 0f), Vector3.one).inverse;
            // of a body kept in several degrees of detail only the finest
            var coarse = new HashSet<Renderer>();
            foreach (var g in body.GetComponentsInChildren<LODGroup>(true))
            {
                var steps = g.GetLODs();
                coarse.UnionWith(steps.Skip(1).SelectMany(l => l.renderers).Where(r => r != null));
                coarse.ExceptWith(steps.Take(1).SelectMany(l => l.renderers));
            }
            var pieces = new List<CombineInstance>();
            var temp = new List<Mesh>();
            foreach (var r in body.GetComponentsInChildren<Renderer>(true))
            {
                if (coarse.Contains(r) || r.gameObject.layer == 14 || r.gameObject.layer == 22 || !r.enabled || !Shown(r.transform, body.transform)
                    || r.sharedMaterials.Any(m => m != null && m.shader != null && m.shader.name.Contains("Unlit")))
                {
                    continue;
                }
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                {
                    temp.Add(mesh = new Mesh());
                    skin.BakeMesh(mesh, true);
                }
                else if (r is MeshRenderer && r.GetComponent<MeshFilter>() is MeshFilter f && f != null && f.sharedMesh != null && f.sharedMesh.isReadable)
                {
                    mesh = f.sharedMesh;
                }
                for (int i = 0; mesh != null && i < mesh.subMeshCount; i++)
                {
                    pieces.Add(new CombineInstance { mesh = mesh, subMeshIndex = i, transform = toBody * r.transform.localToWorldMatrix });
                }
            }
            Mesh whole = null;
            if (pieces.Count > 0)
            {
                whole = new Mesh { name = "MidasCreature_" + body.name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                whole.CombineMeshes(pieces.ToArray(), true, true);
                var v = whole.vertices;
                float low = whole.bounds.min.y;
                for (int i = 0; i < v.Length; i++)
                {
                    v[i].y -= low;
                }
                whole.vertices = v;
                whole.RecalculateBounds();
            }
            foreach (var m in temp)
            {
                Object.Destroy(m);
            }
            return whole;
        }

        /// <summary>The bulk of the body, without the tips of feelers, wings and legs: what one can take hold of.</summary>
        public static Bounds Trunk(Mesh mesh)
        {
            var v = mesh.vertices;
            var b = mesh.bounds;
            if (v.Length < 100)
            {
                return b;
            }
            Vector3 min = default, max = default;
            for (int k = 0; k < 3; k++)
            {
                var one = v.Select(p => p[k]).OrderBy(x => x).ToArray();
                min[k] = one[one.Length / 12];
                max[k] = one[one.Length - 1 - one.Length / 12];
            }
            min.y = 0f;
            b.SetMinMax(min, max);
            return b;
        }

        private static bool Shown(Transform t, Transform top)
        {
            for (; t != null && t != top; t = t.parent)
            {
                if (!t.gameObject.activeSelf)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Without the pose of the moment (a loaded save, somebody who came later): the creature as the game keeps it.</summary>
        public static Mesh Plain(string kind)
        {
            if (plain.TryGetValue(kind, out var known) && known != null)
            {
                return known;
            }
            var type = Resources.FindObjectsOfTypeAll<EnemyType>().FirstOrDefault(e => e.enemyName == kind && e.enemyPrefab != null);
            if (type == null)
            {
                return null;
            }
            // in a switched-off corner it never wakes up
            var corner = new GameObject("BowserMod.MidasCorner");
            corner.SetActive(false);
            var body = Object.Instantiate(type.enemyPrefab, corner.transform);
            var mesh = Bake(body);
            Object.Destroy(corner);
            plain[kind] = mesh;
            return mesh;
        }
    }
}
