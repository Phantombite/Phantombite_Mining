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
        private const string MOD_NAME = "PhantombiteMining";

        // Debug-Level: per !pbc debug mining debug/normal umschaltbar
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
                MyAPIGateway.Utilities.MessageEntered += OnMessageEntered;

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
                MyAPIGateway.Utilities.MessageEntered -= OnMessageEntered;
                _moduleManager?.CloseAll();
                _isInitialized = false;
                Instance = null;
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

        private void OnMessageEntered(string messageText, ref bool sendToOthers)
        {
            var msg = messageText.Trim().ToLower();
            if (msg == "!pbc debug mining debug" || msg == "!pbc debug mining trace")
            {
                DebugEnabled = true;
                sendToOthers = false;
                MyAPIGateway.Utilities.ShowMessage("Mining", "Debug: AN");
                MyLog.Default.WriteLineAndConsole("[PhantombiteMining] Debug-Modus aktiviert.");
            }
            else if (msg == "!pbc debug mining normal" || msg == "!pbc debug mining off")
            {
                DebugEnabled = false;
                sendToOthers = false;
                MyAPIGateway.Utilities.ShowMessage("Mining", "Debug: AUS");
                MyLog.Default.WriteLineAndConsole("[PhantombiteMining] Debug-Modus deaktiviert.");
            }
        }

        // ── Öffentliche Zugriffspunkte ─────────────────────────
        public void RegisterCharge(MiningChargeController c)                              => _queueModule?.Register(c);
        public void UnregisterCharge(MiningChargeController c)                            => _queueModule?.Unregister(c);
        public void RequestGroupFire(int freq, long mainEntityId, float timer, float rad) => _queueModule?.RequestGroupFire(freq, mainEntityId, timer, rad);
        public void RequestSoloFire(long entityId, float timer)                           => _queueModule?.RequestSoloFire(entityId, timer);
        public void EnqueueSpawnOre(MiningChargeController c)                             => _queueModule?.Enqueue(c);
        public int  CountSyncedCharges(int freq)                                          => _queueModule?.CountSynced(freq) ?? 0;
        public bool OtherMainExists(int freq, long excludeId)                             => _queueModule?.OtherMainExists(freq, excludeId) ?? false;
    }
}