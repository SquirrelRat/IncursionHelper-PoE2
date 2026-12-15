using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using ExileCore2;
using ExileCore2.PoEMemory;
using ExileCore2.PoEMemory.MemoryObjects;
using Input = ExileCore2.Input;
using RectangleF = ExileCore2.Shared.RectangleF;

namespace IncursionHelper
{
    public class RewardInfo
    {
        public string Title;
        public string Description;
    }

    public class TrackedReward
    {
        public Entity Entity;
        public RewardInfo Info;
    }

    public class TileOverlayInfo
    {
        public string Id;
        public string Text;
        public Color Color;
        public bool Destabilizes;
        public bool IsUpgradeTarget;
        // Parsed "Tier N" from the tooltip (0 = unknown).
        public int Tier;
        // TempleRoomConnectionDirections bits (Left=1 Forward=2 Right=4 Backward=8).
        public int Connections;
    }

    public partial class IncursionHelper : BaseSettingsPlugin<Settings>
    {
        #region Constants & Fields
        private const string PEDESTAL_METADATA = "Metadata/MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_";
        private const string ENCOUNTER_METADATA = "IncursionPedestalEncounter";
        private const string BENCH_PREFIX = "Metadata/MiscellaneousObjects/LeagueIncursionNew/IncursionBench";
        private const int TempleGridSize = 9;
        private const int TempleTileCount = TempleGridSize * TempleGridSize;
        private const int LabelBottomInset = 15;

        private readonly List<TrackedReward> _rewards = new();
        private readonly List<(Element Label, Color Color)> _medallionLabels = new();

        private Dictionary<(int X, int Y), TileOverlayInfo> _cachedTileOverlays = new();
        private DateTime _lastTempleUpdate = DateTime.MinValue;
        private readonly TimeSpan _templeUpdateInterval = TimeSpan.FromSeconds(1);

        private static readonly Color[] _upgradePalette = new[]
        {
            Color.LightGreen,
            Color.Cyan,
            Color.Yellow,
            Color.Magenta,
            Color.Orange,
            Color.Pink
        };
        #endregion

        #region Mappings
        private static readonly Dictionary<string, RewardInfo> _rewardMapping = new()
        {
            { "ExtractAllSocketables", new RewardInfo { Title = "Extraction Workbench", Description = "Return Augments/Cores (Destroy Item)" } },
            { "WeaponOrArmourQualityLow", new RewardInfo { Title = "Forging Workbench", Description = "Improve Quality" } },
            { "WeaponOrArmourQualityMid", new RewardInfo { Title = "Forging Workbench", Description = "Greatly Improve Quality" } },
            { "WeaponOrArmourQualityHigh", new RewardInfo { Title = "Masterwork Forge", Description = "Quality >20% (Risk Corrupt)" } },
            { "WeaponOrArmourQualityHighMultiple", new RewardInfo { Title = "Triumphant Forge", Description = "Quality >20% (Risk Corrupt)" } },
            { "ForgingMechanism", new RewardInfo { Title = "Forging Mechanism", Description = "Add Augment Socket" } },
            { "GemQualityLow", new RewardInfo { Title = "Gemcutter", Description = "Improve Gem Quality" } },
            { "GemQualityMid", new RewardInfo { Title = "Gemcutting Mechanism", Description = "Greatly Improve Gem Quality" } },
            { "GemSockets", new RewardInfo { Title = "Gemcutting Workbench", Description = "3 Support Sockets" } },
            { "DoubleCorruptGem", new RewardInfo { Title = "Gem Corrupter", Description = "Modify Corrupted Gem" } },
            { "CorruptTablet", new RewardInfo { Title = "Corrupted Precursor Machine", Description = "Modify Tablet (Chance Destroy)" } },
            { "MutateUnique", new RewardInfo { Title = "Morphology Mechanism", Description = "Reroll Corrupted Unique Mods" } },
            { "ModifySoulcore", new RewardInfo { Title = "Soul Core Infuser", Description = "Modify Soul Core (Chance Destroy)" } },
            { "ModifySoulcoreAlchemyLab", new RewardInfo { Title = "Alchemy Workbench", Description = "Normal/Magic -> Rare (4 Mods)" } },
            { "Doctor", new RewardInfo { Title = "Corruption Altar", Description = "Corrupt Item (Unpredictable)" } },
            { "CampaignCurrency", new RewardInfo { Title = "Exalted Workbench", Description = "Augment Rare Item" } },
            { "Regal", new RewardInfo { Title = "Regal Workbench", Description = "Magic -> Rare (+1 Mod)" } },
            { "CorruptionInstiller", new RewardInfo { Title = "Corruption Instiller", Description = "Modify Corrupted Equip/Jewel" } }
        };

        private record RoomDef(string Name, string Type, string Overlay, Color Color, bool IsMaxTier = false);

        private static readonly List<RoomDef> _roomDefinitions = new()
        {
            new("Crimson Hall", "Corruption Chamber", "Item Corrupt", Color.Red),
            new("Catalyst of Corruption", "Corruption Chamber", "Item Corrupt", Color.Red),
            new("Locus of Corruption", "Corruption Chamber", "Double Corrupt", Color.Red),
            new("Rapture of Corruption", "Corruption Chamber", "Double Corrupt", Color.Red, true),
            
            new("Thaumaturge's Laboratory", "Thaumaturge", "3 Support Sockets", Color.Red),
            new("Thaumaturge's Cuttery", "Thaumaturge", "Gem Quality", Color.Red),
            new("Thaumaturge's Cathedral", "Thaumaturge", "Gem Corrupt", Color.Red),
            new("Thaumaturge's Culmination", "Thaumaturge", "Gem Corrupt", Color.Red, true),

            new("Chamber of Souls", "Alchemy Lab", "Soul Core / Rarity", Color.Red),
            new("Core Machinarium", "Alchemy Lab", "Soul Core / Rarity", Color.Red),
            new("Grand Phylactory", "Alchemy Lab", "Corrupt Soul Core", Color.Red),
            new("Decorous Phylactory", "Alchemy Lab", "Corrupt Soul Core", Color.Red, true),

            new("Tablet Research Vault", "Tablets Vault", "Tablet Corrupt", Color.Red),
            
            new("Altar of Sacrifice", "Sacrificial Chamber", "Unique Item", Color.Orange),
            new("Hall of Offerings", "Sacrificial Chamber", "Unique Item", Color.Orange),
            new("Apex of Oblation", "Sacrificial Chamber", "Vaal Unique Mod", Color.Orange),
            new("Empyrean of Blood", "Sacrificial Chamber", "Vaal Unique Mod", Color.Orange, true),
            new("Ancient Reliquary Vault", "Uniques Vault", "Unique Item", Color.Orange),
            
            new("Kishara's Vault", "Currency Vault", "Currency", Color.Gold),
            new("Jiquani's Vault", "Augments Vault", "High Lvl Rune", Color.Cyan),
            new("Vault of Reverence", "Lineage Gems Vault", "Lineage Gem", Color.Cyan),
            
            new("Commander's Chamber", "Commander", "Uromoti Medallion", Color.Wheat),
            new("Commander's Hall", "Commander", "Uromoti Medallion", Color.Wheat),
            new("Commander's Headquarters", "Commander", "Uromoti Medallion", Color.Wheat),
            new("Commander's Station", "Commander", "Uromoti Medallion", Color.Wheat, true),
            
            new("Spymaster's Study", "Spymaster", "Juatalotli Medallion", Color.Wheat),
            new("Hall of Shadows", "Spymaster", "Juatalotli Medallion", Color.Wheat),
            new("Omnipresent Panopticon", "Spymaster", "Juatalotli Medallion", Color.Wheat),
            new("Espionage Core", "Spymaster", "Juatalotli Medallion", Color.Wheat, true),
            
            new("Workshop", "Golem Works", "Quipolatl Medallion", Color.Wheat),
            new("Automaton Lab", "Golem Works", "Quipolatl Medallion", Color.Wheat),
            new("Stone Legion", "Golem Works", "Quipolatl Medallion", Color.Wheat),
            new("Precision of Science", "Golem Works", "Quipolatl Medallion", Color.Wheat, true),
            
            new("Architect's Chamber", "Architect's Chamber", "Xopec/Azcapa", Color.Wheat),

            new("Bronzeworks", "Smithy", "Quality Bench", Color.LightGray),
            new("Chamber of Iron", "Smithy", "Augment Socket", Color.LightGray),
            new("Golden Forge", "Smithy", "Quality >20%", Color.LightGray),
            new("Immaculate Forge", "Smithy", "Quality >20%", Color.LightGray, true),
            
            new("Dynamo", "Generator", "Power Nearby", Color.LightGray),
            new("Shrine of Empowerment", "Generator", "Power Nearby", Color.LightGray),
            new("Solar Nexus", "Generator", "Power Nearby", Color.LightGray),
            new("Infinite Horizon", "Generator", "Power Nearby", Color.LightGray, true),
            
            new("Surgeon's Ward", "Flesh Surgeon", "Limb Mod", Color.LightGray),
            new("Surgeon's Theatre", "Flesh Surgeon", "Limb Mod", Color.LightGray),
            new("Surgeon's Symphony", "Flesh Surgeon", "Limb Mod", Color.LightGray),
            new("Surgical Glory", "Flesh Surgeon", "Limb Mod", Color.LightGray, true),
            
            new("Extraction Chamber", "Extraction Chamber", "Extract Augments", Color.LightGray),
            
            new("Royal Access Chamber", "Royal Access Chamber", "Access Atziri", Color.Magenta),
            new("Atziri's Chamber", "Atziri's Chamber", "Atziri", Color.Magenta),
            new("Sacrifice Room", "Sacrifice Room", "Upgrade Room", Color.Magenta),

            new("Path", "Path", "", Color.LightGray),
            new("Guardhouse", "Garrison", "Equip Mod", Color.LightGray),
            new("Barracks", "Garrison", "Equip Mod", Color.LightGray),
            new("Hall of War", "Garrison", "Equip Mod", Color.LightGray),
            new("Warrior Assembly", "Garrison", "Equip Mod", Color.LightGray, true),
            
            new("Depot", "Armoury", "Equipment", Color.LightGray),
            new("Arsenal", "Armoury", "Equipment", Color.LightGray),
            new("Gallery", "Armoury", "Equipment", Color.LightGray),
            new("Royal Reserves", "Armoury", "Equipment", Color.LightGray, true),
            
            new("Prosthetic Research", "Synthflesh Lab", "Exp Bonus", Color.LightGray),
            new("Synthflesh Sanctum", "Synthflesh Lab", "Exp Bonus", Color.LightGray),
            new("Crucible of Transcendence", "Synthflesh Lab", "Exp Bonus", Color.LightGray),
            new("Supremacy of Function", "Synthflesh Lab", "Exp Bonus", Color.LightGray, true),
            
            new("Viper's Loyals", "Legion Barracks", "Rare Monsters", Color.LightGray),
            new("Elite Legion", "Legion Barracks", "Rare Monsters", Color.LightGray),
            new("Unmatched Legionnaires", "Legion Barracks", "Rare Monsters", Color.LightGray, true),
            
            new("Steelflesh Quarters", "Transcendent Barracks", "Magic Monsters", Color.LightGray),
            new("Collective Legion", "Transcendent Barracks", "Magic Monsters", Color.LightGray),
            new("Chamber of the Perfected", "Transcendent Barracks", "Magic Monsters", Color.LightGray, true),
            
            new("Foyer", "Entrance", "", Color.LightGray),
            new("Sealed Vault", "Treasure Vault", "Chests", Color.LightGray),
            new("Powered Path", "Path", "", Color.LightGray),
            new("Sacrifice a Room to Upgrade Sacrificial Chamber", "Sacrifice Room", "Upgrade Room", Color.Magenta),

            new("Terraforming Research: Water", "Terraforming Research", "Water Area", Color.LightGray),
            new("Terraforming Research: Mountain", "Terraforming Research", "Mountain Area", Color.LightGray),
            new("Terraforming Research: Grass", "Terraforming Research", "Grass Area", Color.LightGray),
            new("Terraforming Research: Forest", "Terraforming Research", "Forest Area", Color.LightGray),
            new("Terraforming Research: Swamp", "Terraforming Research", "Swamp Area", Color.LightGray),
            new("Terraforming Research: Desert", "Terraforming Research", "Desert Area", Color.LightGray),
        };

