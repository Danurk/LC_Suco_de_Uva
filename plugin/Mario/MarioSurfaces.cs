using System.Collections.Generic;
using UnityEngine;

namespace BowserMod.Mario
{
    /// <summary>
    /// Colisão do mundo para o libsm64. A cada pouco junta, num raio em volta dos Marios ativos,
    /// os triângulos dos colliders que bloqueiam o jogador do Lethal Company e manda como superfícies
    /// estáticas; os da nave viram um "surface object" que acompanha a nave (pouso e decolagem).
    /// </summary>
    internal static class MarioSurfaces
    {
        // Recarregar custa um frame mais longo: com o Mario correndo (~11 m/s) e recarga a cada 4 m, eram
        // três engasgos por segundo. Raio maior, recarga só depois de 12 m (sobram 24 m de folga).
        private const float Radius = 36f;          // metros em volta de cada Mario
        private const float RefreshMoved = 12f;    // recarrega se algum Mario andou isso desde a última vez
        private const float RefreshSeconds = 5f;   // e de tempos em tempos (portas abrindo, etc.)
        private const int MaxTriangles = 90000;

        // colliders com muitos triângulos (terreno das luas: 178 mil) ganham uma grade em XZ
        private const int GridMinTriangles = 2000;
        private const float GridCell = 8f;

        private const int LayerPlayer = 3;

        /// <summary>Geometria de um collider no mundo, guardada enquanto ele não se mexe.</summary>
        private class Geometry
        {
            public Vector3[] World;
            public int[] Tris;
            public Matrix4x4 Matrix;
            /// <summary>A malha de onde veio (se o jogo trocar a malha do collider, a geometria é refeita).</summary>
            public Object Source;
            // Grade densa em XZ (só colliders grandes): os triângulos da célula c são
            // CellTris[CellStart[c] .. CellStart[c + 1]) (índice do primeiro vértice em Tris).
            // Era um Dictionary<long, List<int>>: com o terreno de 178 mil triângulos levava ~2,4 s no Mono.
            public int[] CellStart;
            public int[] CellTris;
            public float GridMinX, GridMinZ, GridCellSize;
            public int GridNx, GridNz;
            /// <summary>Marca de "já pego nesta carga", para não repetir triângulo que cai em várias células.</summary>
            public int[] Stamp;
        }

        private static readonly Dictionary<Collider, Geometry> cache = new Dictionary<Collider, Geometry>();
        private static readonly List<LibSm64.Surface> buffer = new List<LibSm64.Surface>(8192);
        private static readonly List<LibSm64.Surface> shipBuffer = new List<LibSm64.Surface>(4096);
        // a cabine do elevador da mina: outra plataforma móvel (como a nave), recriada quando a porta abre/fecha
        private static readonly List<LibSm64.Surface> carBuffer = new List<LibSm64.Surface>(1024);
        private static uint carObject;
        private static bool hasCarObject;
        private static int carSignature;
        private static bool carDoorOpen;
        private static MineshaftElevatorController elevator;
        private static Transform carRoot;
        private static readonly Collider[] overlap = new Collider[4096];
        private static readonly HashSet<Collider> seen = new HashSet<Collider>();
        private static readonly List<Vector3> verts = new List<Vector3>();
        private static readonly List<int> tris = new List<int>();
        private static readonly List<int> sub = new List<int>();
        private static readonly List<Vector3> loadedAt = new List<Vector3>();
        private static float lastLoad = -999f;
        private static uint shipObject;
        private static bool hasShipObject;
        private static int unreadableLogged;
        private static int mask = -1;
        private static int loadStamp;
        private static int shipSignature;
        private static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        /// <summary>
        /// Peças da arena que se mexem (plataforma que inclina no Fire Sea, pedaços que caem no Sky): cada uma vira
        /// um surface object no espaço dela, com posição e rotação atualizadas a cada tick (como a nave), para o
        /// Mario inclinar e cair junto. Como estáticas elas só mudavam na recarga (5 s / 12 m).
        /// </summary>
        private class Mover
        {
            public Transform Root;
            public readonly List<LibSm64.Surface> Buffer = new List<LibSm64.Surface>(512);
            public uint Object;
            public bool Has;
            public int Signature;
            public int LoadSignature;
        }

