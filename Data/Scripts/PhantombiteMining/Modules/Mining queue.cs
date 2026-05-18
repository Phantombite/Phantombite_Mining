using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Utils;
using PhantombiteMining.Core;

namespace PhantombiteMining.Modules
{
    public class Mining_Queue : IModule
    {
        public string ModuleName => "Mining_Queue";
        public const ushort NET_CHANNEL = 19510;

        public int ThrottleMultiplier = 1;

        private readonly List<MiningChargeController>  _active     = new List<MiningChargeController>();
        private readonly Queue<SamplingJob>            _jobQueue   = new Queue<SamplingJob>();

        public class SamplingJob
        {
            public MiningChargeController Controller;
            public int TotalTicks;
            public int CurrentTick;
            public int TicksPerJob;
            public int CurrentY;
            public int SampleRadius;
            public VRageMath.Vector3D Position;
            public ChargeType Type;
            public float YieldMultiplier;
            public Dictionary<string, int> MaterialContent = new Dictionary<string, int>();
            public bool SamplingComplete = false;
            public bool SpawnReady = false;
            public int  SpawnDelayFrames = 0;
        }

        public void Init()
        {
            MyAPIGateway.Multiplayer.RegisterSecureMessageHandler(NET_CHANNEL, OnMessage);
            MyLog.Default.WriteLineAndConsole("[PhantombiteMining] Mining_Queue: Kanal " + NET_CHANNEL + " registriert.");
        }

        public void Update()
        {
            if (_jobQueue.Count == 0) return;

            var job = _jobQueue.Peek();
            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] UPDATE: Job da. SamplingComplete={job.SamplingComplete} SpawnReady={job.SpawnReady} Materialien={job.MaterialContent.Count}");

            try
            {
                if (job.SamplingComplete && !job.SpawnReady)
                {
                    // Explosion braucht mehrere Frames für Voxel-Räumung
                    job.SpawnDelayFrames++;
                    if (job.SpawnDelayFrames >= 10) // ~167ms bei 60fps
                    {
                        job.SpawnReady = true;
                        if (PhantombiteMiningSession.DebugEnabled)
                            MyLog.Default.WriteLineAndConsole("[PBMining] -> Delay abgelaufen, spawne...");
                    }
                }
                else if (job.SpawnReady)
                {
                    _jobQueue.Dequeue();
                    if (PhantombiteMiningSession.DebugEnabled)
                        MyLog.Default.WriteLineAndConsole("[PBMining] -> Starte SpawnOreFromJob...");
                    SpawnOreFromJob(job);
                }
            }
            catch (Exception ex)
            {
                _jobQueue.Dequeue();
                MyLog.Default.WriteLineAndConsole("[PBMining] UPDATE FEHLER: " + ex);
            }
        }

        public void SampleOneTick(SamplingJob job)
        {
            int sr = job.SampleRadius;
            int totalLayers   = sr * 2 + 1;
            int layersPerTick = Math.Max(1, (int)Math.Ceiling((double)totalLayers / job.TotalTicks));
            int layersDone    = 0;

            var voxels = new List<VRage.ModAPI.IMyVoxelBase>();
            MyAPIGateway.Session.VoxelMaps.GetInstances(voxels, v => true);

            while (layersDone < layersPerTick && job.CurrentY <= sr)
            {
                int y = job.CurrentY - sr;

                for (int x = -sr; x <= sr; x++)
                for (int z = -sr; z <= sr; z++)
                {
                    if (x*x + y*y + z*z > sr * sr) continue;

                    VRageMath.Vector3D samplePos = job.Position + new VRageMath.Vector3D(x, y, z);

                    foreach (var voxel in voxels)
                    {
                        if (voxel?.Storage == null || voxel.Closed || voxel.MarkedForClose) continue;

                        VRageMath.Vector3I voxelCoord;
                        VRage.Voxels.MyVoxelCoordSystems.WorldPositionToVoxelCoord(
                            voxel.PositionLeftBottomCorner, ref samplePos, out voxelCoord);

                        var storage = new VRage.Voxels.MyStorageData();
                        storage.Resize(VRageMath.Vector3I.One);
                        voxel.Storage.ReadRange(storage,
                            VRage.Voxels.MyStorageDataTypeFlags.ContentAndMaterial, 0, voxelCoord, voxelCoord);

                        byte content = storage.Content(0);
                        if (content == 0) continue;

                        byte matIdx = storage.Material(0);
                        var  matDef = Sandbox.Definitions.MyDefinitionManager.Static.GetVoxelMaterialDefinition(matIdx);
                        if (matDef == null) continue;

                        if (job.Type == ChargeType.OreCharge)
                        {
                            string minedOre = matDef.MinedOre ?? "Stone";
                            if (minedOre == "Stone" && Math.Abs(x + y + z) % 10 != 0) continue;
                        }

                        string matName = matDef.Id.SubtypeName;
                        if (!job.MaterialContent.ContainsKey(matName))
                            job.MaterialContent[matName] = 0;
                        job.MaterialContent[matName] += content;
                    }
                }

                job.CurrentY++;
                layersDone++;
            }
        }