        private static readonly Dictionary<string, (string Text, Color Color)> _roomNameMapping = 
            _roomDefinitions.ToDictionary(r => r.Name, r => (r.Overlay, r.Color));

        private static readonly Dictionary<string, string> _roomTypes = 
            _roomDefinitions.ToDictionary(r => r.Name, r => r.Type);

        private static readonly HashSet<string> _maxTierRooms = 
            _roomDefinitions.Where(r => r.IsMaxTier).Select(r => r.Name).ToHashSet();

        private static readonly Dictionary<string, Color> _medallionColors = new()
        {
            { "Juatalotli", Color.LightGreen },
            { "Hayoxi", Color.Yellow },
            { "Quipolatl", Color.Magenta },
            { "Uromoti", Color.Orange },
            { "Xopec", Color.Blue },
            { "Azcapa", Color.Cyan },
            { "Estazunti", Color.Gold },
            { "Zantipi", Color.OrangeRed },
            { "Puhuarte", Color.Purple }
        };

        private static readonly Dictionary<string, string> _medallionDescriptions = new()
        {
            { "Juatalotli", "Prevent next Destabilisation" },
            { "Hayoxi", "Reroll Restricted Room" },
            { "Quipolatl", "Improve Room Tier" },
            { "Uromoti", "Add Room" },
            { "Xopec", "Increase Max Crystal Capacity" },
            { "Azcapa", "Increase Max Medallion Capacity" },
            { "Estazunti", "Extra Restricted Room Card" },
            { "Zantipi", "Add Waystone Modifier" },
            { "Puhuarte", "Reroll Room Cards" }
        };

        // Upgrade graph: card room-type -> tier names its cards can
        // upgrade. Cross-checked 2026-12-14 against
        // Incursion2Rooms.dat (Incursion2Room.UpgradedBy): Commander
        // <-> Garrison, Armoury -> Garrison/Legion Barracks, Smithy +
        // AlchemyLab -> Armoury, Golem Works -> Smithy, Thaumaturge ->
        // Generator/Alchemy Lab/Corruption, Sacrificial Chamber ->
        // Generator/Thaumaturge/Corruption, Spymaster -> Legion
        // Barracks, Flesh Surgeon <-> Synthflesh Lab, Transcendent
        // Barracks -> Commander. Sacrifice Room -> Altar of Sacrifice
        // is a special single-use upgrade with no dat link.
        private static readonly Dictionary<string, List<string>> _upgradedBy = new()
        {
            { "Commander", new List<string> { "Guardhouse", "Barracks", "Hall of War", "Warrior Assembly" } },
            { "Armoury", new List<string> { "Guardhouse", "Barracks", "Hall of War", "Warrior Assembly", "Viper's Loyals", "Elite Legion", "Unmatched Legionnaires" } },
            { "Alchemy Lab", new List<string> { "Depot", "Arsenal", "Gallery", "Royal Reserves" } },
            { "Garrison", new List<string> { "Commander's Chamber", "Commander's Hall", "Commander's Headquarters", "Commander's Station" } },
            { "Transcendent Barracks", new List<string> { "Commander's Chamber", "Commander's Hall", "Commander's Headquarters", "Commander's Station" } },
            { "Smithy", new List<string> { "Depot", "Arsenal", "Gallery", "Royal Reserves" } },
            { "Golem Works", new List<string> { "Bronzeworks", "Chamber of Iron", "Golden Forge", "Immaculate Forge" } },
            { "Thaumaturge", new List<string> { "Dynamo", "Shrine of Empowerment", "Solar Nexus", "Infinite Horizon", "Chamber of Souls", "Core Machinarium", "Grand Phylactory", "Decorous Phylactory", "Crimson Hall", "Catalyst of Corruption", "Locus of Corruption", "Rapture of Corruption" } },
            { "Sacrificial Chamber", new List<string> { "Dynamo", "Shrine of Empowerment", "Solar Nexus", "Infinite Horizon", "Thaumaturge's Laboratory", "Thaumaturge's Cuttery", "Thaumaturge's Cathedral", "Thaumaturge's Culmination", "Crimson Hall", "Catalyst of Corruption", "Locus of Corruption", "Rapture of Corruption" } },
            { "Spymaster", new List<string> { "Viper's Loyals", "Elite Legion", "Unmatched Legionnaires" } },
            { "Flesh Surgeon", new List<string> { "Prosthetic Research", "Synthflesh Sanctum", "Crucible of Transcendence", "Supremacy of Function" } },
            { "Synthflesh Lab", new List<string> { "Surgeon's Ward", "Surgeon's Theatre", "Surgeon's Symphony", "Surgical Glory", "Steelflesh Quarters", "Collective Legion", "Chamber of the Perfected" } },
            { "Sacrifice Room", new List<string> { "Altar of Sacrifice" } }
        };

        // Conversions from Incursion2Rooms.dat (ConvertedBy/ConvertedTo):
        // card type -> (source room type, result room type). Synthflesh Lab
        // converts Garrison and Legion Barracks to Transcendent Barracks;
        // Spymaster converts Garrison to Legion Barracks. Verified live in
        // Guardhouse tooltips, whose "Upgraded by" list includes the
        // converter rooms.
        private static readonly Dictionary<string, List<(string From, string To)>> _conversions = new()
        {
            { "Synthflesh Lab", new List<(string, string)> { ("Garrison", "Transcendent Barracks"), ("Legion Barracks", "Transcendent Barracks") } },
            { "Spymaster", new List<(string, string)> { ("Garrison", "Legion Barracks") } }
        };

        // Reverse of _upgradedBy: room (tier) name -> upgrader types,
        // in table order. Built once; replaces per-frame table scans.
        private static readonly Dictionary<string, List<string>> _upgradersByRoomName = BuildUpgradersByRoomName();

        private static Dictionary<string, List<string>> BuildUpgradersByRoomName()
        {
            var d = new Dictionary<string, List<string>>();
            foreach (var kv in _upgradedBy)
                foreach (var roomName in kv.Value)
                {
                    if (!d.TryGetValue(roomName, out var list)) d[roomName] = list = new List<string>();
                    if (!list.Contains(kv.Key)) list.Add(kv.Key);
                }
            return d;
        }

        // Dat room Id -> display name for Terraforming biomes (the dat
        // Name is the shared "Terraforming Research").
        private static readonly Dictionary<string, string> _biomeDisplayNames = new()
        {
            { "BiomeWater", "Terraforming Research: Water" },
            { "BiomeMountain", "Terraforming Research: Mountain" },
            { "BiomeGrass", "Terraforming Research: Grass" },
            { "BiomeForest", "Terraforming Research: Forest" },
            { "BiomeSwamp", "Terraforming Research: Swamp" },
            { "BiomeDesert", "Terraforming Research: Desert" }
        };

        private static readonly Regex _uniqueItemRegex = new Regex(@"<unique>\{(.*?)\}");
        private static readonly Regex _addRoomRegex = new Regex(@"Use to add Room:[\s\r\n]+([^\r\n]+)");