        private static readonly List<Mover> movers = new List<Mover>();
        private static readonly List<Transform> moverRoots = new List<Transform>();
        private static Mover currentMover;

        /// <summary>A próxima carga escreve um resumo no log (ao virar Mario e nos teleportes).</summary>
        public static bool logNextLoad;

        /// <summary>
        /// O Mario saiu: tira a nave do libsm64. A geometria em cache fica (virar Mario de novo na mesma lua
        /// não refaz nada); só saem os colliders que o jogo já destruiu (troca de lua, fim da rodada).
        /// </summary>
        public static void Reset()
        {
            loadedAt.Clear();
            lastLoad = -999f;
            PruneCache();
            if (hasShipObject)
            {
                LibSm64.sm64_surface_object_delete(shipObject);
                hasShipObject = false;
            }
            shipSignature = 0;
            if (hasCarObject)
            {
                LibSm64.sm64_surface_object_delete(carObject);
                hasCarObject = false;
            }
            carSignature = 0;
            elevator = null;
            carRoot = null;
            foreach (var m in movers)
            {
                DeleteMover(m);
            }
            movers.Clear();
        }

        private static readonly List<Collider> dead = new List<Collider>();

        private static void PruneCache()
        {
            dead.Clear();
            foreach (var c in cache.Keys)
            {
                if (c == null)
                {
                    dead.Add(c);
                }
            }
            foreach (var c in dead)
            {
                cache.Remove(c);
            }
            dead.Clear();
        }

        /// <summary>
        /// Tudo o que bloqueia o jogador (pela matriz de colisão do jogo, então inclui grades, móveis da
        /// nave, portas), menos coisas que se mexem sozinhas: jogadores, itens, objetos de física, monstros.
        /// </summary>
        public static int CollisionMask()
        {
            if (mask != -1)
            {
                return mask;
            }
            int m = 0;
            for (int l = 0; l < 32; l++)
            {
                if (!Physics.GetIgnoreLayerCollision(LayerPlayer, l))
                {
                    m |= 1 << l;
                }
            }
            m &= ~((1 << 3) | (1 << 6) | (1 << 12) | (1 << 19) | (1 << 20) | (1 << 23));
            mask = m;
            return m;
        }

        /// <summary>Recarrega se precisar. centers = posições (mundo) dos Marios ativos.</summary>
        public static void Update(List<Vector3> centers, bool force = false)
        {
            if (centers.Count == 0)
            {
                return;
            }
            FindCar();
            // porta da cabine abriu/fechou: a colisão dela mudou
            bool door = elevator != null && elevator.elevatorDoorOpen;
            if (door != carDoorOpen)
            {
                carDoorOpen = door;
                force = true;
            }
            if (!force && Time.time - lastLoad < RefreshSeconds && !Moved(centers))
            {
                MoveShip();
                MoveCar();
                MoveMovers();
                return;
            }
            Load(centers);
        }

        private static bool Moved(List<Vector3> centers)
        {
            if (centers.Count != loadedAt.Count)
            {
                return true;
            }
            for (int i = 0; i < centers.Count; i++)
            {
                if ((centers[i] - loadedAt[i]).sqrMagnitude > RefreshMoved * RefreshMoved)
                {
                    return true;
                }
            }
            return false;
        }

        private static Transform Ship => StartOfRound.Instance != null ? StartOfRound.Instance.elevatorTransform : null;

        /// <summary>
        /// A cabine: o ancestral comum de elevatorBounds e elevatorInsidePoint (os dois andam com ela; o jogo usa o
        /// deslocamento do ponto de dentro para levar os monstros junto).
        /// </summary>
        private static void FindCar()
        {
            if (carRoot != null)
            {
                return;
            }
            elevator = RoundManager.Instance != null ? RoundManager.Instance.currentMineshaftElevator : null;
            if (elevator == null || elevator.elevatorBounds == null || elevator.elevatorInsidePoint == null)
            {
                return;
            }
            for (var t = elevator.elevatorBounds.transform; t != null; t = t.parent)
            {
                if (elevator.elevatorInsidePoint.IsChildOf(t))
                {
                    carRoot = t;
                    Plugin.Log.LogInfo($"Mario: elevator car is '{t.name}' (under '{(t.parent != null ? t.parent.name : "-")}').");
                    break;
                }
            }
        }

