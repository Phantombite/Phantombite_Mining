using System;
using System.Collections.Generic;
using System.Text;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces.Terminal;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRage.Utils;
using VRage.Voxels;
using VRageMath;

namespace PhantombiteMining.Modules
{
    // ──────────────────────────────────────────────────────────
    //  CHARGE TYPE
    // ──────────────────────────────────────────────────────────
    public enum ChargeType { Mining, OreCharge, Terrain }

    // ──────────────────────────────────────────────────────────
    //  CHARGE DEFINITIONS
    // ──────────────────────────────────────────────────────────
    public static class ChargeDefinitions
    {
        public struct ChargeData
        {
            public float      MaxRadius;
            public float      YieldMultiplier;
            public ChargeType Type;
            public int        MaxSync;
        }

        public static readonly Dictionary<string, ChargeData> Data = new Dictionary<string, ChargeData>
        {
            // Mining Charge — alles spawnt
            { "PB_MC_MK1",  new ChargeData { MaxRadius = 5f,  YieldMultiplier = 1.0f, Type = ChargeType.Mining,    MaxSync = 10 } },
            { "PB_MC_MK2",  new ChargeData { MaxRadius = 10f, YieldMultiplier = 1.0f, Type = ChargeType.Mining,    MaxSync = 8  } },
            { "PB_MC_MK3",  new ChargeData { MaxRadius = 15f, YieldMultiplier = 1.0f, Type = ChargeType.Mining,    MaxSync = 4  } },
            // Mining Ore Charge — nur Erz spawnt, minimal Stein
            { "PB_MOC_MK1", new ChargeData { MaxRadius = 5f,  YieldMultiplier = 1.2f, Type = ChargeType.OreCharge, MaxSync = 10 } },
            { "PB_MOC_MK2", new ChargeData { MaxRadius = 10f, YieldMultiplier = 1.2f, Type = ChargeType.OreCharge, MaxSync = 8  } },
            { "PB_MOC_MK3", new ChargeData { MaxRadius = 15f, YieldMultiplier = 1.2f, Type = ChargeType.OreCharge, MaxSync = 4  } },
            // Terrain Charge — kein Spawn, nur Voxel-Removal
            { "PB_TC_MK1",  new ChargeData { MaxRadius = 5f,  YieldMultiplier = 0f,   Type = ChargeType.Terrain,   MaxSync = 10 } },
            { "PB_TC_MK2",  new ChargeData { MaxRadius = 10f, YieldMultiplier = 0f,   Type = ChargeType.Terrain,   MaxSync = 8  } },
            { "PB_TC_MK3",  new ChargeData { MaxRadius = 15f, YieldMultiplier = 0f,   Type = ChargeType.Terrain,   MaxSync = 4  } },
        };

        public static bool      IsCharge(string subtype) => Data.ContainsKey(subtype);
        public static ChargeData Get(string subtype)
        {
            ChargeData d;
            return Data.TryGetValue(subtype, out d) ? d : new ChargeData { MaxRadius = 8f, YieldMultiplier = 1f, Type = ChargeType.Mining };
        }

        public static string GetDisplayName(string subtype)
        {
            if (subtype.StartsWith("PB_MC_"))  return "Mining Charge "     + subtype.Replace("PB_MC_",  "");
            if (subtype.StartsWith("PB_MOC_")) return "Mining Ore Charge " + subtype.Replace("PB_MOC_", "");
            if (subtype.StartsWith("PB_TC_"))  return "Terrain Charge "    + subtype.Replace("PB_TC_",  "");
            return subtype;
        }
    }