        // First-def colors by room name / type (medallion card "Adds:" lookup).
        private static readonly Dictionary<string, Color> _colorByNameCI =
            BuildColorDict(r => r.Name, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Color> _colorByTypeCI =
            BuildColorDict(r => r.Type, StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, Color> BuildColorDict(Func<RoomDef, string> keySelector, StringComparer comparer)
        {
            var d = new Dictionary<string, Color>(comparer);
            foreach (var def in _roomDefinitions)
            {
                var key = keySelector(def);
                if (!d.ContainsKey(key)) d[key] = def.Color;
            }
            return d;
        }

        // Tier number per tier-name (definitions are in tier order per
        // type; Legion/Transcendent start at tier 2) + max tier per type.
        private static readonly Regex _tierRegex = new Regex(@"Tier\s+(\d)");
        private static readonly Dictionary<string, int> _tierByRoomName = BuildTierByRoomName();
        private static readonly Dictionary<string, int> _maxTierByType = BuildMaxTierByType();

        private static Dictionary<string, int> BuildTierByRoomName()
        {
            var d = new Dictionary<string, int>();
            var counters = new Dictionary<string, int>();
            foreach (var def in _roomDefinitions)
            {
                if (!counters.TryGetValue(def.Type, out var next))
                    next = (def.Type == "Legion Barracks" || def.Type == "Transcendent Barracks") ? 2 : 1;
                d[def.Name] = next;
                counters[def.Type] = next + 1;
            }
            return d;
        }

        private static Dictionary<string, int> BuildMaxTierByType()
        {
            var d = new Dictionary<string, int>();
            foreach (var kv in _tierByRoomName)
            {
                var type = _roomTypes[kv.Key];
                if (!d.TryGetValue(type, out var cur) || kv.Value > cur) d[type] = kv.Value;
            }
            return d;
        }
        #endregion

        #region Core Logic
        // Single reset paths for every lifecycle transition (load,
        // area change, console reopen/close). Patch-layering had four
        // divergent copies that each missed different fields.
        private void ResetTempleCaches()
        {
            _cachedTileOverlays.Clear();
            _cardSlotNames.Clear();
            _pollPanel = null;
            _pollTiles = null;
            _hasAtziriCell = false;
            _atziriCellRect = default;
            _foundConsolePanel = null;
            _lastTempleUpdate = DateTime.MinValue;
            _presentTileIds.Clear();
            _activatedSlot = -1;
            _activatedTargets.Clear();
            _activatedStart = null;
            _lastCardSelectPoll = DateTime.MinValue;
            _tooltipRect = null;
            _tilesByType.Clear();
            _typeColors.Clear();
            _targetColors.Clear();
        }

        private void ResetEncounterState()
        {
            _altarEntity = null;
            _altarStateMachine = null;
            _encounterStates.Clear();
            _activatedCount = 0;
            _totalCount = 0;
            _crystalComplete = false;
            _encounterKnown = false;
            _encounterOpen = false;
            _isComplete = false;
            _linkCount = 0;
            _nextPedestal = null;
            _counterText = string.Empty;
            _encounterPhaseSuffix = string.Empty;
        }

        public override bool Initialise()
        {
            _pedestals.Clear();
            _rewards.Clear();
            ResetEncounterState();
            ResetTempleCaches();
            _consolePanelAddr = 0;
            _consoleWasOpen = false;
            ScanEntities();
            return true;
        }

        public override void AreaChange(AreaInstance area)
        {
            _pedestals.Clear();
            _rewards.Clear();
            ResetEncounterState();
            ResetTempleCaches();
            _consolePanelAddr = 0;
            _consoleWasOpen = false;
            // Entities may already be populated by the time AreaChange
            // fires, and EntityAdded alone would miss them. Scan now;
            // Tick reconciles again while detection is incomplete.
            ScanEntities();
        }

        public override void EntityAdded(Entity entity)
        {
            var meta = entity.Metadata;
            if (string.IsNullOrEmpty(meta)) return;

            if (meta.StartsWith(PEDESTAL_METADATA))
            {
                var parts = meta.Split('_');
                if (parts.Length > 0 && int.TryParse(parts.Last(), out var number))
                {
                    // Dedupe: scans (Initialise/AreaChange/Tick reconcile)
                    // replay EntityAdded for entities already tracked.
                    if (_pedestals.Any(p => p.Entity == entity)) return;
                    if (_pedestals.Any(p => p.Number == number && p.Entity != null && p.Entity.IsValid)) return;
                    _pedestals.RemoveAll(p => p.Number == number);
                    _pedestals.Add(new PedestalInfo { Entity = entity, Number = number });
                }
            }
            else if (meta.Contains(ENCOUNTER_METADATA))
            {
                if (_altarEntity != entity)
                {
                    _altarEntity = entity;
                    _altarStateMachine = null;
                    _encounterStates.Clear();
                }
            }
            else if (meta.StartsWith(BENCH_PREFIX))
            {
                var suffix = meta.Substring(BENCH_PREFIX.Length);
                if (_rewardMapping.TryGetValue(suffix, out var info) && !_rewards.Any(r => r.Entity == entity))
                {
                    _rewards.Add(new TrackedReward { Entity = entity, Info = info });
                }
            }
        }

        public override void EntityRemoved(Entity entity)
        {
            _pedestals.RemoveAll(p => p.Entity == entity);
            _rewards.RemoveAll(r => r.Entity == entity);
            if (_altarEntity == entity)
            {
                _altarEntity = null;
                _altarStateMachine = null;
                _encounterStates.Clear();
            }
        }

        #endregion

        #region Rendering - World
        public override void Render()
        {
            if (!Settings.Enable.Value || !GameController.InGame) return;

            var ui = GameController.IngameState.IngameUi;

            var consolePanel = ResolveTempleConsolePanel(ui);
            if (consolePanel != null)
            {
                // The console UI is rebuilt (pooled children shuffled,
                // dead entries mixed in) on every open: a new panel
                // object means all cached slot/tile identity is stale.
                if (consolePanel.Address != _consolePanelAddr)
                {
                    _consolePanelAddr = consolePanel.Address;
                    ResetTempleCaches();
                }
                _consoleWasOpen = true;
                RenderTempleConsole(consolePanel);
                return;
            }
            if (_consoleWasOpen)
            {
                _consoleWasOpen = false;
                _consolePanelAddr = 0;
                ResetTempleCaches();
            }

            if (ui.PartyElement.IsVisible ||
                ui.SettingsPanel.IsVisible ||
                ui.SocialPanel.IsVisible ||
                ui.AtlasTreePanel.IsVisible ||
                ui.CraftBench.IsVisible ||
                ui.GemcuttingWindow.IsVisible ||
                ui.HelpWindow.IsVisible ||
                ui.InstanceManagerPanel.IsVisible ||
                ui.InventoryPanel.IsVisible ||
                ui.TreePanel.IsVisible ||
                ui.TempleOfferingWindow.IsVisible)
            {
                return;
            }

            var camera = GameController.IngameState.Camera;
            // Screen positions move with the camera every frame; crystal
            // state itself is polled at 10 Hz in Tick and cached.
            foreach (var p in _pedestals) p.UpdateScreen(camera);

            // Altar screen position, computed once per frame for the
            // counter pill and link arcs (Entity.Pos is the expensive
            // uncached lookup the pedestal disc path avoids).
            Vector2? altarPos = null;
            if (_altarEntity != null && _altarEntity.IsValid)
            {
                var a = camera.WorldToScreen(_altarEntity.Pos);
                if (a != Vector2.Zero) altarPos = a;
            }

            if (!_isComplete)
            {
                if (Settings.ShowConnections.Value) RenderLinks(altarPos);
                if (Settings.ShowCircles.Value || Settings.ShowNumbers.Value) RenderPedestalDiscs();
            }

            RenderCounterPill(camera, altarPos);
            
            if (Settings.ShowRewards.Value) 
            {
                RenderRewards(camera);
                RenderGroundItemMedallions();
            }
        }

        private void RenderRewards(Camera camera)
        {
            using (Graphics.SetTextScale(Settings.RewardTextScale.Value))
            {
                foreach (var reward in _rewards)
                {
                    if (reward.Entity == null || !reward.Entity.IsValid || !reward.Entity.IsTargetable) continue;
                    var pos = camera.WorldToScreen(reward.Entity.Pos);
                    if (pos == Vector2.Zero) continue;

                    var titleSize = Graphics.MeasureText(reward.Info.Title);
                    var titlePos = new Vector2(pos.X - titleSize.X / 2, pos.Y - 40);
                    DrawLabel(reward.Info.Title, titlePos, Settings.RewardTitleColor.Value, Color.FromArgb(160, 0, 0, 0));

                    var descSize = Graphics.MeasureText(reward.Info.Description);
                    var descPos = new Vector2(pos.X - descSize.X / 2, titlePos.Y + titleSize.Y + 2);
                    DrawLabel(reward.Info.Description, descPos, Settings.RewardDescColor.Value, Color.FromArgb(160, 0, 0, 0));
                }
            }
        }

        // Detection runs at poll rate in Tick so the per-frame label
        // walk (CollectAllText allocations on every ground label) is
        // not paid every frame; Render only frames the cached matches.
        private void PollGroundMedallions()
        {
            _medallionLabels.Clear();
            if (!Settings.ShowRewards.Value) return;

            var labels = GameController.IngameState.IngameUi.ItemsOnGroundLabels;
            if (labels == null) return;

            foreach (var labelEntity in labels)
            {
                if (labelEntity == null || !labelEntity.IsVisible) continue;

                var label = labelEntity.Label;
                if (label == null || !label.IsVisible) continue;

                var fullText = CollectAllText(label);
                if (string.IsNullOrEmpty(fullText) || !fullText.Contains("Medallion")) continue;

                var color = Color.Aqua;
                foreach (var kvp in _medallionColors)
                {
                    if (fullText.Contains(kvp.Key)) { color = kvp.Value; break; }
                }
                _medallionLabels.Add((label, color));
            }
        }

        private void RenderGroundItemMedallions()
        {
            foreach (var (label, color) in _medallionLabels)
            {
                if (label == null || !label.IsVisible) continue;
                Graphics.DrawFrame(label.GetClientRectCache, color, 3);
            }
        }

        #endregion

        #region Rendering - UI Panels
        #region TempleConsolePanel workaround
        // The console panel is reached purely through the public UI
        // tree: IngameUi.Children[67] (stable across every live probe
        // this session; the top-level list is fixed-order panels, not
        // pooled content), validated by tile shape before use. If the
        // index ever shifts (game patch adds/removes a panel), shape
        // validation fails and resolution falls back to the cached
        // panel, then a live tree signature search. No raw memory
        // offsets anywhere in this region.
        //
        // The typed IngameUIElements.TempleConsolePanel property is
        // deliberately NOT used: verified live 2026-12-14 it returns a
        // stale object (IsValid=False, Tiles=null) while the real
        // console is open. If upstream fixes that mapping, Children[67]
        // can be replaced by the typed property here in one place.
        private Element _foundConsolePanel;
        private DateTime _lastConsoleSearch = DateTime.MinValue;

        private Element ResolveTempleConsolePanel(IngameUIElements ui)
        {
            // Fast path: the known top-level slot for the console,
            // shape-validated so an index shift cannot silently pick
            // the wrong panel.
            try
            {
                if (ui.Children != null && ui.Children.Count > 67)
                {
                    var candidate = ui.Children[67];
                    if (candidate != null && candidate.IsVisible && HasTempleTiles(candidate))
                        return candidate;
                }
            }
            catch { /* fall through to cache/search */ }

            var cacheValid = _foundConsolePanel != null && _foundConsolePanel.IsVisible && HasTempleTiles(_foundConsolePanel);
            if (!cacheValid && DateTime.UtcNow - _lastConsoleSearch >= TimeSpan.FromSeconds(1))
            {
                _lastConsoleSearch = DateTime.UtcNow;
                _foundConsolePanel = FindTempleConsolePanel(ui);
                cacheValid = _foundConsolePanel != null;
            }
            return cacheValid && _foundConsolePanel.IsVisible ? _foundConsolePanel : null;
        }

        // Shape check shared with the poll path: a direct child
        // holding exactly TempleTileCount tile elements. (Index 5 was
        // the live-verified position when written; shape survives
        // layout shifts.)
        private static bool HasTempleTiles(Element panel)
        {
            if (panel?.Children == null) return false;
            foreach (var child in panel.Children)
                if (child?.Children != null && child.Children.Count == TempleTileCount)
                    return true;
            return false;
        }

        private static Element FindTempleConsolePanel(IngameUIElements ui)
        {
            var tops = ui.Children;
            if (tops == null) return null;
            foreach (var panel in tops)
            {
                if (!HasTempleTiles(panel)) continue;
                if (HasTempleConsoleHeader(panel)) return panel;
            }
            return null;
        }

        private static bool HasTempleConsoleHeader(Element panel)
        {
            // Bounded walk (depth <= 3) for the "Temple Console" title.
            var stack = new Stack<(Element, int)>();
            stack.Push((panel, 0));
            while (stack.Count > 0)
            {
                var (el, depth) = stack.Pop();
                if (el == null) continue;
                if (el.Text == "Temple Console") return true;
                if (depth >= 3 || el.Children == null) continue;
                foreach (var child in el.Children) stack.Push((child, depth + 1));
            }
            return false;
        }
        #endregion

        // Containers re-wrapped at poll rate (fresh reads defeat the
        // per-instance Children cache; within an open the lists are
        // stable, verified live). Per-frame loops use these, never a
        // panel wrapper held across frames.
        private Element _pollPanel;
        private Element _pollTiles;
        // Atziri's Chamber cell: a single tile outside the 81-tile grid
        // (verified live 2026-12-14 at panel.Children[7].Children[0]:
        // static 103x89 cell NE of the board, mask icon, tooltip own
        // line "Atziri's Chamber" + "Complete the Royal Access Chamber
        // to unlock"). Resolved structurally at poll time (see
        // ResolveAtziriCell), not by hardcoded index. It is NOT in
        // TempleRoomData while locked, so the grid path can never
        // label it. Rect/identity revalidated at every poll from the
        // fresh wrapper; never cached across opens.
        private RectangleF _atziriCellRect;
        private bool _hasAtziriCell;

        private void RenderTempleConsole(Element panel)
        {
            if (panel == null) return;

            if (DateTime.UtcNow - _lastTempleUpdate > _templeUpdateInterval)
            {
                _lastTempleUpdate = DateTime.UtcNow;
                // Element wrappers cache their Children per instance:
                // a held panel keeps serving its first-read child list
                // forever, while the game reshuffles the pooled slots
                // underneath (verified: repeated .Children returns the
                // same instances; GetObject re-wrap reads fresh).
                // Re-wrap at poll rate; per-frame loops below reuse the
                // result (stable within an open, verified live).
                Element fresh = panel;
                try { fresh = panel.GetObject<Element>(panel.Address) ?? panel; } catch { fresh = panel; }
                _pollPanel = fresh;
                _pollTiles = null;
                if (fresh.Children != null)
                {
                    // The tiles container is the child holding the 81
                    // tile elements (verified live: index 5, but
                    // located by shape so a layout shift does not
                    // silently break the overlay).
                    foreach (var child in fresh.Children)
                    {
                        if (child?.Children != null && child.Children.Count == TempleTileCount)
                        {
                            _pollTiles = child;
                            break;
                        }
                    }
                }
                if (_pollTiles != null)
                    UpdateTempleCache(_pollPanel, _pollTiles);
            }

            var tilesContainer = _pollTiles;
            var freshPanel = _pollPanel ?? panel;
            if (tilesContainer == null) return;

            ComputeCardState(freshPanel);

            var tileKids = tilesContainer.Children;
            if (tileKids == null) return;
            var tileCount = Math.Min(tileKids.Count, TempleTileCount);

            // One rect read per tile per frame, shared by the tile
            // overlays, the placement guide and the hovered-tile test.
            var tileRects = new RectangleF[tileCount];
            for (var i = 0; i < tileCount; i++)
            {
                try { tileRects[i] = tileKids[i].GetClientRect(); }
                catch { tileRects[i] = default; }
            }

            // Hovered tile under the mouse: sets the yellow frame on the
            // matching card lines and the glow frame on the tile itself.
            // The game marks many tiles with a shiny highlight while a card
            // is in hand, so the tile under the cursor wins, not the first
            // highlighted one in pool order. Never returns early and never
            // hides the rest of the board.
            string hoveredRoomName = null;
            RectangleF? hoveredTileRect = null;
            var mousePos = Input.MousePosition;
            for (var i = 0; i < tileCount; i++)
            {
                try
                {
                    var tile = tileKids[i];
                    if (!tile.IsVisible || !tile.HasShinyHighlight) continue;
                    if (!_cachedTileOverlays.TryGetValue(TileCoord(i), out var info)) continue;
                    if (info.Color == Color.LightGray && string.IsNullOrEmpty(info.Text)) continue;
                    var rect = tileRects[i];
                    if (!rect.Contains(mousePos)) continue;
                    hoveredRoomName = info.Id;
                    hoveredTileRect = rect;
                    // Only trust the tile tooltip while the mouse is on
                    // that tile; pooled tooltips report IsVisible when no
                    // tip is shown.
                    if (Settings.AutoHideOnHover.Value)
                    {
                        try
                        {
                            var tileTip = tile.Tooltip;
                            if (tileTip != null && tileTip.IsVisible) _tooltipRect = tileTip.GetClientRect();
                        }
                        catch { /* tooltip unreadable; overlay draws normally */ }
                    }
                    break;
                }
                catch { /* skip one bad tile */ }
            }

            // Everything below is measured once per frame; the draw below
            // only replays Graphics calls in up to four clipped slices
            // around an open tooltip (no element reads, no MeasureText).
            var tilePositions = new Dictionary<string, List<Vector2>>();
            var tileDraws = new List<TileDraw>();
            for (var i = 0; i < tileCount; i++)
            {
                try
                {
                    if (!tileKids[i].IsVisible) continue;
                    if (!_cachedTileOverlays.TryGetValue(TileCoord(i), out var info)) continue;

                    Color? upgradeColor = null;
                    if (_targetColors.TryGetValue(info.Id, out var c)) upgradeColor = c;
                    info.IsUpgradeTarget = upgradeColor.HasValue;

                    var rect = tileRects[i];
                    if (rect.Width <= 0f || rect.Height <= 0f) continue;

                    var isGeneric = info.Color == Color.LightGray;
                    if (isGeneric && !info.IsUpgradeTarget && string.IsNullOrEmpty(info.Text)) continue;

                    var textSize = Graphics.MeasureText(info.Text);
                    var drawPos = new Vector2(rect.Center.X - textSize.X / 2, rect.Bottom - LabelBottomInset);
                    var bg = new RectangleF(drawPos.X - 2, drawPos.Y - 2, textSize.X + 4, textSize.Y + 4);
                    var maxTier = 0;
                    if (info.Tier >= 1 && info.Id != null && _roomTypes.TryGetValue(info.Id, out var typeName))
                        _maxTierByType.TryGetValue(typeName, out maxTier);
                    tileDraws.Add(new TileDraw
                    {
                        Info = info,
                        DisplayColor = upgradeColor ?? info.Color,
                        TextPos = drawPos,
                        Bg = bg,
                        Center = rect.Center,
                        MaxTier = maxTier,
                    });

                    if (info.IsUpgradeTarget)
                    {
                        if (!tilePositions.TryGetValue(info.Id, out var points))
                            tilePositions[info.Id] = points = new List<Vector2>();
                        points.Add(new Vector2(bg.X, bg.Center.Y));
                    }
                }
                catch { /* skip one bad tile */ }
            }

            var chipDraws = PrepareChipDraws(freshPanel, _typeColors, tilePositions, hoveredRoomName);
            var medallionDraws = new List<MedallionDraw>();
            PrepareMedallionDraws(freshPanel, medallionDraws);
            var placementCells = PreparePlacementCells(tileRects, out var placementColor);
            var placementStart = _activatedStart;

            var atziriPos = default(Vector2);
            var atziriBg = default(RectangleF);
            if (_hasAtziriCell)
            {
                var hr = _atziriCellRect;
                var atziriSize = Graphics.MeasureText("Atziri");
                atziriPos = new Vector2(hr.Center.X - atziriSize.X / 2, hr.Bottom - LabelBottomInset);
                atziriBg = new RectangleF(atziriPos.X - 2, atziriPos.Y - 2, atziriSize.X + 4, atziriSize.Y + 4);
            }

            void DrawTempleOverlay()
            {
                // Placement guide: plus markers and (with upgrade lines on)
                // flow lines to the empty cells next to the activated
                // card's targets.
                if (placementCells.Count > 0 && placementStart.HasValue)
                {
                    foreach (var c in placementCells)
                    {
                        if (Settings.ShowUpgradeLines.Value)
                            DrawFlowCurve(placementStart.Value, c, placementColor);
                        const float arm = 11f;
                        Graphics.DrawLine(new Vector2(c.X - arm, c.Y), new Vector2(c.X + arm, c.Y), 3.5f, placementColor);
                        Graphics.DrawLine(new Vector2(c.X, c.Y - arm), new Vector2(c.X, c.Y + arm), 3.5f, placementColor);
                    }
                }

                foreach (var draw in tileDraws)
                    DrawPreparedTileOverlay(draw);

                // Glow frame on the hovered tile (Conq-style expanded frame).
                if (hoveredTileRect.HasValue)
                    DrawDiamondBorder(hoveredTileRect.Value, Color.FromArgb(200, 255, 255, 255), 3f, 6f);

                DrawChipDraws(chipDraws);
                DrawMedallionDraws(medallionDraws);

                // Atziri cell label (outside the 81-tile grid; see
                // _atziriCellRect). Drawn from the poll-validated rect
                // only, every frame the console is open.
                if (_hasAtziriCell)
                {
                    Graphics.DrawBox(atziriBg, Color.FromArgb(210, 0, 0, 0), 6f);
                    Graphics.DrawText("Atziri", atziriPos, Color.Magenta);
                    Graphics.DrawFrame(atziriBg, Color.Magenta, 1);
                }
            }

            // An open tooltip stays in the foreground: the overlay is drawn
            // into the window areas around it, so only the part of a label,
            // chip or curve that lies under the tooltip is cut off.
            var clipRects = ClipRectsAround(_tooltipRect);
            if (clipRects == null)
            {
                DrawTempleOverlay();
            }
            else
            {
                foreach (var clip in clipRects)
                    using (Graphics.BeginRectClip(clip, true))
                        DrawTempleOverlay();
            }
        }

        // Window areas outside the open tooltip box, in client coordinates.
        // Element rects and clip rects are client-relative; only the size
        // comes from GetWindowRectangle, which carries the window's screen
        // position in windowed mode and must not enter the partition.
        // Drawing the overlay inside each area keeps the tooltip readable
        // on top while cutting only the covered part of the overlay. Null
        // when no tooltip is up.
        private List<RectangleF> ClipRectsAround(RectangleF? tooltip)
        {
            if (!tooltip.HasValue || tooltip.Value.Width <= 0f || tooltip.Value.Height <= 0f) return null;
            var t = tooltip.Value;
            var w = GameController.Window.GetWindowRectangle();
            var left = Math.Clamp(t.X, 0f, w.Width);
            var right = Math.Clamp(t.Right, 0f, w.Width);
            var top = Math.Clamp(t.Y, 0f, w.Height);
            var bottom = Math.Clamp(t.Bottom, 0f, w.Height);
            if (right <= left || bottom <= top) return null;

            var rects = new List<RectangleF>(4);
            AddClipRect(rects, 0f, 0f, w.Width, top);
            AddClipRect(rects, 0f, bottom, w.Width, w.Height - bottom);
            AddClipRect(rects, 0f, top, left, bottom - top);
            AddClipRect(rects, right, top, w.Width - right, bottom - top);
            return rects;
        }

        private static void AddClipRect(List<RectangleF> rects, float x, float y, float width, float height)
        {
            if (width > 0.5f && height > 0.5f)
                rects.Add(new RectangleF(x, y, width, height));
        }

        // Tile element index -> temple grid coordinate. Verified live
        // (10/10 non-empty rooms): column-major, index = x * 9 + y.
        private static (int X, int Y) TileCoord(int index) => (index / TempleGridSize, index % TempleGridSize);

        // Pre-measured draw data for one frame; the tooltip clip path may
        // replay the draw calls up to four times, so element reads and
        // MeasureText live in the prepare step only.
        private struct TileDraw
        {
            public TileOverlayInfo Info;
            public Color DisplayColor;
            public Vector2 TextPos;
            public RectangleF Bg;
            public Vector2 Center;
            public int MaxTier;
        }

        private sealed class ChipLineDraw
        {
            public string Text;
            public Color Color;
            public Vector2 TextPos;
            public Vector2 Size;
            public bool YellowFrame;
            public Vector2 CurveStart;
            public List<Vector2> Targets;
        }

        private sealed class ChipDraw
        {
            public RectangleF Box;
            public Color FrameColor;
            public int FrameThickness;
            public List<ChipLineDraw> Lines;
        }

        private sealed class MedallionDraw
        {
            public string Text;
            public Vector2 Pos;
            public Color Color;
            public RectangleF Frame;
        }

        private void PrepareMedallionDraws(Element panel, List<MedallionDraw> draws)
        {
            if (panel?.Children == null || panel.Children.Count <= 11) return;
            var containerL1 = panel.Children[11];
            if (containerL1?.Children == null || containerL1.Children.Count <= 2) return;
            var medallionCards = containerL1.Children[2];
            if (medallionCards?.Children == null) return;

            var windowRect = GameController.Window.GetWindowRectangle();
            for (int i = 0; i < medallionCards.Children.Count; i++)
            {
                // Pooled cards can be dead entries: isolate each read.
                try
                {
                    var card = medallionCards.Children[i];
                    if (card == null || !card.IsVisible) continue;

                    var allText = CollectAllText(card);
                    if (card.Tooltip != null)
                        allText += Environment.NewLine + CollectAllText(card.Tooltip);
                    if (string.IsNullOrEmpty(allText)) continue;

                    var cardRect = card.GetClientRect();
                    string description = null;
                    Color color = Color.White;

                    var match = _addRoomRegex.Match(allText);
                    if (match.Success)
                    {
                        var roomName = match.Groups[1].Value.Trim();
                        description = $"Adds: {roomName}";
                        if (_colorByNameCI.TryGetValue(roomName, out var c)) color = c;
                        else if (_colorByTypeCI.TryGetValue(roomName, out c)) color = c;
                        else color = Color.Orange;
                    }

                    if (description == null)
                    {
                        foreach (var kvp in _medallionDescriptions)
                        {
                            if (allText.Contains(kvp.Key))
                            {
                                description = kvp.Value;
                                if (_medallionColors.TryGetValue(kvp.Key, out var c)) color = c;
                                break;
                            }
                        }
                    }

                    if (description != null)
                    {
                        var textSize = Graphics.MeasureText(description);
                        var drawPos = new Vector2(cardRect.Right + 10, cardRect.Center.Y - textSize.Y / 2);
                        if (drawPos.X + textSize.X > windowRect.Width - 10)
                            drawPos.X = cardRect.Left - 10 - textSize.X;

                        var medBg = new RectangleF(drawPos.X - 2, drawPos.Y - 2, textSize.X + 4, textSize.Y + 4);
                        draws.Add(new MedallionDraw { Text = description, Pos = drawPos, Color = color, Frame = medBg });
                    }
                }
                catch { /* skip one bad card */ }
            }
        }

        private void DrawMedallionDraws(List<MedallionDraw> draws)
        {
            foreach (var m in draws)
            {
                Graphics.DrawBox(m.Frame, Color.FromArgb(210, 0, 0, 0), 8f);
                Graphics.DrawText(m.Text, m.Pos, m.Color);
                Graphics.DrawFrame(m.Frame, m.Color, 1);
            }
        }

        // Card/tile identity is authoritative, not hover-derived: tile
        // rooms come from TempleRoomData (coordinate -> room-type id)
        // read off the live panel, and card slots carry their room
        // name in Children[3] whether hovered or not. Tier display
        // names ("Guardhouse") still come from the tile tooltip's own
        // first line when the tile has one; locked/empty tiles fall
        // back to the dat name ("Atziri's Chamber").
        private readonly Dictionary<int, string> _cardSlotNames = new();
        private long _consolePanelAddr;
        private bool _consoleWasOpen;

        // Poll-built indexes (1 Hz): everything derived from tile/card
        // identity is computed here, not per frame.
        private readonly HashSet<string> _presentTileIds = new();
        // Activated (clicked) room card: the game marks the selected
        // slot by showing Children[0] (the "Selected" card background).
        // Its target tiles and its screen anchor drive the placement
        // guide (plus markers + flow lines to the empty cells).
        private int _activatedSlot = -1;
        private readonly HashSet<string> _activatedTargets = new();
        private Vector2? _activatedStart;
        private DateTime _lastCardSelectPoll = DateTime.MinValue;
        // Live game-tooltip rect (hovered card/tile), if any: the overlay is
        // clipped to the window areas outside it so the tooltip stays in
        // front and only the covered slice of a label/chip/curve is cut.
        private RectangleF? _tooltipRect;
        private readonly Dictionary<string, List<string>> _tilesByType = new();
        private Dictionary<string, Color> _typeColors = new();
        private Dictionary<string, Color> _targetColors = new();

        private static Element GetCardsContainer(Element panel)
        {
            if (panel?.Children == null || panel.Children.Count <= 9) return null;
            var containerL1 = panel.Children[9];
            if (containerL1?.Children == null || containerL1.Children.Count <= 2) return null;
            return containerL1.Children[2];
        }

        private string GetSlotRoomName(int slot)
            => _cardSlotNames.TryGetValue(slot, out var cached) ? cached : null;

        private void PollCardSlots(Element cardsContainer)
        {
            // Slot identity straight from the slot elements: a filled
            // slot carries its room name in Children[3] whether hovered
            // or not (verified live: "Depot"). Card elements are pooled
            // and reused: invisible slots park at stale positions with
            // STALE names ("Garrison" on a hidden slot), so only a
            // visible slot may set a name, and a hidden slot always
            // clears its. (The old code required ALL slots to resolve
            // at once and otherwise learned cards only while hovering
            // them with a visible tooltip.)
            if (cardsContainer?.Children == null) return;
            for (var slot = 0; slot < cardsContainer.Children.Count; slot++)
            {
                try
                {
                    var card = cardsContainer.Children[slot];
                    if (card == null || !card.IsVisible)
                    {
                        _cardSlotNames.Remove(slot);
                        continue;
                    }
                    string text = null;
                    if (card.Children != null && card.Children.Count > 3)
                    {
                        try { text = card.Children[3].Text?.Trim(); } catch { text = null; }
                    }
                    if (!string.IsNullOrEmpty(text) && _roomNameMapping.ContainsKey(text))
                        _cardSlotNames[slot] = text;
                    else
                        _cardSlotNames.Remove(slot);
                }
                catch { _cardSlotNames.Remove(slot); }
            }
        }

        // Poll-time indexes over the cached tile overlays.
        private void RebuildTempleIndexes()
        {
            _presentTileIds.Clear();
            _tilesByType.Clear();
            foreach (var ov in _cachedTileOverlays.Values)
            {
                if (ov?.Id == null) continue;
                _presentTileIds.Add(ov.Id);
                var tileType = _roomTypes.TryGetValue(ov.Id, out var t) ? t : ov.Id;
                if (!_tilesByType.TryGetValue(tileType, out var list))
                    _tilesByType[tileType] = list = new List<string>();
                list.Add(ov.Id);
            }
        }

        // Upgrade colors computed once per poll (inputs only change at
        // the poll); Render reads the fields.
        private void ComputeUpgradeColors(Element panel)
        {
            _typeColors = new Dictionary<string, Color>();
            _targetColors = new Dictionary<string, Color>();

            var cardsContainer = GetCardsContainer(panel);
            if (cardsContainer?.Children == null) return;

            int paletteIndex = 0;
            var usePalette = Settings.UseMultiColorUpgrades.Value;

            for (var slot = 0; slot < cardsContainer.Children.Count; slot++)
            {
                var roomName = GetSlotRoomName(slot);
                if (string.IsNullOrEmpty(roomName)) continue;
                if (!_roomTypes.TryGetValue(roomName, out var type)) continue;

                if (!_typeColors.ContainsKey(type))
                {
                    _typeColors[type] = usePalette
                        ? _upgradePalette[paletteIndex % _upgradePalette.Length]
                        : Color.LightGreen;
                    paletteIndex++;
                }

                var color = _typeColors[type];
                if (!_upgradedBy.TryGetValue(type, out var potentialTargets)) continue;
                foreach (var target in potentialTargets)
                {
                    if (_maxTierRooms.Contains(target)) continue;
                    if (!_presentTileIds.Contains(target)) continue;
                    if (!_targetColors.ContainsKey(target))
                        _targetColors[target] = color;
                }
            }
        }

        // Draw-only half of the card chips: boxes, text, yellow hover frame
        // and flow curves from the data prepared once per frame.
        private void DrawChipDraws(List<ChipDraw> chips)
        {
            foreach (var chip in chips)
            {
                Graphics.DrawBox(chip.Box, Color.FromArgb(210, 0, 0, 0), 10f);
                Graphics.DrawFrame(chip.Box, chip.FrameColor, chip.FrameThickness);
                foreach (var line in chip.Lines)
                {
                    Graphics.DrawText(line.Text, line.TextPos, line.Color);
                    if (line.YellowFrame)
                    {
                        var lineRect = new RectangleF(line.TextPos.X - 3, line.TextPos.Y - 2, line.Size.X + 6, line.Size.Y + 4);
                        Graphics.DrawFrame(lineRect, Color.Yellow, 2);
                    }
                    if (line.Targets == null) continue;
                    foreach (var endPoint in line.Targets)
                        DrawFlowCurve(line.CurveStart, endPoint, line.Color);
                }
            }
        }

        // Measures every visible card chip once per frame. Curves stay off
        // while an activated card with targets has the placement guide up
        // (less clutter); a selected card with no targets keeps them.
        private List<ChipDraw> PrepareChipDraws(Element panel, Dictionary<string, Color> typeColors, Dictionary<string, List<Vector2>> tilePositions, string hoveredRoomName)
        {
            var chips = new List<ChipDraw>();
            var cardsContainer = GetCardsContainer(panel);
            if (cardsContainer?.Children == null) return chips;
            var showCurves = Settings.ShowUpgradeLines.Value && !(_activatedSlot >= 0 && _activatedTargets.Count > 0);

            for (var slot = 0; slot < cardsContainer.Children.Count; slot++)
            {
                var roomName = GetSlotRoomName(slot);
                if (string.IsNullOrEmpty(roomName)) continue;
                // Card elements are pooled: an element's index is NOT
                // its screen order (verified live: visible Depot sat at
                // index 2/top, Guardhouse at index 4). Anchor the lines
                // to the element's own rect, and skip pooled-out slots.
                // Any read can hit a dead pooled entry, so validate.
                var slotEl = cardsContainer.Children[slot];
                RectangleF cardRect;
                try
                {
                    if (slotEl == null || !slotEl.IsVisible) continue;
                    cardRect = slotEl.GetClientRect();
                }
                catch { continue; }
                if (cardRect.Width <= 0 || cardRect.Height <= 0
                    || float.IsNaN(cardRect.X) || float.IsInfinity(cardRect.X)
                    || cardRect.Width > 2000 || cardRect.Height > 2000) continue;

                var linesToDraw = new List<(string Text, Color Color, string TargetId)>();

                if (_roomNameMapping.TryGetValue(roomName, out var reward))
                {
                    if (!string.IsNullOrEmpty(reward.Text))
                    {
                        linesToDraw.Add((reward.Text, reward.Color, null));
                    }
                }

                _roomTypes.TryGetValue(roomName, out var type);

                if (type != null &&
                    typeColors.TryGetValue(type, out var typeColor) &&
                    _upgradedBy.TryGetValue(type, out var targets))
                {
                    foreach (var target in targets)
                    {
                        if (!_presentTileIds.Contains(target) || _maxTierRooms.Contains(target)) continue;
                        linesToDraw.Add(($"Upgrades: {target}", typeColor, target));
                    }
                }

                // Conversions (dat ConvertedBy/ConvertedTo): this card
                // transforms matching rooms on the board into another
                // type when placed adjacent.
                if (type != null && _conversions.TryGetValue(type, out var conversions))
                {
                    var convColor = typeColors.TryGetValue(type, out var cc) ? cc : Color.LightGray;
                    foreach (var (fromType, toType) in conversions)
                    {
                        if (!_tilesByType.TryGetValue(fromType, out var fromIds)) continue;
                        foreach (var fromId in fromIds)
                            linesToDraw.Add(($"Converts: {fromId} \u2192 {toType}", convColor, fromId));
                    }
                }

                // Every upgrader type present on the board (dat
                // UpgradedBy), not just the first table hit: e.g. a
                // Guardhouse can be upgraded by Commander or Armoury.
                if (_upgradersByRoomName.TryGetValue(roomName, out var upgraderTypes))
                {
                    foreach (var upgraderType in upgraderTypes)
                    {
                        if (!_tilesByType.TryGetValue(upgraderType, out var upgraderIds) || upgraderIds.Count == 0) continue;
                        var upgraderColor = typeColors.TryGetValue(upgraderType, out var c) ? c
                            : _colorByTypeCI.TryGetValue(upgraderType, out var fc) ? fc
                            : Color.Yellow;
                        linesToDraw.Add(($"Upgraded by: {upgraderType}", upgraderColor, upgraderIds[0]));
                    }
                }

                if (linesToDraw.Count == 0) continue;

                var lineSizes = new Vector2[linesToDraw.Count];
                float totalHeight = 0;
                float maxLineW = 0;
                for (var li = 0; li < linesToDraw.Count; li++)
                {
                    lineSizes[li] = Graphics.MeasureText(linesToDraw[li].Text);
                    totalHeight += lineSizes[li].Y + 4;
                    if (lineSizes[li].X > maxLineW) maxLineW = lineSizes[li].X;
                }
                totalHeight -= 4;

                // Conq-style chip: one rounded frame around all lines,
                // chain-colored (2px) when the card affects any tile,
                // dim gray (1px) for a plain reward card.
                var chipX = cardRect.Right + 10;
                var chipW = maxLineW + 20;
                var chipH = totalHeight + 16;
                var chip = new RectangleF(chipX, cardRect.Center.Y - chipH / 2, chipW, chipH);
                var hasTargets = linesToDraw.Any(l => l.TargetId != null);
                Color frameColor;
                if (type != null && typeColors.TryGetValue(type, out var chipFrameColor)) frameColor = chipFrameColor;
                else frameColor = hasTargets ? linesToDraw.First(l => l.TargetId != null).Color : Color.DimGray;

                var chipDraw = new ChipDraw
                {
                    Box = chip,
                    FrameColor = frameColor,
                    FrameThickness = hasTargets ? 2 : 1,
                    Lines = new List<ChipLineDraw>(linesToDraw.Count),
                };
                var lineY = chip.Y + 8;
                for (var li = 0; li < linesToDraw.Count; li++)
                {
                    var line = linesToDraw[li];
                    var textSize = lineSizes[li];
                    var drawPos = new Vector2(chip.X + 10, lineY);
                    var lineDraw = new ChipLineDraw
                    {
                        Text = line.Text,
                        Color = line.Color,
                        TextPos = drawPos,
                        Size = textSize,
                        YellowFrame = !string.IsNullOrEmpty(hoveredRoomName) && line.TargetId == hoveredRoomName,
                        CurveStart = new Vector2(chip.Right, drawPos.Y + textSize.Y / 2),
                    };
                    if (showCurves && line.TargetId != null && tilePositions.TryGetValue(line.TargetId, out var positions))
                        lineDraw.Targets = positions;
                    chipDraw.Lines.Add(lineDraw);
                    lineY += textSize.Y + 4;
                }
                chips.Add(chipDraw);
            }
            return chips;
        }

        // Per-frame card state: the activated (clicked) card drives the
        // placement guide, and the card's game tooltip rect is recorded
        // only while the mouse is on the card itself. The old hover
        // spotlight (dimming every other card and non-target tile on
        // mouse-over) is gone: it turned tiles transparent over the
        // chip zone as well, which read as random fading.
        private void ComputeCardState(Element panel)
        {
            _tooltipRect = null;
            var cardsContainer = GetCardsContainer(panel);
            var cards = cardsContainer?.Children;
            if (cards == null) return;

            // Selected card background (verified live 2026-12-15:
            // Incursion2CardBgRegularSelected.dds, Children[0] visible only
            // on the clicked slot, not on hover). Selection changes only on
            // a click, so scan at 10 Hz instead of every frame: the per-slot
            // Children reads are the expensive part of this function.
            if ((DateTime.UtcNow - _lastCardSelectPoll).TotalMilliseconds >= 100)
            {
                _lastCardSelectPoll = DateTime.UtcNow;
                _activatedSlot = -1;
                _activatedTargets.Clear();
                _activatedStart = null;
                for (var slot = 0; slot < cards.Count; slot++)
                {
                    try
                    {
                        var roomName = GetSlotRoomName(slot);
                        if (string.IsNullOrEmpty(roomName)) continue;
                        var slotEl = cards[slot];
                        if (slotEl == null || !slotEl.IsVisible) continue;
                        var slotKids = slotEl.Children;
                        if (slotKids == null || slotKids.Count == 0 || !slotKids[0].IsVisible) continue;
                        _activatedSlot = slot;
                        var r = slotEl.GetClientRect();
                        _activatedStart = new Vector2(r.Right, r.Center.Y);
                        CollectCardTargets(roomName, _activatedTargets);
                        break;
                    }
                    catch { /* skip slot */ }
                }
            }

            // Tooltip only over the card rect itself. The chip zone to the
            // right shares a pooled tooltip whose IsVisible stays true, so
            // trusting it there hid the chip text even though no game
            // tooltip was showing.
            if (!Settings.AutoHideOnHover.Value) return;
            var mouse = Input.MousePosition;
            for (var slot = 0; slot < cards.Count; slot++)
            {
                try
                {
                    var slotEl = cards[slot];
                    if (slotEl == null || !slotEl.IsVisible) continue;
                    var r = slotEl.GetClientRect();
                    if (mouse.X < r.X || mouse.X > r.Right || mouse.Y < r.Y || mouse.Y > r.Bottom) continue;
                    var tip = slotEl.Tooltip;
                    if (tip != null && tip.IsVisible) _tooltipRect = tip.GetClientRect();
                    break;
                }
                catch { /* skip slot */ }
            }
        }

        // Tiles a card affects when placed: upgraded types present on the
        // board, conversion sources, the room type it is upgraded by, and
        // the existing Path network.
        private void CollectCardTargets(string roomName, HashSet<string> targets)
        {
            if (!_roomTypes.TryGetValue(roomName, out var type)) return;
            if (_upgradedBy.TryGetValue(type, out var upgradedTargets))
                foreach (var t in upgradedTargets)
                    if (_presentTileIds.Contains(t) && !_maxTierRooms.Contains(t)) targets.Add(t);
            if (_conversions.TryGetValue(type, out var conversions))
                foreach (var (fromType, _) in conversions)
                    if (_tilesByType.TryGetValue(fromType, out var fromIds))
                        foreach (var f in fromIds) targets.Add(f);
            if (_upgradersByRoomName.TryGetValue(roomName, out var upgraderTypes))
                foreach (var ut in upgraderTypes)
                    if (_tilesByType.TryGetValue(ut, out var uids) && uids.Count > 0) targets.Add(uids[0]);
            // Path cards place next to the existing path network: mark
            // empty cells around placed Paths.
            if (type == "Path" && _tilesByType.TryGetValue("Path", out var pathIds))
                foreach (var pid in pathIds) targets.Add(pid);
        }

        // Placement guide cells: while a room card is activated (clicked),
        // empty cells adjacent to the tiles it affects get a solid plus in
        // the chain colour and (with upgrade lines on) a flow line from the
        // card to the spot. Measured once per frame from the shared tile
        // rects; hovering a card does not draw the guide.
        private List<Vector2> PreparePlacementCells(RectangleF[] tileRects, out Color color)
        {
            color = Color.LimeGreen;
            var cells = new List<Vector2>();
            if (_activatedSlot < 0 || _activatedTargets.Count == 0 || !_activatedStart.HasValue) return cells;

            var activatedName = GetSlotRoomName(_activatedSlot);
            if (activatedName != null && _roomTypes.TryGetValue(activatedName, out var activatedType) &&
                _typeColors.TryGetValue(activatedType, out var chainColor))
                color = chainColor;

            for (var x = 0; x < TempleGridSize; x++)
            for (var y = 0; y < TempleGridSize; y++)
            {
                if (_cachedTileOverlays.ContainsKey((x, y))) continue;
                var adjacentTarget =
                    (_cachedTileOverlays.TryGetValue((x - 1, y), out var n1) && _activatedTargets.Contains(n1.Id)) ||
                    (_cachedTileOverlays.TryGetValue((x + 1, y), out var n2) && _activatedTargets.Contains(n2.Id)) ||
                    (_cachedTileOverlays.TryGetValue((x, y - 1), out var n3) && _activatedTargets.Contains(n3.Id)) ||
                    (_cachedTileOverlays.TryGetValue((x, y + 1), out var n4) && _activatedTargets.Contains(n4.Id));
                if (!adjacentTarget) continue;
                var idx = x * TempleGridSize + y;
                if (idx < 0 || idx >= tileRects.Length) continue;
                var rect = tileRects[idx];
                if (rect.Width <= 0f || rect.Height <= 0f) continue;
                cells.Add(rect.Center);
            }
            return cells;
        }

        private void UpdateTempleCache(Element panel, Element tilesContainer)
        {
            _cachedTileOverlays.Clear();

            // Authoritative room grid: the live panel object carries
            // TempleRoomData (coordinate -> room type). The typed
            // IngameUi.TempleConsolePanel property still points at a
            // stale object (verified live 2026-12-14: invalid while the
            // real console at top[67] is visible), so re-anchor it off
            // the resolved panel element. Tile element index is
            // column-major (index = x * 9 + y, verified 10/10 rooms);
            // tooltips only supply the tier display name and tier.
            ExileCore2.PoEMemory.Elements.TempleConsolePanel tcp = null;
            try { tcp = panel.GetObject<ExileCore2.PoEMemory.Elements.TempleConsolePanel>(panel.Address); } catch { tcp = null; }
            var rooms = tcp?.TempleRoomData;
            var kids = tilesContainer?.Children;
            if (rooms != null && kids != null)
            {
                foreach (var kv in rooms)
                {
                    // Any single read can hit a pooled-out tile entry
                    // (the slot/child lists are reshuffled with dead
                    // entries on every console open), so a bad tile is
                    // skipped, never allowed to kill the whole grid.
                    try
                    {
                        var x = kv.Key.X;
                        var y = kv.Key.Y;
                        var room = kv.Value;
                        var typeId = room?.RoomType?.Id;
                        if (string.IsNullOrEmpty(typeId) || typeId == "Nothing") continue;

                        var idx = x * TempleGridSize + y;
                        Element tooltip = null;
                        if (idx >= 0 && idx < kids.Count)
                        {
                            try { tooltip = kids[idx]?.Tooltip; } catch { tooltip = null; }
                        }

                        var info = AnalyzeTile(typeId, room, tooltip);
                        if (info != null)
                            _cachedTileOverlays[(x, y)] = info;
                    }
                    catch { /* skip one bad tile */ }
                }
            }

            try { PollCardSlots(GetCardsContainer(panel)); RebuildTempleIndexes(); ComputeUpgradeColors(panel); } catch { /* slots reshuffled; retry next second */ }
            try { ResolveAtziriCell(panel); } catch { _hasAtziriCell = false; }
        }

        // The Atziri cell lives outside the 81-tile grid as the single
        // child of its own container (panel.Children[7], verified
        // live). Identity is confirmed from its tooltip own-name line
        // at every poll; shape (visible, tile-sized) guards against
        // picking up hover panels. Rect is always the fresh read.
        private void ResolveAtziriCell(Element panel)
        {
            _hasAtziriCell = false;
            if (panel?.Children == null) return;
            foreach (var container in panel.Children)
            {
                // One bad pooled container must not lose the cell.
                try
                {
                    if (container?.Children == null || container.Children.Count != 1) continue;
                    var cell = container.Children[0];
                    if (cell == null || !cell.IsVisible) continue;

                    var rect = cell.GetClientRect();
                    if (rect.Width < 80 || rect.Width > 160 || rect.Height < 70 || rect.Height > 130) continue;
                    if (float.IsNaN(rect.X) || float.IsInfinity(rect.X)) continue;

                    var tip = cell.Tooltip;
                    if (tip == null) continue;
                    var ownName = ExtractOwnRoomName(CollectAllText(tip));
                    if (ownName == "Atziri's Chamber")
                    {
                        _atziriCellRect = rect;
                        _hasAtziriCell = true;
                        return;
                    }
                }
                catch { /* skip one bad container */ }
            }
        }

        private TileOverlayInfo AnalyzeTile(string typeId, ExileCore2.PoEMemory.Elements.TempleRoomData room, Element tooltip)
        {
            string fullText = tooltip != null ? CollectAllText(tooltip) : "";
            var destab = fullText.Contains("Destabilises") || fullText.Contains("IncursionDestabilization");
            var tier = 0;
            var tierMatch = _tierRegex.Match(fullText);
            if (tierMatch.Success) int.TryParse(tierMatch.Groups[1].Value, out tier);
            var connections = room != null ? (int)room.Connections : 0;

            // Reward-vault tiles name the contained unique directly.
            if (fullText.Contains("Contains Unique Item:"))
            {
                var uniqueMatch = _uniqueItemRegex.Match(fullText);
                if (uniqueMatch.Success)
                    return new TileOverlayInfo { Id = "Unique", Text = uniqueMatch.Groups[1].Value, Color = Color.Orange, Destabilizes = destab, Tier = tier, Connections = connections };
            }

            var ownName = ExtractOwnRoomName(fullText);

            // Tier display name first ("Guardhouse"), dat name as
            // fallback for locked tiles with no tooltip text
            // ("Atziri's Chamber" -> "Atziri").
            string id = ownName;
            string text = null;
            Color color = Color.LightGray;
            if (id != null && _roomNameMapping.TryGetValue(id, out var own))
            {
                text = own.Text;
                color = own.Color;
            }
            else
            {
                var datName = room?.RoomType?.Name;
                // Terraforming biomes share one dat Name; the display
                // name carries the biome (tooltip own-name usually
                // resolves first, this covers empty tooltips).
                if (datName == "Terraforming Research" && _biomeDisplayNames.TryGetValue(typeId, out var biomeName))
                    datName = biomeName;
                if (!string.IsNullOrEmpty(datName) && _roomNameMapping.TryGetValue(datName, out var dat))
                {
                    id = datName;
                    text = dat.Text;
                    color = dat.Color;
                }
                else
                {
                    id = typeId;
                }
            }

            if (tier <= 0 && id != null && _tierByRoomName.TryGetValue(id, out var knownTier)) tier = knownTier;

            // Generic rooms (Path, Entrance, empty dat names) end up
            // here with empty Text + LightGray: identity kept for
            // upgrade matching, DrawTileOverlay skips drawing them
            // unless targeted.
            return new TileOverlayInfo { Id = id, Text = text ?? "", Color = color, Destabilizes = destab, Tier = tier, Connections = connections };
        }

        private void DrawPreparedTileOverlay(TileDraw draw)
        {
            Graphics.DrawBox(draw.Bg, Color.FromArgb(210, 0, 0, 0), 6f);
            Graphics.DrawText(draw.Info.Text, draw.TextPos, draw.DisplayColor);
            Graphics.DrawFrame(draw.Bg, draw.DisplayColor, draw.Info.IsUpgradeTarget ? 2 : 1);

            // Tier pips under the pill: filled = current tier, hollow = remaining.
            if (draw.MaxTier > 1 && draw.Info.Tier >= 1)
            {
                var pipY = draw.Bg.Bottom + 8;
                var totalW = draw.MaxTier * 10 - 4;
                var pipX = draw.Center.X - totalW / 2f;
                for (var t = 1; t <= draw.MaxTier; t++)
                {
                    var pipCenter = new Vector2(pipX + (t - 1) * 10 + 3, pipY);
                    if (t <= draw.Info.Tier) Graphics.DrawCircleFilled(pipCenter, 3.2f, draw.DisplayColor, 12);
                    else Graphics.DrawCircle(pipCenter, 3.2f, draw.DisplayColor, 1.5f);
                }
            }

            // Destabilise warning pip (replaces the old "(1-Use)" suffix).
            if (draw.Info.Destabilizes)
                DrawWarningPip(new Vector2(draw.Bg.Right, draw.Bg.Top));
        }

        // Diamond outline following the isometric cell shape (the tile
        // rect is only the diamond's axis-aligned bounding box).
        private void DrawDiamondBorder(RectangleF rect, Color color, float thickness, float inflate = 4f)
        {
            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            var top = new Vector2(cx, rect.Y - inflate);
            var right = new Vector2(rect.Right + inflate, cy);
            var bottom = new Vector2(cx, rect.Bottom + inflate);
            var left = new Vector2(rect.X - inflate, cy);
            Graphics.DrawLine(top, right, thickness, color);
            Graphics.DrawLine(right, bottom, thickness, color);
            Graphics.DrawLine(bottom, left, thickness, color);
            Graphics.DrawLine(left, top, thickness, color);
        }

        private void DrawWarningPip(Vector2 corner)
        {
            var top = new Vector2(corner.X, corner.Y - 9);
            var right = new Vector2(corner.X + 9, corner.Y);
            var bottom = new Vector2(corner.X, corner.Y + 9);
            var left = new Vector2(corner.X - 9, corner.Y);
            Graphics.DrawTriangleFilledMultiColor(top, right, bottom, Color.Red, Color.Red, Color.Red);
            Graphics.DrawTriangleFilledMultiColor(top, bottom, left, Color.Red, Color.Red, Color.Red);
            var bangSize = Graphics.MeasureText("!");
            Graphics.DrawText("!", new Vector2(corner.X - bangSize.X / 2, corner.Y - bangSize.Y / 2), Color.White);
        }

        #endregion

        #region Analysis & Helpers
        // Padded background box + text, used by every console/reward
        // label. Returns the background rect (curve endpoints need it).
        private RectangleF DrawLabel(string text, Vector2 pos, Color textColor, Color bgColor, float rounding = 0f)
        {
            var size = Graphics.MeasureText(text);
            var bg = new RectangleF(pos.X - 2, pos.Y - 2, size.X + 4, size.Y + 4);
            Graphics.DrawBox(bg, bgColor, rounding);
            Graphics.DrawText(text, pos, textColor);
            return bg;
        }

        private string CollectAllText(Element element)
        {
            var builder = new StringBuilder();
            CollectAllTextInto(element, builder, 0);
            return builder.ToString();
        }

        private static void CollectAllTextInto(Element element, StringBuilder builder, int depth)
        {
            if (element == null || depth > 20) return;
            if (!string.IsNullOrEmpty(element.Text))
                builder.AppendLine(element.Text);
            if (element.Children != null)
                foreach (var child in element.Children)
                    CollectAllTextInto(child, builder, depth + 1);
        }

        // The tooltip's own room name is its first bare room-name line
        // (followed by "Type Tier N" and interaction lists): tooltips
        // also list many other room/type names, so a substring scan
        // picks whichever name the dictionary hits first and mislabels
        // tiles (e.g. "Chests" on path tiles next to a Sealed Vault).
        private string ExtractOwnRoomName(string fullText)
        {
            if (string.IsNullOrEmpty(fullText)) return null;

            var lines = fullText.Split('\n');
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length > 0 && _roomNameMapping.ContainsKey(line)) return line;
            }
            return null;
        }