        private static void Load(List<Vector3> centers)
        {
            watch.Restart();
            loadStamp++;
            buffer.Clear();
            shipBuffer.Clear();
            carBuffer.Clear();
            seen.Clear();
            var ship = Ship;
            var car = carRoot;
            SyncMovers();
            int colliders = 0;
            int signature = 17;
            int carSig = carDoorOpen ? 23 : 29;
            foreach (var c in centers)
            {
                int n = Physics.OverlapSphereNonAlloc(c, Radius, overlap, CollisionMask(), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var col = overlap[i];
                    if (col == null || !col.enabled || col.isTrigger || !seen.Add(col))
                    {
                        continue;
                    }
                    colliders++;
                    var mover = MoverOf(col.transform);
                    if (mover != null)
                    {
                        // no espaço da peça (sem a rotação dela, que vai no transform do objeto)
                        mover.LoadSignature = mover.LoadSignature * 31 + col.GetInstanceID();
                        var mg = col is TerrainCollider ? null : GetGeometry(col);
                        if (mg != null)
                        {
                            currentMover = mover;
                            for (int k = 0; k + 2 < mg.Tris.Length; k += 3)
                            {
                                AddTriangle(mover.Buffer, mg.World[mg.Tris[k]], mg.World[mg.Tris[k + 1]], mg.World[mg.Tris[k + 2]], mover.Root.position, false);
                            }
                            currentMover = null;
                        }
                        continue;
                    }
                    bool onCar = car != null && col.transform.IsChildOf(car);
                    bool onShip = !onCar && ship != null && col.transform.IsChildOf(ship);
                    var output = onCar ? carBuffer : onShip ? shipBuffer : buffer;
                    Vector3? origin = onCar ? car.position : onShip ? ship.position : (Vector3?)null;
                    if (onShip)
                    {
                        signature = signature * 31 + col.GetInstanceID();
                    }
                    if (onCar)
                    {
                        carSig = carSig * 31 + col.GetInstanceID();
                    }
                    if (col is TerrainCollider tc)
                    {
                        verts.Clear();
                        tris.Clear();
                        AddTerrain(tc, c);
                        AddTriangles(verts, tris, centers, output, origin, false);
                    }
                    else
                    {
                        var g = GetGeometry(col);
                        if (g != null)
                        {
                            AddGeometry(g, centers, output, origin);
                        }
                    }
                    if (buffer.Count + shipBuffer.Count > MaxTriangles)
                    {
                        break;
                    }
                }
            }
            LibSm64.sm64_static_surfaces_load(buffer.ToArray(), (uint)buffer.Count);
            // a nave só é recriada quando muda o conjunto de colliders dela; senão, só acompanha a posição
            if (signature != shipSignature || !hasShipObject && shipBuffer.Count > 0)
            {
                RebuildShip(ship);
                shipSignature = signature;
            }
            else
            {
                MoveShip();
            }
            if (carSig != carSignature || !hasCarObject && carBuffer.Count > 0)
            {
                RebuildCar(car);
                carSignature = carSig;
            }
            else
            {
                MoveCar();
            }
            foreach (var m in movers)
            {
                if (m.LoadSignature != m.Signature || !m.Has && m.Buffer.Count > 0)
                {
                    RebuildMover(m);
                    m.Signature = m.LoadSignature;
                }
            }
            MoveMovers();
            watch.Stop();
            if (logNextLoad || watch.ElapsedMilliseconds > 8)
            {
                logNextLoad = false;
                Plugin.Log.LogInfo($"Mario collision: {colliders} colliders, {buffer.Count} triangles + {shipBuffer.Count} on the ship + {carBuffer.Count} on the elevator " +
                                   $"({watch.Elapsed.TotalMilliseconds:F1} ms).");
            }
            loadedAt.Clear();
            loadedAt.AddRange(centers);
            lastLoad = Time.time;
        }

