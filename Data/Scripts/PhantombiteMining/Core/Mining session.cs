using System;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.ObjectBuilders;
using VRage.Utils;
using PhantombiteMining.Core;
using PhantombiteMining.Modules;

namespace PhantombiteMining
{
    [MySessionComponentDescriptor(MyUpdateOrder.BeforeSimulation)]
    public class PhantombiteMiningSession : MySessionComponentBase
    {
        public static PhantombiteMiningSession Instance { get; private set; }

        private ModuleManager _moduleManager;
        private Mining_Queue  _queueModule;

        private bool _isInitialized = false;
        private const string MOD_NAME    = "PhantombiteMining";
        private const string VERSION     = "1.0.0";
        private const long   CORE_CHANNEL = 1995000L;
        private const long   MY_CHANNEL   = 1995013L;
        private const long   LOG_CHANNEL  = 1995999L;
        private const string MOD_FULL    = "Phantombite_Mining";

        private int _logLevel = 0;

        /// <summary>Performance-Level — steuert Chunk-Anzahl und Yield.</summary>
        public static int PerfLevel { get; private set; } = 0;

        /// <summary>Debug-Ausgaben aktiv (Core-Log-Level >= 1). Wird vom Controller abgefragt.</summary>
        public static bool DebugEnabled { get; private set; } = false;

        public override void LoadData()
        {
            try
            {
                Instance = this;
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] Session LoadData gestartet...");

                _moduleManager = new ModuleManager();
                _queueModule   = new Mining_Queue();

                _moduleManager.RegisterModule(_queueModule);
                _moduleManager.InitAll();

                RegisterAssemblerClass();
                MyAPIGateway.Utilities.RegisterMessageHandler(MY_CHANNEL, OnCoreMessage);

                _isInitialized = true;
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] Session LoadData abgeschlossen.");
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] KRITISCHER FEHLER in LoadData:\n" + ex);
            }
        }

        public override void UpdateBeforeSimulation()
        {
            if (!_isInitialized) return;
            try { _moduleManager.UpdateAll(); }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] FEHLER in UpdateBeforeSimulation:\n" + ex);
            }
        }

        public override void SaveData()
        {
            if (!_isInitialized) return;
            try { _moduleManager.SaveAll(); }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] FEHLER in SaveData:\n" + ex);
            }
        }

        protected override void UnloadData()
        {
            try
            {
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] Session UnloadData gestartet...");
                if (MyAPIGateway.Utilities != null)
                    MyAPIGateway.Utilities.UnregisterMessageHandler(MY_CHANNEL, OnCoreMessage);
                _moduleManager?.CloseAll();
                _isInitialized = false;
                Instance     = null;
                PerfLevel    = 0;
                DebugEnabled = false;
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] Session UnloadData abgeschlossen.");
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] FEHLER in UnloadData:\n" + ex);
            }
        }

        private void RegisterAssemblerClass()
        {
            try
            {
                var assemblerDef = MyDefinitionManager.Static.GetCubeBlockDefinition(
                    new MyDefinitionId(typeof(MyObjectBuilder_Assembler), "LargeAssembler"))
                    as MyProductionBlockDefinition;

                var miningClass = MyDefinitionManager.Static.GetBlueprintClass("PB_MiningCharges");

                if (assemblerDef == null)
                {
                    MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] LargeAssembler Definition nicht gefunden.");
                    return;
                }

                if (miningClass == null)
                {
                    MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] PB_MiningCharges Klasse nicht gefunden.");
                    return;
                }

                if (!assemblerDef.BlueprintClasses.Contains(miningClass))
                {
                    assemblerDef.BlueprintClasses.Add(miningClass);
                    MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] PB_MiningCharges zum LargeAssembler hinzugefügt.");
                }
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[" + MOD_NAME + "] FEHLER in RegisterAssemblerClass:\n" + ex);
            }
        }

        // ── Core Kommunikation ─────────────────────────────────────────────
        private void OnCoreMessage(object data)
        {
            try
            {
                string msg = data as string;
                if (string.IsNullOrEmpty(msg)) return;

                if (msg == "READY")
                {
                    SendRegister();
                    Log("READY empfangen — REGISTER gesendet");
                    return;
                }
                if (msg.StartsWith("LOGLEVEL|"))
                {
                    int lvl;
                    if (int.TryParse(msg.Substring(9), out lvl))
                    {
                        _logLevel    = Math.Max(0, Math.Min(3, lvl));
                        DebugEnabled = _logLevel >= 1;
                    }
                    Log("LOGLEVEL gesetzt: " + _logLevel, 1);
                    return;
                }
                if (msg.StartsWith("PERFLEVEL|"))
                {
                    int lvl;
                    if (int.TryParse(msg.Substring(10), out lvl))
                    {
                        PerfLevel = Math.Max(0, Math.Min(3, lvl));
                        Log("PERFLEVEL gesetzt: " + PerfLevel +
                            " — Chunks:" + Mining_Queue.GetMaxChunks() +
                            " Yield:" + (int)(Mining_Queue.GetYieldMultiplier() * 100) + "%");
                        MyAPIGateway.Utilities.SendModMessage(CORE_CHANNEL, "PERFACK|mining|" + PerfLevel);
                    }
                    return;
                }
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLineAndConsole("[PB.Mining] [ERROR] OnCoreMessage: " + ex);
            }
        }

        private void SendRegister()
        {
            string msg = "REGISTER|mining|Phantombite Mining|" + VERSION + "|" + MY_CHANNEL;
            MyAPIGateway.Utilities.SendModMessage(CORE_CHANNEL, msg);
            MyAPIGateway.Utilities.SendModMessage(CORE_CHANNEL, "PERFACK|mining|0");
        }

        // ── HEAVY-Signale an den Core (Performance-System) ─────────────────
        public void HeavyStart(string op)
        {
            try { MyAPIGateway.Utilities.SendModMessage(CORE_CHANNEL, "HEAVY_START|mining|" + op); }
            catch { }
        }

        public void HeavyEnd(string op)
        {
            try { MyAPIGateway.Utilities.SendModMessage(CORE_CHANNEL, "HEAVY_END|mining|" + op); }
            catch { }
        }

        private void Log(string msg, int level = 0)
        {
            if (level > _logLevel) return;
            try
            {
                MyLog.Default.WriteLineAndConsole("[PB.Mining] [" + level + "] " + msg);
                MyAPIGateway.Utilities.SendModMessage(LOG_CHANNEL,
                    "LOG|" + MOD_FULL + "|" + level + "|Mining_Session|" + msg);
            }
            catch { }
        }

        // ── Öffentliche Zugriffspunkte ─────────────────────────
        public void RegisterCharge(MiningChargeController c)                              => _queueModule?.Register(c);
        public void UnregisterCharge(MiningChargeController c)                            => _queueModule?.Unregister(c);
        public void RequestGroupFire(int freq, long mainEntityId, float timer, float rad) => _queueModule?.RequestGroupFire(freq, mainEntityId, timer, rad);
        public void RequestSoloFire(long entityId, float timer)                           => _queueModule?.RequestSoloFire(entityId, timer);
        public void RequestDetonateNow(long entityId)                                     => _queueModule?.RequestDetonateNow(entityId);
        public void EnqueueSpawnOre(MiningChargeController c)                             => _queueModule?.Enqueue(c);
        public int  CountSyncedCharges(int freq)                                          => _queueModule?.CountSynced(freq) ?? 0;
        public bool OtherMainExists(int freq, long excludeId)                             => _queueModule?.OtherMainExists(freq, excludeId) ?? false;
    }
}