    // ──────────────────────────────────────────────────────────
    //  CONTROLLER — pro Warhead-Block
    // ──────────────────────────────────────────────────────────
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_Warhead), false,
        "PB_MC_MK1",  "PB_MC_MK2",  "PB_MC_MK3",
        "PB_MOC_MK1", "PB_MOC_MK2", "PB_MOC_MK3",
        "PB_TC_MK1",  "PB_TC_MK2",  "PB_TC_MK3")]
    public class MiningChargeController : MyGameLogicComponent
    {
        // ── Öffentliche Properties ────────────────────────────
        public long     EntityId     => _warhead?.EntityId ?? 0;
        public string   SubtypeId    => _warhead?.BlockDefinition.SubtypeName ?? "";
        public Vector3D Position     => _warhead?.GetPosition() ?? Vector3D.Zero;
        public bool     SyncEnabled  => _sync;
        public int      Frequency    => _frequency;
        public float    TimerSeconds => _timerSeconds;
        public float    SyncRadius   => _syncRadius;
        public float    MiningRadius => ChargeDefinitions.Get(_warhead?.BlockDefinition.SubtypeName ?? "").MaxRadius;
        public bool     IsMain       => _isMain;

        // ── Interne Felder ────────────────────────────────────
        private IMyWarhead _warhead;
        private bool _initialized = false;
        private bool _oreSpawned  = false;
        private bool _fired       = false;

        private bool  _sync         = false;
        private int   _frequency    = 1;
        private bool  _isMain       = false;
        private float _timerSeconds = 10f;
        private float _syncRadius   = 50f;
        private static bool _controlsCreated = false;

        // ── Init ──────────────────────────────────────────────
        public override void Init(MyObjectBuilder_EntityBase ob)
        {
            NeedsUpdate = MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            _warhead = Entity as IMyWarhead;
            if (_warhead == null) return;

            PhantombiteMiningSession.Instance?.RegisterCharge(this);

            // Controls und der Handler zum Verstecken der Vanilla-Controls gelten für alle Ladungen:
            // nur EINMAL anlegen (früher hängte jede Ladung einen eigenen Handler an).
            if (!_controlsCreated)
            {
                CreateTerminalControls();
                MyAPIGateway.TerminalControls.CustomControlGetter += HideVanillaControls;
                _controlsCreated = true;
            }

            _warhead.AppendingCustomInfo += OnAppendCustomInfo;

            NeedsUpdate = MyEntityUpdateEnum.EACH_FRAME;
            _initialized = true;
        }

        // ── Update ────────────────────────────────────────────
        private bool _wasCountingDown = false;
        private int  _refreshTick     = 0;

        public override void UpdateBeforeSimulation()
        {
            if (!_initialized || _warhead == null || _warhead.Closed) return;

            bool counting = _warhead.IsCountingDown;

            // Farbe: lila wenn Countdown aktiv, zurück wenn nicht
            if (counting && !_wasCountingDown)
            {
                _warhead.CubeGrid.ColorBlocks(_warhead.Position, _warhead.Position,
                    new VRageMath.Vector3(0.73f, 0.55f, 0.75f));
                _wasCountingDown = true;
                MyLog.Default.WriteLineAndConsole(
                    $"[PBMining] COUNTDOWN GESTARTET: SubtypeId={_warhead.BlockDefinition.SubtypeName} DetonationTime={_warhead.DetonationTime:F2}s");
            }

            // Timer-Anzeige jede Sekunde aktualisieren (60 Ticks)
            if (counting)
            {
                _refreshTick++;
                if (_refreshTick >= 60)
                {
                    _refreshTick = 0;
                    _warhead.RefreshCustomInfo();
                    if (PhantombiteMiningSession.DebugEnabled)
                        MyLog.Default.WriteLineAndConsole(
                            $"[PBMining] COUNTDOWN LAEUFT: DetonationTime={_warhead.DetonationTime:F2}s _oreSpawned={_oreSpawned}");
                }
            }

            // Erz spawnen kurz vor Detonation
            if (!_oreSpawned && counting && _warhead.DetonationTime <= 0.05f)
            {
                _oreSpawned = true;
                var data = ChargeDefinitions.Get(_warhead.BlockDefinition.SubtypeName);

                MyLog.Default.WriteLineAndConsole(
                    $"[PBMining] TRIGGER GEFEUERT! SubtypeId={_warhead.BlockDefinition.SubtypeName} " +
                    $"Type={data.Type} IsServer={MyAPIGateway.Multiplayer.IsServer} " +
                    $"Instance={(PhantombiteMiningSession.Instance != null ? "OK" : "NULL")} " +
                    $"MiningRadius={MiningRadius} Pos={_warhead.GetPosition():F1}");

                if (data.Type == ChargeType.Terrain)
                {
                    if (PhantombiteMiningSession.DebugEnabled)
                        MyLog.Default.WriteLineAndConsole("[PBMining] -> Type ist Terrain, kein Erz-Spawn.");
                }
                else if (!MyAPIGateway.Multiplayer.IsServer)
                {
                    if (PhantombiteMiningSession.DebugEnabled)
                        MyLog.Default.WriteLineAndConsole("[PBMining] -> Kein Server, kein Spawn.");
                }
                else if (PhantombiteMiningSession.Instance == null)
                {
                    MyLog.Default.WriteLineAndConsole("[PBMining] -> Session Instance ist NULL!");
                }
                else
                {
                    PhantombiteMiningSession.Instance.EnqueueSpawnOre(this);
                    if (PhantombiteMiningSession.DebugEnabled)
                        MyLog.Default.WriteLineAndConsole("[PBMining] -> EnqueueSpawnOre aufgerufen.");
                }
            }
        }

        public override void Close()
        {
            PhantombiteMiningSession.Instance?.UnregisterCharge(this);
            if (_warhead != null)
                _warhead.AppendingCustomInfo -= OnAppendCustomInfo;
            base.Close();
        }

        // ── DetailedInfo ──────────────────────────────────────
        private void OnAppendCustomInfo(IMyTerminalBlock block, StringBuilder sb)
        {
            try
            {
                string subtype  = _warhead.BlockDefinition.SubtypeName;
                var    data     = ChargeDefinitions.Get(subtype);
                string typeName = ChargeDefinitions.GetDisplayName(subtype);

                sb.AppendLine("=== Mining Charge ===");
                sb.AppendLine($"Typ: {typeName}");
                sb.AppendLine($"Radius: {data.MaxRadius:F1}m");

                if (!_sync)
                {
                    sb.AppendLine("Sync: AUS");
                }
                else
                {
                    string mainTag = _isMain ? "  |  MAIN" : "";
                    sb.AppendLine($"Sync: AN{mainTag}");

                    if (_warhead.IsCountingDown)
                        sb.AppendLine($"COUNTDOWN: {_warhead.DetonationTime:F1}s");

                    sb.AppendLine($"Frequenz: {_frequency}");

                    if (!_warhead.IsCountingDown)
                        sb.AppendLine(_isMain ? "Main: JA" : "Main: NEIN");

                    int count = PhantombiteMiningSession.Instance?.CountSyncedCharges(_frequency) ?? 0;
                    sb.AppendLine($"Gesynct: {count}/{data.MaxSync} auf Freq {_frequency}");
                    sb.AppendLine($"Sync-Radius: {_syncRadius:F0}m");

                    if (!_warhead.IsCountingDown && _isMain)
                        sb.AppendLine($"Timer: {_timerSeconds:F1}s");
                }
            }
            catch (Exception ex)
            {
                MyLog.Default.WriteLine($"[PhantombiteMining] OnAppendCustomInfo error: {ex.Message}");
            }
        }

        // ── Vanilla Controls verstecken ───────────────────────
        private static readonly HashSet<string> _ourControlIds = new HashSet<string>
        {
            "PBM_Sep1", "PBM_Sync", "PBM_Frequency", "PBM_Main",
            "PBM_SyncRadius", "PBM_Sep2", "PBM_Timer",
            "PBM_Start", "PBM_Sep3", "PBM_Arm", "PBM_Detonate",
            "Name", "ShowInTerminal", "ShowInToolbarConfig", "ShowOnHUD",
            "ShowInInventory", "CustomData"
        };

        private static readonly HashSet<string> _vanillaHide = new HashSet<string>
        {
            "DetonationTime", "StartCountdown", "StopCountdown", "Safety", "Detonate",
        };

        private static void HideVanillaControls(IMyTerminalBlock block, List<IMyTerminalControl> controls)
        {
            if (!ChargeDefinitions.IsCharge(block.BlockDefinition.SubtypeName)) return;

            foreach (var c in controls)
            {
                if (_ourControlIds.Contains(c.Id)) continue;

                if (_vanillaHide.Contains(c.Id))
                    c.Visible = b => !ChargeDefinitions.IsCharge(b.BlockDefinition.SubtypeName);
                else
                    c.Enabled = b => !ChargeDefinitions.IsCharge(b.BlockDefinition.SubtypeName);
            }
        }

        // ── Zugriff ───────────────────────────────────────────
        /// <summary>Darf dieser Spieler (SteamId) die Ladung bedienen? Der Server prüft das bei Netzwerk-Befehlen.</summary>
        public bool CanBeUsedBy(ulong steamId)
        {
            if (_warhead == null) return false;
            long identityId = MyAPIGateway.Players.TryGetIdentityId(steamId);
            return identityId != 0 && _warhead.HasPlayerAccess(identityId);
        }

        // ── Zündung ───────────────────────────────────────────
        public void DetonateImmediate()
        {
            if (_warhead == null) return;
            _warhead.IsArmed = true;
            _warhead.Detonate();
        }

        public void FireWithTimer(float seconds, float radius)
        {
            if (_warhead == null || _fired) return;
            _fired  = true;
            _warhead.IsArmed        = true;
            _warhead.DetonationTime = seconds;
            _warhead.StartCountdown();
        }

        private void FireSolo()
        {
            if (_warhead == null || _fired) return;
            PhantombiteMiningSession.Instance?.RequestSoloFire(EntityId, _timerSeconds);
        }

        private void FireGroup()
        {
            PhantombiteMiningSession.Instance?.RequestGroupFire(_frequency, EntityId, _timerSeconds, MiningRadius);
        }

        // ── Terminal Controls ─────────────────────────────────
        private static IMyTerminalControlSlider   _ctrlFreq;
        private static IMyTerminalControlCheckbox _ctrlMain;
        private static IMyTerminalControlSlider   _ctrlSyncRadius;

        private static void RefreshSyncControls()
        {
            _ctrlFreq?.UpdateVisual();
            _ctrlMain?.UpdateVisual();
            _ctrlSyncRadius?.UpdateVisual();
        }

        private void CreateTerminalControls()
        {
            // ── Separator ──
            var sep = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSeparator, IMyWarhead>("PBM_Sep1");
            sep.Visible = IsCharge;
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(sep);

            // ── SYNC ──
            var sync = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCheckbox, IMyWarhead>("PBM_Sync");
            sync.Title   = MyStringId.GetOrCompute("Sync");
            sync.Tooltip = MyStringId.GetOrCompute("Enable group detonation with other charges on the same frequency.");
            sync.Visible = IsCharge;
            sync.Enabled = IsCharge;
            sync.Getter  = b => GetLogic(b)?._sync ?? false;
            sync.Setter  = (b, v) =>
            {
                var l = GetLogic(b);
                if (l == null) return;
                if (v)
                {
                    // Prüfen ob MaxSync auf dieser Frequenz erreicht
                    var data = ChargeDefinitions.Get(b.BlockDefinition.SubtypeName);
                    int count = PhantombiteMiningSession.Instance?.CountSyncedCharges(l._frequency) ?? 0;
                    if (count >= data.MaxSync) return;
                }
                l._sync = v;
                RefreshSyncControls();
                b.RefreshCustomInfo();
            };
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(sync);

            // ── FREQUENCY ──
            var freq = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSlider, IMyWarhead>("PBM_Frequency");
            freq.Title   = MyStringId.GetOrCompute("Frequency");
            freq.Tooltip = MyStringId.GetOrCompute("Channel for synchronized detonation (1-10). Max 10 charges per channel.");
            freq.Visible = IsCharge;
            freq.Enabled = b => IsCharge(b) && (GetLogic(b)?._sync ?? false);
            freq.SetLimits(1, 10);
            freq.Getter  = b => (float)(GetLogic(b)?._frequency ?? 1);
            freq.Setter  = (b, v) =>
            {
                var l = GetLogic(b);
                if (l != null) { l._frequency = (int)Math.Round(v); b.RefreshCustomInfo(); }
            };
            freq.Writer  = (b, sb) => sb.Append(GetLogic(b)?._frequency ?? 1);
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(freq);
            _ctrlFreq = freq;

            // ── MAIN ──
            var main = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCheckbox, IMyWarhead>("PBM_Main");
            main.Title   = MyStringId.GetOrCompute("Main");
            main.Tooltip = MyStringId.GetOrCompute("This charge controls the timer for all synced charges on this frequency.");
            main.Visible = IsCharge;
            main.Enabled = b =>
            {
                if (!IsCharge(b)) return false;
                var l = GetLogic(b);
                if (l == null || !l._sync) return false;
                if (l._isMain) return true;
                return !(PhantombiteMiningSession.Instance != null &&
                         PhantombiteMiningSession.Instance.OtherMainExists(l._frequency, l.EntityId));
            };
            main.Getter  = b => GetLogic(b)?._isMain ?? false;
            main.Setter  = (b, v) =>
            {
                var l = GetLogic(b);
                if (l == null) return;
                if (v && PhantombiteMiningSession.Instance != null &&
                    PhantombiteMiningSession.Instance.OtherMainExists(l._frequency, l.EntityId)) return;
                l._isMain = v;
                b.RefreshCustomInfo();
            };
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(main);
            _ctrlMain = main;

            // ── SYNC RADIUS ──
            var sradius = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSlider, IMyWarhead>("PBM_SyncRadius");
            sradius.Title   = MyStringId.GetOrCompute("Sync Radius (m)");
            sradius.Tooltip = MyStringId.GetOrCompute("How far this charge reaches to find neighboring sync charges.");
            sradius.Visible = IsCharge;
            sradius.Enabled = b => IsCharge(b) && (GetLogic(b)?._sync ?? false);
            sradius.SetLimits(10, 200);
            sradius.Getter  = b => GetLogic(b)?._syncRadius ?? 50f;
            sradius.Setter  = (b, v) => { var l = GetLogic(b); if (l != null) l._syncRadius = v; };
            sradius.Writer  = (b, sb) => sb.Append((GetLogic(b)?._syncRadius ?? 50f).ToString("F0")).Append("m");
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(sradius);
            _ctrlSyncRadius = sradius;

            // ── Separator ──
            var sep2 = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSeparator, IMyWarhead>("PBM_Sep2");
            sep2.Visible = IsCharge;
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(sep2);

            // ── TIMER ──
            var timer = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSlider, IMyWarhead>("PBM_Timer");
            timer.Title   = MyStringId.GetOrCompute("Timer (s)");
            timer.Tooltip = MyStringId.GetOrCompute("Countdown before detonation.");
            timer.Visible = IsCharge;
            timer.Enabled = b =>
            {
                if (!IsCharge(b)) return false;
                var l = GetLogic(b);
                if (l == null) return true;
                if (l._warhead?.IsCountingDown == true) return false;
                if (!l._sync) return true;
                return l._isMain;
            };
            timer.SetLimits(1, 120);
            timer.Getter  = b =>
            {
                var l = GetLogic(b);
                if (l == null) return 10f;
                return (l._warhead?.IsCountingDown == true) ? l._warhead.DetonationTime : l._timerSeconds;
            };
            timer.Setter  = (b, v) => { var l = GetLogic(b); if (l != null && !(l._warhead?.IsCountingDown ?? false)) l._timerSeconds = v; };
            timer.Writer  = (b, sb) =>
            {
                var l = GetLogic(b);
                if (l == null) { sb.Append("10s"); return; }
                float val = (l._warhead?.IsCountingDown == true) ? l._warhead.DetonationTime : l._timerSeconds;
                sb.Append(val.ToString("F1")).Append("s");
            };
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(timer);

            // ── START ──
            var start = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlButton, IMyWarhead>("PBM_Start");
            start.Title   = MyStringId.GetOrCompute("Start Countdown");
            start.Tooltip = MyStringId.GetOrCompute("Detonate this charge or group (if Main).");
            start.Visible = IsCharge;
            start.Enabled = b =>
            {
                if (!IsCharge(b)) return false;
                var l = GetLogic(b);
                if (l == null) return true;
                if (!l._sync) return true;
                return l._isMain;
            };
            start.Action = b =>
            {
                var l = GetLogic(b);
                if (l == null) return;
                if (!l._sync) l.FireSolo();
                else if (l._isMain) l.FireGroup();
            };
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(start);

            // ── Separator ──
            var sep3 = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlSeparator, IMyWarhead>("PBM_Sep3");
            sep3.Visible = IsCharge;
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(sep3);

            // ── ARM — ausgegraut wenn Sync aktiv ──
            var arm = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlCheckbox, IMyWarhead>("PBM_Arm");
            arm.Title   = MyStringId.GetOrCompute("Entsichern");
            arm.Tooltip = MyStringId.GetOrCompute("Arm or disarm this charge. Disabled when Sync is active.");
            arm.OnText  = MyStringId.GetOrCompute("An");
            arm.OffText = MyStringId.GetOrCompute("Aus");
            arm.Visible = IsCharge;
            arm.Enabled = b => IsCharge(b) && !(GetLogic(b)?._sync ?? false);
            arm.Getter  = b => GetLogic(b)?._warhead?.IsArmed ?? false;
            arm.Setter  = (b, v) => { var l = GetLogic(b); if (l?._warhead != null) l._warhead.IsArmed = v; };
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(arm);

            // ── SOFORT SPRENGEN ──
            var detonate = MyAPIGateway.TerminalControls.CreateControl<IMyTerminalControlButton, IMyWarhead>("PBM_Detonate");
            detonate.Title   = MyStringId.GetOrCompute("Sprengung");
            detonate.Tooltip = MyStringId.GetOrCompute("Immediately detonate. Disabled when Sync is active.");
            detonate.Visible = IsCharge;
            detonate.Enabled = b =>
            {
                if (!IsCharge(b)) return false;
                var l = GetLogic(b);
                if (l?._sync ?? false) return false;
                return l?._warhead?.IsArmed ?? false;
            };
            detonate.Action = b =>
            {
                var l = GetLogic(b);
                if (l == null || l._warhead == null || !l._warhead.IsArmed) return;
                // Über Queue-Kanal an Server senden — funktioniert auch auf Dedicated Server
                PhantombiteMiningSession.Instance?.RequestDetonateNow(l.EntityId);
            };
            MyAPIGateway.TerminalControls.AddControl<IMyWarhead>(detonate);

            // ── Toolbar Actions ──
            var soloAction = MyAPIGateway.TerminalControls.CreateAction<IMyWarhead>("PBM_SoloFire");
            soloAction.Name    = new StringBuilder("Solo Detonate");
            soloAction.Icon    = @"Textures\GUI\Icons\Actions\NeutralToggle.dds";
            soloAction.Writer  = (b, sb) => sb.Append("Solo Det.");
            soloAction.Enabled = IsCharge;
            soloAction.Action  = b => GetLogic(b)?.FireSolo();
            MyAPIGateway.TerminalControls.AddAction<IMyWarhead>(soloAction);

            var groupAction = MyAPIGateway.TerminalControls.CreateAction<IMyWarhead>("PBM_GroupFire");
            groupAction.Name    = new StringBuilder("Group Detonate");
            groupAction.Icon    = @"Textures\GUI\Icons\Actions\NeutralToggle.dds";
            groupAction.Writer  = (b, sb) => sb.Append("Group Det.");
            groupAction.Enabled = b => IsCharge(b) && (GetLogic(b)?._isMain ?? false);
            groupAction.Action  = b => GetLogic(b)?.FireGroup();
            MyAPIGateway.TerminalControls.AddAction<IMyWarhead>(groupAction);
        }

        // ── Hilfsfunktionen ───────────────────────────────────
        private static bool IsCharge(IMyTerminalBlock b)
            => ChargeDefinitions.IsCharge(b.BlockDefinition.SubtypeName);

        private static MiningChargeController GetLogic(IMyTerminalBlock b)
            => b?.GameLogic?.GetAs<MiningChargeController>();
    }
}