        /// <summary>A nave: superfícies no espaço dela, movidas junto com elevatorTransform.</summary>
        private static void RebuildShip(Transform ship)
        {
            if (hasShipObject)
            {
                LibSm64.sm64_surface_object_delete(shipObject);
                hasShipObject = false;
            }
            if (ship == null || shipBuffer.Count == 0)
            {
                return;
            }
            var array = shipBuffer.ToArray();
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(array, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                var obj = new LibSm64.SurfaceObject
                {
                    transform = ShipTransform(ship),
                    surfaceCount = (uint)array.Length,
                    surfaces = handle.AddrOfPinnedObject(),
                };
                shipObject = LibSm64.sm64_surface_object_create(ref obj);
                hasShipObject = true;
            }
            finally
            {
                handle.Free();
            }
        }

        private static void MoveShip()
        {
            var ship = Ship;
            if (!hasShipObject || ship == null)
            {
                return;
            }
            var t = ShipTransform(ship);
            LibSm64.sm64_surface_object_move(shipObject, ref t);
        }

        private static void RebuildCar(Transform car)
        {
            if (hasCarObject)
            {
                LibSm64.sm64_surface_object_delete(carObject);
                hasCarObject = false;
            }
            if (car == null || carBuffer.Count == 0)
            {
                return;
            }
            var array = carBuffer.ToArray();
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(array, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                var obj = new LibSm64.SurfaceObject
                {
                    transform = ShipTransform(car),
                    surfaceCount = (uint)array.Length,
                    surfaces = handle.AddrOfPinnedObject(),
                };
                carObject = LibSm64.sm64_surface_object_create(ref obj);
                hasCarObject = true;
            }
            finally
            {
                handle.Free();
            }
        }

        private static void MoveCar()
        {
            if (!hasCarObject || carRoot == null)
            {
                return;
            }
            var t = ShipTransform(carRoot);
            LibSm64.sm64_surface_object_move(carObject, ref t);
        }

        /// <summary>Peças móveis da arena atual; as que saíram (arena trocada ou destruída) são removidas.</summary>
        private static void SyncMovers()
        {
            moverRoots.Clear();
            var arena = World.ArenaManager.Instance;
            if (arena != null)
            {
                if (arena.TiltPlatform != null)
                {
                    moverRoots.Add(arena.TiltPlatform);
                }
                foreach (var piece in arena.SkyPlatforms)
                {
                    if (piece != null)
                    {
                        moverRoots.Add(piece.transform);
                    }
                }
            }
            for (int i = movers.Count - 1; i >= 0; i--)
            {
                if (movers[i].Root == null || !moverRoots.Contains(movers[i].Root))
                {
                    DeleteMover(movers[i]);
                    movers.RemoveAt(i);
                }
            }
            foreach (var root in moverRoots)
            {
                if (movers.Find(m => m.Root == root) == null)
                {
                    movers.Add(new Mover { Root = root });
                }
            }
            foreach (var m in movers)
            {
                m.Buffer.Clear();
                m.LoadSignature = 17;
            }
        }

        private static Mover MoverOf(Transform t)
        {
            foreach (var m in movers)
            {
                if (m.Root != null && t.IsChildOf(m.Root))
                {
                    return m;
                }
            }
            return null;
        }

        private static void DeleteMover(Mover m)
        {
            if (m.Has)
            {
                LibSm64.sm64_surface_object_delete(m.Object);
                m.Has = false;
            }
        }