        public void SpawnOreFromJob(SamplingJob job)
        {
            try
            {
            if (job.MaterialContent.Count == 0)
            {
                if (PhantombiteMiningSession.DebugEnabled)
                    MyLog.Default.WriteLineAndConsole("[PhantombiteMining] SpawnOreFromJob: MaterialContent leer — keine Voxel im Radius gefunden.");
                return;
            }

            var rng = new Random(System.Guid.NewGuid().GetHashCode());
            const int MAX_CHUNKS = 5;
            int chunksPerMat = Math.Max(1, MAX_CHUNKS / job.MaterialContent.Count);

            foreach (var kv in job.MaterialContent)
            {
                var    matDef  = Sandbox.Definitions.MyDefinitionManager.Static.GetVoxelMaterialDefinition(kv.Key);
                string oreName = matDef?.MinedOre ?? "Stone";

                var oreDef = Sandbox.Definitions.MyDefinitionManager.Static.GetPhysicalItemDefinition(
                    new VRage.Game.MyDefinitionId(typeof(VRage.Game.MyObjectBuilder_Ore), oreName));
                if (oreDef == null) oreName = "Stone";

                float minedOreRatio = matDef?.MinedOreRatio ?? 1f;
                int   oreAmount     = (int)Math.Round((kv.Value / 255.0) * 50f * minedOreRatio * job.YieldMultiplier);
                if (oreAmount <= 0) continue;

                int chunks   = Math.Min(chunksPerMat, MAX_CHUNKS);
                int perChunk = oreAmount / chunks;
                int rem      = oreAmount % chunks;

                for (int i = 0; i < chunks; i++)
                {
                    int amount = perChunk + (i == 0 ? rem : 0);
                    if (amount <= 0) continue;

                    VRageMath.Vector3D spawnPos = job.Position + new VRageMath.Vector3D(
                        (rng.NextDouble() - 0.5) * 1.0,
                        (rng.NextDouble() - 0.5) * 1.0,
                        (rng.NextDouble() - 0.5) * 1.0);

                    // Inventory Bag verwenden — kein NumberOfFramesInsideVoxel Problem
                    var oreOb = new VRage.Game.MyObjectBuilder_Ore { SubtypeName = oreName };
                    var invItem = new VRage.Game.MyObjectBuilder_InventoryItem
                    {
                        Amount          = (VRage.MyFixedPoint)amount,
                        PhysicalContent = oreOb,
                        ItemId          = (uint)i
                    };
                    var invOb = new VRage.Game.MyObjectBuilder_Inventory
                    {
                        Items       = new System.Collections.Generic.List<VRage.Game.MyObjectBuilder_InventoryItem> { invItem },
                        nextItemId  = (uint)(i + 1),
                        Volume      = float.MaxValue,
                        Mass        = float.MaxValue
                    };
                    var compData = new VRage.ObjectBuilders.MyObjectBuilder_ComponentContainer.ComponentData
                    {
                        TypeId    = "MyInventoryBase",
                        Component = invOb
                    };
                    var container = new VRage.ObjectBuilders.MyObjectBuilder_ComponentContainer
                    {
                        Components = new System.Collections.Generic.List<VRage.ObjectBuilders.MyObjectBuilder_ComponentContainer.ComponentData> { compData }
                    };
                    var bagOb = new VRage.Game.ObjectBuilders.MyObjectBuilder_InventoryBagEntity
                    {
                        PositionAndOrientation = new MyPositionAndOrientation(
                            spawnPos, VRageMath.Vector3.Forward, VRageMath.Vector3.Up),
                        PersistentFlags  = VRage.ObjectBuilders.MyPersistentEntityFlags2.InScene,
                        ComponentContainer = container,
                        Mass             = 25f
                    };
                    MyAPIGateway.Entities.RemapObjectBuilder(bagOb);
                    var entity = MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(bagOb);
                    if (PhantombiteMiningSession.DebugEnabled)
                        MyLog.Default.WriteLineAndConsole(
                            $"[PBMining] SPAWN BAG: {oreName} x{amount} Entity={(entity != null ? "OK" : "NULL")}");
                }
            }

            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] SPAWN abgeschlossen. Alle Floating Objects erstellt.");
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[PhantombiteMining] SpawnOreFromJob FEHLER: " + ex);
            }
        }


        /// <summary>
        /// Sampelt und spawnt sofort synchron — wird direkt aus dem GameLogicComponent aufgerufen
        /// bevor die Physik die Voxel durch die Explosion entfernt.
        /// </summary>
        public void SpawnNow(MiningChargeController c)
        {
            if (c == null) return;
            var data = ChargeDefinitions.Get(c.SubtypeId);
            if (data.Type == ChargeType.Terrain) return;

            var job = new SamplingJob
            {
                TotalTicks      = 1,
                CurrentY        = 0,
                SampleRadius    = Math.Max(1, (int)c.MiningRadius),
                Position        = c.Position,
                Type            = data.Type,
                YieldMultiplier = data.YieldMultiplier,
            };

            // Alle Layer sofort sampeln
            while (job.CurrentY <= job.SampleRadius)
                SampleOneTick(job);

            // Sofort spawnen
            SpawnOreFromJob(job);
        }

        public void Enqueue(MiningChargeController c)
        {
            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole("[PBMining] ENQUEUE aufgerufen.");
            if (c == null) { if (PhantombiteMiningSession.DebugEnabled) MyLog.Default.WriteLineAndConsole("[PBMining] -> c ist null!"); return; }

            var data = ChargeDefinitions.Get(c.SubtypeId);
            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] -> SubtypeId={c.SubtypeId} Type={data.Type} MiningRadius={c.MiningRadius}");

            if (data.Type == ChargeType.Terrain)
            {
                if (PhantombiteMiningSession.DebugEnabled)
                    MyLog.Default.WriteLineAndConsole("[PBMining] -> Terrain-Charge, kein Spawn.");
                return;
            }

            var job = new SamplingJob
            {
                TotalTicks      = 1,
                CurrentY        = 0,
                SampleRadius    = Math.Max(1, (int)c.MiningRadius),
                Position        = c.Position,
                Type            = data.Type,
                YieldMultiplier = data.YieldMultiplier,
            };

            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] -> Starte Voxel-Sampling. SampleRadius={job.SampleRadius} Pos={job.Position:F1}");

            var voxelsBefore = new List<VRage.ModAPI.IMyVoxelBase>();
            MyAPIGateway.Session.VoxelMaps.GetInstances(voxelsBefore, v => true);
            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] -> Voxel-Maps gefunden: {voxelsBefore.Count}");

            while (job.CurrentY <= job.SampleRadius)
                SampleOneTick(job);
            job.SamplingComplete = true;

            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] -> Sampling fertig. Materialien: {job.MaterialContent.Count}, CurrentY={job.CurrentY}");
            foreach (var kv in job.MaterialContent)
                if (PhantombiteMiningSession.DebugEnabled)
                    MyLog.Default.WriteLineAndConsole($"[PBMining]   Material={kv.Key} Content={kv.Value}");

            if (job.MaterialContent.Count == 0)
                if (PhantombiteMiningSession.DebugEnabled)
                    MyLog.Default.WriteLineAndConsole("[PBMining] -> WARNUNG: Keine Voxel gefunden! Bombe liegt evtl. nicht nah genug an Gestein.");

            _jobQueue.Enqueue(job);
            if (PhantombiteMiningSession.DebugEnabled)
                MyLog.Default.WriteLineAndConsole($"[PBMining] -> Job in Queue. Queue-Groesse={_jobQueue.Count}");
        }

        public void Register(MiningChargeController c)
        {
            if (!_active.Contains(c))
                _active.Add(c);
        }

        public void Unregister(MiningChargeController c)
        {
            _active.Remove(c);
        }

        // ── GroupFire ─────────────────────────────────────────
        public void RequestGroupFire(int freq, long mainEntityId, float timer, float radius)
        {
            if (MyAPIGateway.Multiplayer.IsServer)
            {
                ProcessGroupFire(freq, mainEntityId, timer, radius);
                return;
            }
            string msg = $"FIRE|{freq}|{mainEntityId}|{timer.ToString(System.Globalization.CultureInfo.InvariantCulture)}|{radius.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            MyAPIGateway.Multiplayer.SendMessageToServer(NET_CHANNEL,
                System.Text.Encoding.UTF8.GetBytes(msg));
        }

        // ── DetonateNow (sofort, kein Countdown) ─────────────
        public void RequestDetonateNow(long entityId)
        {
            if (MyAPIGateway.Multiplayer.IsServer)
            {
                ProcessDetonateNow(entityId);
                return;
            }
            string msg = $"DETONATE|{entityId}";
            MyAPIGateway.Multiplayer.SendMessageToServer(NET_CHANNEL,
                System.Text.Encoding.UTF8.GetBytes(msg));
        }

        private void ProcessDetonateNow(long entityId)
        {
            foreach (var c in _active)
            {
                if (c.EntityId != entityId) continue;
                var data = ChargeDefinitions.Get(c.SubtypeId);
                if (!data.Equals(default) && data.Type != ChargeType.Terrain)
                    PhantombiteMiningSession.Instance?.EnqueueSpawnOre(c);
                c.DetonateImmediate();
                return;
            }
        }

        // ── SoloFire ──────────────────────────────────────────
        public void RequestSoloFire(long entityId, float timer)
        {
            if (MyAPIGateway.Multiplayer.IsServer)
            {
                ProcessSoloFire(entityId, timer);
                return;
            }
            string msg = $"SOLOFIRE|{entityId}|{timer.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            MyAPIGateway.Multiplayer.SendMessageToServer(NET_CHANNEL,
                System.Text.Encoding.UTF8.GetBytes(msg));
        }

        private void ProcessSoloFire(long entityId, float timer)
        {
            foreach (var c in _active)
            {
                if (c.EntityId == entityId)
                {
                    c.FireWithTimer(timer, c.MiningRadius);
                    MyLog.Default.WriteLineAndConsole($"[PhantombiteMining] SoloFire EntityId={entityId} Timer={timer}s");
                    return;
                }
            }
            MyLog.Default.WriteLineAndConsole($"[PhantombiteMining] SoloFire: EntityId={entityId} nicht gefunden.");
        }

        private void OnMessage(ushort ch, byte[] data, ulong sender, bool fromServer)
        {
            try
            {
                string   msg   = System.Text.Encoding.UTF8.GetString(data);
                string[] parts = msg.Split('|');

                if (parts.Length >= 2 && parts[0] == "DETONATE" && MyAPIGateway.Multiplayer.IsServer)
                {
                    long eid;
                    if (long.TryParse(parts[1], out eid))
                        ProcessDetonateNow(eid);
                    return;
                }

                if (parts.Length >= 3 && parts[0] == "SOLOFIRE" && MyAPIGateway.Multiplayer.IsServer)
                {
                    long eid; float t;
                    if (long.TryParse(parts[1], out eid) &&
                        float.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out t))
                        ProcessSoloFire(eid, t);
                    return;
                }

                if (parts.Length < 5 || parts[0] != "FIRE") return;
                if (!MyAPIGateway.Multiplayer.IsServer) return;

                int freq; long mainId; float timer; float radius;
                if (!int.TryParse(parts[1], out freq))   return;
                if (!long.TryParse(parts[2], out mainId)) return;
                if (!float.TryParse(parts[3], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out timer))  return;
                if (!float.TryParse(parts[4], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out radius)) return;

                ProcessGroupFire(freq, mainId, timer, radius);
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[PhantombiteMining] Mining_Queue: OnMessage ERROR: " + ex.Message);
            }
        }

        private void ProcessGroupFire(int freq, long mainEntityId, float timer, float radius)
        {
            var visited = new HashSet<long>();
            var queue   = new Queue<MiningChargeController>();

            MiningChargeController main = null;
            foreach (var c in _active)
                if (c.EntityId == mainEntityId) { main = c; break; }

            if (main != null)
            {
                visited.Add(main.EntityId);
                queue.Enqueue(main);
            }

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var pos     = current.Position;

                foreach (var other in _active)
                {
                    if (visited.Contains(other.EntityId)) continue;
                    if (!other.SyncEnabled) continue;
                    if (other.Frequency != freq) continue;
                    if (VRageMath.Vector3D.Distance(pos, other.Position) <= current.SyncRadius)
                    {
                        visited.Add(other.EntityId);
                        queue.Enqueue(other);
                    }
                }
            }

            foreach (var c in _active)
            {
                if (!visited.Contains(c.EntityId)) continue;
                float chargeRadius = (c.EntityId == mainEntityId) ? radius : c.MiningRadius;
                c.FireWithTimer(timer, chargeRadius);
            }

            MyLog.Default.WriteLineAndConsole($"[PhantombiteMining] GroupFire Freq={freq} — {visited.Count} Ladung(en) gezündet.");
        }

        public int CountSynced(int freq)
        {
            int count = 0;
            foreach (var c in _active)
                if (c.SyncEnabled && c.Frequency == freq)
                    count++; 
            return count;
        }

        public bool OtherMainExists(int freq, long excludeEntityId)
        {
            foreach (var c in _active)
            {
                if (c.EntityId == excludeEntityId) continue;
                if (c.SyncEnabled && c.Frequency == freq && c.IsMain)
                    return true;
            }
            return false;
        }

        public void SaveData() { }

        public void Close()
        {
            MyAPIGateway.Multiplayer.UnregisterSecureMessageHandler(NET_CHANNEL, OnMessage);
            _active.Clear();
            _jobQueue.Clear();
        }
    }
}