        // Cubic flow curve from a card chip to a tile pill: horizontal
        // S-bend out of the chip and into the pill, faint base line,
        // bright dashes marching toward the tile (phase from the same
        // animation clock as the pedestal arrow), arrowhead at the end.
        private void DrawFlowCurve(Vector2 p1, Vector2 p2, Color color)
        {
            var reachX = Math.Clamp((p2.X - p1.X) * 0.45f, -180f, 180f);
            if (Math.Abs(reachX) < 28f) reachX = reachX < 0 ? -28f : 28f;
            var c1 = new Vector2(p1.X + reachX, p1.Y);
            var c2 = new Vector2(p2.X - reachX, p2.Y);

            const int segments = 24;
            _arcPoints.Clear();
            _arcCumLen.Clear();
            var prev = p1;
            var lastPrev = p1;
            for (var sIdx = 0; sIdx <= segments; sIdx++)
            {
                var t = (double)sIdx / segments;
                var u = 1 - t;
                var pt = new Vector2(
                    (float)(u * u * u * p1.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * p2.X),
                    (float)(u * u * u * p1.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * p2.Y));
                _arcPoints.Add(pt);
                _arcCumLen.Add(sIdx == 0 ? 0f : _arcCumLen[_arcCumLen.Count - 1] + Vector2.Distance(prev, pt));
                if (sIdx > 0) lastPrev = prev;
                prev = pt;
            }
            if (_arcPoints.Count < 2) return;
            var totalLen = _arcCumLen[_arcCumLen.Count - 1];
            if (totalLen < 12f) return;

            var baseColor = Color.FromArgb(85, color);
            for (var segmentIdx = 1; segmentIdx < _arcPoints.Count; segmentIdx++)
                DrawLineClipped(_arcPoints[segmentIdx - 1], _arcPoints[segmentIdx], 2f, baseColor);

            var flowColor = Color.FromArgb(225, color);
            var animT = Settings.AnimatePedestals.Value ? AnimNow() : 0f;
            const float dashLen = 16f;
            const float cycle = 30f;
            var phase = (animT * 55f) % cycle;
            var maxEnd = totalLen - 14f;
            for (var d = phase - cycle; d < maxEnd; d += cycle)
            {
                var startD = Math.Max(d, 0f);
                var endD = Math.Min(d + dashLen, maxEnd);
                if (endD <= startD) continue;
                DrawLineClipped(PointAtArcDistance(startD), PointAtArcDistance(endD), 3f, flowColor);
            }

            var tip = _arcPoints[_arcPoints.Count - 1];
            var endDir = tip - lastPrev;
            var endLen = endDir.Length();
            if (endLen >= 0.001f && (!_tooltipRect.HasValue || !_tooltipRect.Value.Contains(tip)))
            {
                endDir /= endLen;
                DrawArrowHead(tip, endDir, 13f, color);
            }
        }