        private static void RebuildMover(Mover m)
        {
            DeleteMover(m);
            if (m.Root == null || m.Buffer.Count == 0)
            {
                return;
            }
            var array = m.Buffer.ToArray();
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(array, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                var obj = new LibSm64.SurfaceObject
                {
                    transform = MoverTransform(m.Root),
                    surfaceCount = (uint)array.Length,
                    surfaces = handle.AddrOfPinnedObject(),
                };
                m.Object = LibSm64.sm64_surface_object_create(ref obj);
                m.Has = true;
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>A cada tick: posição e rotação das peças; a que sumiu (pedaço do Sky que acabou de cair) sai do libsm64.</summary>
        private static void MoveMovers()
        {
            foreach (var m in movers)
            {
                if (!m.Has)
                {
                    continue;
                }
                if (m.Root == null || !m.Root.gameObject.activeInHierarchy)
                {
                    DeleteMover(m);
                    m.Signature = 0;
                    continue;
                }
                var t = MoverTransform(m.Root);
                LibSm64.sm64_surface_object_move(m.Object, ref t);
            }
        }

        /// <summary>
        /// Posição e rotação de uma peça para o libsm64. Medido no teste (tools/mario/test, RotTest): no surface object
        /// do libsm64, rotX +20 levanta o +Z, rotZ +20 abaixa o +X do SM64 e rotY +90 leva o +Z para o -X do SM64.
        /// Com o X espelhado, isso dá rotX = -pitch do Unity, rotY = yaw e rotZ = roll (ordem Z, X, Y nos dois).
        /// </summary>
        private static LibSm64.ObjectTransform MoverTransform(Transform root)
        {
            var p = MarioRuntime.ToSm64(root.position);
            var e = root.rotation.eulerAngles;
            return new LibSm64.ObjectTransform
            {
                posX = p.x, posY = p.y, posZ = p.z,
                rotX = -Mathf.DeltaAngle(0f, e.x), rotY = Mathf.DeltaAngle(0f, e.y), rotZ = Mathf.DeltaAngle(0f, e.z),
            };
        }

        /// <summary>Posição da nave no SM64 (a nave não gira, então a rotação fica zerada).</summary>
        private static LibSm64.ObjectTransform ShipTransform(Transform ship)
        {
            var p = MarioRuntime.ToSm64(ship.position);
            return new LibSm64.ObjectTransform { posX = p.x, posY = p.y, posZ = p.z };
        }

        // ------------------------------------------------------------------
        // Collider -> triângulos
        // ------------------------------------------------------------------

        private static Geometry GetGeometry(Collider col)
        {
            var matrix = col.transform.localToWorldMatrix;
            var source = col is MeshCollider meshCollider ? meshCollider.sharedMesh : null;
            if (cache.TryGetValue(col, out var g))
            {
                // null = collider sem geometria legível (não tenta de novo)
                if (g == null || g.Matrix == matrix && g.Source == source)
                {
                    return g;
                }
            }
            verts.Clear();
            tris.Clear();
            if (!LocalGeometry(col))
            {
                cache[col] = null;
                return null;
            }
            var world = new Vector3[verts.Count];
            for (int i = 0; i < world.Length; i++)
            {
                world[i] = matrix.MultiplyPoint3x4(verts[i]);
            }
            var indices = tris.ToArray();
            if (matrix.determinant < 0f)
            {
                // objeto espelhado (escala negativa): a ordem dos vértices se inverte junto
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    int t = indices[i + 1];
                    indices[i + 1] = indices[i + 2];
                    indices[i + 2] = t;
                }
            }
            g = new Geometry { World = world, Tris = indices, Matrix = matrix, Source = source };
            cache[col] = g;
            return g;
        }

        /// <summary>Vértices (no espaço do collider) e triângulos de um collider.</summary>
        private static bool LocalGeometry(Collider col)
        {
            switch (col)
            {
                case MeshCollider mc:
                    var mesh = mc.sharedMesh;
                    if (mesh == null)
                    {
                        return false;
                    }
                    if (!mesh.isReadable)
                    {
                        if (!GpuMeshReader.TryRead(mesh, out var gpuVerts, out var gpuTris))
                        {
                            // sem os vértices: caixa só para peças pequenas (uma caixa grande vira parede invisível)
                            var world = Vector3.Scale(mesh.bounds.size, col.transform.lossyScale);
                            if (Mathf.Max(world.x, Mathf.Max(world.y, world.z)) <= 3f)
                            {
                                AddBox(mesh.bounds.center, mesh.bounds.size);
                                return true;
                            }
                            if (unreadableLogged++ < 10)
                            {
                                Plugin.Log.LogWarning($"Mario collision: could not read mesh '{mesh.name}', skipped.");
                            }
                            return false;
                        }
                        verts.AddRange(gpuVerts);
                        tris.AddRange(gpuTris);
                        return true;
                    }
                    mesh.GetVertices(verts);
                    for (int s = 0; s < mesh.subMeshCount; s++)
                    {
                        if (mesh.GetTopology(s) == MeshTopology.Triangles)
                        {
                            mesh.GetTriangles(sub, s);
                            tris.AddRange(sub);
                        }
                    }
                    return true;
                case BoxCollider bc:
                    AddBox(bc.center, bc.size);
                    return true;
                case CapsuleCollider cc:
                    var size = new Vector3(cc.radius * 2f, cc.radius * 2f, cc.radius * 2f);
                    size[cc.direction] = Mathf.Max(cc.height, cc.radius * 2f);
                    AddBox(cc.center, size);
                    return true;
                case SphereCollider sc:
                    AddBox(sc.center, Vector3.one * sc.radius * 2f);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Caixa no espaço do collider; os triângulos já saem com a normal para fora.</summary>
        private static void AddBox(Vector3 center, Vector3 size)
        {
            int start = verts.Count;
            var h = size / 2f;
            for (int i = 0; i < 8; i++)
            {
                verts.Add(center + new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z));
            }
            // cada face em sentido horário vista de fora (convenção do Unity)
            int[] faces =
            {
                0, 2, 3, 1, // -z
                5, 7, 6, 4, // +z
                4, 0, 1, 5, // -y
                2, 6, 7, 3, // +y
                4, 6, 2, 0, // -x
                1, 3, 7, 5, // +x
            };
            for (int f = 0; f < faces.Length; f += 4)
            {
                tris.Add(start + faces[f]);
                tris.Add(start + faces[f + 1]);
                tris.Add(start + faces[f + 2]);
                tris.Add(start + faces[f]);
                tris.Add(start + faces[f + 2]);
                tris.Add(start + faces[f + 3]);
            }
        }

        /// <summary>Só o pedaço do terreno em volta do Mario (raio Radius), já no mundo.</summary>
        private static void AddTerrain(TerrainCollider tc, Vector3 near)
        {
            var data = tc.terrainData;
            if (data == null)
            {
                return;
            }
            var origin = tc.transform.position;
            int res = data.heightmapResolution;
            var size = data.size;
            float cellX = size.x / (res - 1), cellZ = size.z / (res - 1);
            int x0 = Mathf.Clamp(Mathf.FloorToInt((near.x - Radius - origin.x) / cellX), 0, res - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((near.x + Radius - origin.x) / cellX), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((near.z - Radius - origin.z) / cellZ), 0, res - 1);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((near.z + Radius - origin.z) / cellZ), 0, res - 1);
            int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(x1 - x0, z1 - z0) / 96f));
            int start = verts.Count;
            int rows = 0, cols = 0;
            for (int z = z0; z <= z1; z += step, rows++)
            {
                cols = 0;
                for (int x = x0; x <= x1; x += step, cols++)
                {
                    verts.Add(origin + new Vector3(x * cellX, data.GetHeight(x, z), z * cellZ));
                }
            }
            for (int r = 0; r + 1 < rows; r++)
            {
                for (int c = 0; c + 1 < cols; c++)
                {
                    int a = start + r * cols + c, b = a + 1, d = a + cols, e = d + 1;
                    tris.Add(a);
                    tris.Add(d);
                    tris.Add(b);
                    tris.Add(b);
                    tris.Add(d);
                    tris.Add(e);
                }
            }
        }