        // Draw a line with the part under the live game tooltip cut
        // out, so the curve disappears behind the tooltip box and comes
        // out at its edge instead of crossing the text.
        private void DrawLineClipped(Vector2 a, Vector2 b, float thickness, Color color)
        {
            if (!_tooltipRect.HasValue)
            {
                Graphics.DrawLine(a, b, thickness, color);
                return;
            }
            if (!ClipSegmentInside(_tooltipRect.Value, a, b, out var t0, out var t1))
            {
                Graphics.DrawLine(a, b, thickness, color);
                return;
            }
            if (t0 > 0f)
                Graphics.DrawLine(a, Vector2.Lerp(a, b, t0), thickness, color);
            if (t1 < 1f)
                Graphics.DrawLine(Vector2.Lerp(a, b, t1), b, thickness, color);
        }

        // Liang-Barsky: the parameter range [t0, t1] of segment a->b
        // lying inside rect. False when the segment misses the rect.
        private static bool ClipSegmentInside(RectangleF rect, Vector2 a, Vector2 b, out float t0, out float t1)
        {
            t0 = 0f;
            t1 = 1f;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            return ClipEdge(-dx, a.X - rect.X, ref t0, ref t1)
                && ClipEdge(dx, rect.Right - a.X, ref t0, ref t1)
                && ClipEdge(-dy, a.Y - rect.Y, ref t0, ref t1)
                && ClipEdge(dy, rect.Bottom - a.Y, ref t0, ref t1)
                && t0 <= t1;
        }

        private static bool ClipEdge(float p, float q, ref float t0, ref float t1)
        {
            if (Math.Abs(p) < 1e-6f) return q >= 0f;
            var r = q / p;
            if (p < 0f)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }

        #endregion
    }
}