        /// <summary>
        /// Triângulos de um collider perto de algum Mario. Os da nave entram todos (a nave inteira cabe no
        /// raio, e assim o objeto só muda quando muda a lista de colliders); os grandes passam pela grade.
        /// </summary>
        private static void AddGeometry(Geometry g, List<Vector3> centers, List<LibSm64.Surface> output, Vector3? shipOrigin)
        {
            if (shipOrigin.HasValue)
            {
                for (int i = 0; i + 2 < g.Tris.Length; i += 3)
                {
                    AddTriangle(output, g.World[g.Tris[i]], g.World[g.Tris[i + 1]], g.World[g.Tris[i + 2]], shipOrigin, false);
                }
                return;
            }
            if (g.Tris.Length / 3 < GridMinTriangles)
            {
                AddTriangles(g.World, g.Tris, centers, output, null, false);
                return;
            }
            if (g.CellStart == null)
            {
                BuildGrid(g);
            }
            foreach (var p in centers)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - Radius - g.GridMinX) / g.GridCellSize));
                int x1 = Mathf.Min(g.GridNx - 1, Mathf.FloorToInt((p.x + Radius - g.GridMinX) / g.GridCellSize));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((p.z - Radius - g.GridMinZ) / g.GridCellSize));
                int z1 = Mathf.Min(g.GridNz - 1, Mathf.FloorToInt((p.z + Radius - g.GridMinZ) / g.GridCellSize));
                for (int z = z0; z <= z1; z++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        int cell = z * g.GridNx + x;
                        for (int k = g.CellStart[cell], end = g.CellStart[cell + 1]; k < end; k++)
                        {
                            int i = g.CellTris[k];
                            if (g.Stamp[i / 3] == loadStamp)
                            {
                                continue;
                            }
                            g.Stamp[i / 3] = loadStamp;
                            var a = g.World[g.Tris[i]];
                            var b = g.World[g.Tris[i + 1]];
                            var c = g.World[g.Tris[i + 2]];
                            if (Near(a, b, c, centers))
                            {
                                AddTriangle(output, a, b, c, null, false);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>Limite de células da grade (um mapa enorme ganha células maiores em vez de memória sem fim).</summary>
        private const int GridMaxCells = 1 << 20;

        /// <summary>Grade densa em duas passadas (conta por célula, depois preenche): só arrays, sem lixo para o GC.</summary>
        private static void BuildGrid(Geometry g)
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var v in g.World)
            {
                minX = Mathf.Min(minX, v.x);
                maxX = Mathf.Max(maxX, v.x);
                minZ = Mathf.Min(minZ, v.z);
                maxZ = Mathf.Max(maxZ, v.z);
            }
            float cell = GridCell;
            float area = (maxX - minX + GridCell) * (maxZ - minZ + GridCell);
            if (area / (cell * cell) > GridMaxCells)
            {
                cell = Mathf.Sqrt(area / GridMaxCells) * 1.01f;
            }
            int nx = Mathf.FloorToInt((maxX - minX) / cell) + 1;
            int nz = Mathf.FloorToInt((maxZ - minZ) / cell) + 1;
            g.GridMinX = minX;
            g.GridMinZ = minZ;
            g.GridCellSize = cell;
            g.GridNx = nx;
            g.GridNz = nz;
            g.Stamp = new int[g.Tris.Length / 3];

            // passada 0 conta (em start[k + 1]); passada 1 preenche andando start[k] até o início da célula seguinte
            var start = new int[nx * nz + 1];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i + 2 < g.Tris.Length; i += 3)
                {
                    var a = g.World[g.Tris[i]];
                    var b = g.World[g.Tris[i + 1]];
                    var c = g.World[g.Tris[i + 2]];
                    int x0 = (int)((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - minX) / cell);
                    int x1 = Mathf.Min(nx - 1, (int)((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - minX) / cell));
                    int z0 = (int)((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - minZ) / cell);
                    int z1 = Mathf.Min(nz - 1, (int)((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - minZ) / cell));
                    for (int z = z0; z <= z1; z++)
                    {
                        for (int x = x0; x <= x1; x++)
                        {
                            int k = z * nx + x;
                            if (pass == 0)
                            {
                                start[k + 1]++;
                            }
                            else
                            {
                                g.CellTris[start[k]++] = i;
                            }
                        }
                    }
                }
                if (pass == 0)
                {
                    for (int k = 0; k < nx * nz; k++)
                    {
                        start[k + 1] += start[k];
                    }
                    g.CellTris = new int[start[nx * nz]];
                }
                else
                {
                    // cada start[k] parou no início da célula k + 1: volta uma casa
                    for (int k = nx * nz; k > 0; k--)
                    {
                        start[k] = start[k - 1];
                    }
                    start[0] = 0;
                }
            }
            g.CellStart = start;
        }

        /// <summary>Triângulos perto de algum Mario, convertidos para o SM64.</summary>
        private static void AddTriangles(IList<Vector3> world, IList<int> indices, List<Vector3> centers, List<LibSm64.Surface> output,
            Vector3? shipOrigin, bool solid)
        {
            for (int i = 0; i + 2 < indices.Count; i += 3)
            {
                var a = world[indices[i]];
                var b = world[indices[i + 1]];
                var c = world[indices[i + 2]];
                if (!Near(a, b, c, centers))
                {
                    continue;
                }
                AddTriangle(output, a, b, c, shipOrigin, solid);
            }
        }

        private static bool Near(Vector3 a, Vector3 b, Vector3 c, List<Vector3> centers)
        {
            var min = Vector3.Min(a, Vector3.Min(b, c));
            var max = Vector3.Max(a, Vector3.Max(b, c));
            foreach (var p in centers)
            {
                var q = Vector3.Max(min, Vector3.Min(max, p));
                if ((q - p).sqrMagnitude <= Radius * Radius)
                {
                    return true;
                }
            }
            return false;
        }

        private static Vector3 ToSm64(Vector3 world, Vector3? shipOrigin)
        {
            if (shipOrigin.HasValue)
            {
                // no espaço da nave: sem a âncora (a posição da nave vai no transform do objeto)
                var d = world - shipOrigin.Value;
                if (currentMover != null)
                {
                    // peça que gira: vértices na pose sem rotação; a rotação vai no transform do objeto
                    d = Quaternion.Inverse(currentMover.Root.rotation) * d;
                }
                return new Vector3(-d.x, d.y, d.z) / MarioRuntime.Scale;
            }
            return MarioRuntime.ToSm64(world);
        }

        private static void AddTriangle(List<LibSm64.Surface> output, Vector3 a, Vector3 b, Vector3 c, Vector3? shipOrigin, bool solid)
        {
            var normal = Vector3.Cross(b - a, c - a);
            float len = normal.magnitude;
            if (len < 1e-6f)
            {
                return;
            }
            normal /= len;
            if (currentMover != null)
            {
                normal = Quaternion.Inverse(currentMover.Root.rotation) * normal;
            }
            var sa = ToSm64(a, shipOrigin);
            var sb = ToSm64(b, shipOrigin);
            var sc = ToSm64(c, shipOrigin);
            // o SM64 calcula a normal como (v2 - v1) x (v3 - v2); com o espelho em X, a ordem tem que
            // ser a que dá a normal espelhada da normal do Unity
            var want = new Vector3(-normal.x, normal.y, normal.z);
            if (Vector3.Dot(Vector3.Cross(sb - sa, sc - sb), want) < 0f)
            {
                var tmp = sb;
                sb = sc;
                sc = tmp;
            }
            // uma parede só (sem duplicar ao contrário): no SM64 a parede já puxa o Mario para o lado
            // da frente quando ele está até um raio atrás dela, e um par de paredes opostas o prendia
            output.Add(Surface(sa, sb, sc));
        }

        private static LibSm64.Surface Surface(Vector3 a, Vector3 b, Vector3 c) => new LibSm64.Surface
        {
            type = 0,
            force = 0,
            terrain = 0,
            v0x = Mathf.RoundToInt(a.x), v0y = Mathf.RoundToInt(a.y), v0z = Mathf.RoundToInt(a.z),
            v1x = Mathf.RoundToInt(b.x), v1y = Mathf.RoundToInt(b.y), v1z = Mathf.RoundToInt(b.z),
            v2x = Mathf.RoundToInt(c.x), v2y = Mathf.RoundToInt(c.y), v2z = Mathf.RoundToInt(c.z),
        };
    }
}
