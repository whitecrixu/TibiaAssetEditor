using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    public partial class MonsterEditor : Window
    {
        private ObservableCollection<LuaMonsterData> _filtered = new();
        private LuaMonsterData? _current;
        private bool _suspend;

        // Outfit (lookType) → Appearance and Object (lookTypeEx) → Appearance
        // lookups rebuilt from MainWindow.appearances, so we can resolve a
        // monster's sprite without scanning the protobuf every time.
        private Dictionary<uint, Appearance> _outfitById = new();
        private Dictionary<uint, Appearance> _itemById = new();

        // Revscript field key (RevscriptPatcher.PatchableKeys) → the control that edits it.
        private readonly Dictionary<string, Control> _fieldControls;

        public MonsterEditor()
        {
            InitializeComponent();
            _fieldControls = new Dictionary<string, Control>
            {
                ["name"] = NameBox, ["nameDescription"] = DescriptionBox,
                ["experience"] = ExperienceBox, ["maxHealth"] = MaxHealthBox, ["health"] = HealthBox,
                ["race"] = RaceBox, ["manaCost"] = ManaCostBox, ["baseSpeed"] = SpeedBox, ["corpseId"] = CorpseBox,
                ["isAttackable"] = AttackableCb, ["isConvinceable"] = ConvinceableCb, ["isSummonable"] = SummonableCb,
                ["isIllusionable"] = IllusionableCb, ["isHostile"] = HostileCb, ["isHealthHidden"] = HealthHiddenCb,
                ["isPushable"] = PushableCb, ["canPushItems"] = CanPushItemsCb, ["canPushCreatures"] = CanPushCreaturesCb,
                ["targetDistance"] = TargetDistanceBox, ["runHealth"] = RunHealthBox, ["staticAttackChance"] = StaticAttackBox,
                ["canWalkOnEnergy"] = CanWalkOnEnergyCb, ["canWalkOnFire"] = CanWalkOnFireCb, ["canWalkOnPoison"] = CanWalkOnPoisonCb,
                ["lookType"] = LookTypeBox, ["lookTypeEx"] = LookTypeExBox, ["lookHead"] = LookHeadBox,
                ["lookBody"] = LookBodyBox, ["lookLegs"] = LookLegsBox, ["lookFeet"] = LookFeetBox,
                ["lookAddons"] = LookAddonsBox, ["lookMount"] = LookMountBox,
            };
            PathText.Text = MonsterRegistry.LoadedFolder ?? "";
            BuildAppearanceLookups();
            if (MonsterRegistry.IsLoaded) RefreshList();
        }

        private void BuildAppearanceLookups()
        {
            _outfitById.Clear();
            _itemById.Clear();
            if (MainWindow.appearances == null) return;
            foreach (var a in MainWindow.appearances.Outfit) _outfitById[a.Id] = a;
            foreach (var a in MainWindow.appearances.Object) _itemById[a.Id] = a;
        }

        // ── Thumbnails ────────────────────────────────────────────────────
        private void MonsterList_ContainerPrepared(object? sender, ContainerPreparedEventArgs e)
        {
            if (e.Container.DataContext is LuaMonsterData m) LoadImageFor(m);
        }

        private void MonsterList_ContainerClearing(object? sender, ContainerClearingEventArgs e)
        {
            if (e.Container.DataContext is LuaMonsterData m) m.Image = null;
        }

        private void LoadImageFor(LuaMonsterData m)
        {
            if (m.Image != null) return;
            try
            {
                // Creature outfit first (whole figure in its colours); fall back to lookTypeEx
                // (item-based monsters like decoration "mimic" style mobs) if lookType is 0.
                if (m.LookType > 0 && _outfitById.TryGetValue(m.LookType, out var outfit))
                    m.Image = OutfitPreview.Outfit(outfit, (int)m.LookHead, (int)m.LookBody, (int)m.LookLegs, (int)m.LookFeet);
                else if (m.LookTypeEx > 0 && _itemById.TryGetValue(m.LookTypeEx, out var item))
                    m.Image = OutfitPreview.Item(item);
            }
            catch { /* best-effort */ }
        }

        /// <summary>The monster's picture as PNG (the same one the list shows), or null without one in the loaded client.</summary>
        private byte[]? PicturePng(LuaMonsterData m)
        {
            if (m.LookType > 0 && _outfitById.TryGetValue(m.LookType, out var outfit))
                return OutfitPreview.OutfitPng(outfit, (int)m.LookHead, (int)m.LookBody, (int)m.LookLegs, (int)m.LookFeet);
            if (m.LookTypeEx > 0 && _itemById.TryGetValue(m.LookTypeEx, out var item))
                return OutfitPreview.ItemPng(item);
            return null;
        }

        internal static string PictureFileName(string name, HashSet<string> used)
        {
            var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
            string clean = new string((name ?? "").Trim().Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
            if (clean.Length == 0) clean = "monster";
            string file = clean;
            for (int n = 2; !used.Add(file.ToLowerInvariant()); n++)
                file = $"{clean} ({n})";
            return file + ".png";
        }

        /// <summary>Every position of the monster (see <see cref="OutfitPreview.AllPositions"/>), empty without a look in the client.</summary>
        private Dictionary<string, byte[]> AllPositions(LuaMonsterData m)
        {
            if (m.LookType > 0 && _outfitById.TryGetValue(m.LookType, out var outfit))
                return OutfitPreview.AllPositions(outfit, true, (int)m.LookHead, (int)m.LookBody, (int)m.LookLegs, (int)m.LookFeet);
            if (m.LookTypeEx > 0 && _itemById.TryGetValue(m.LookTypeEx, out var item))
                return OutfitPreview.AllPositions(item, false, 0, 0, 0, 0);
            return new();
        }

        // Saves the pictures of the monsters in the list (search filter applies): one <name>.png each, or with
        // "all positions" a <name>/ folder with every direction and frame, GIF animations and a sheet
        private async void ExportPictures_Click(object? sender, RoutedEventArgs e)
        {
            bool all = (sender as MenuItem)?.Tag as string == "all";
            var monsters = _filtered.ToList();
            if (monsters.Count == 0) { StatusText.Text = "No monsters to export: load a monster folder first."; return; }
            if (MainWindow.appearances == null || (_outfitById.Count == 0 && _itemById.Count == 0))
            {
                StatusText.Text = "Load the client (dat/spr) in the main window first; the pictures come from it.";
                return;
            }
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder for the monster pictures" });
            if (folders.Count == 0) return;
            string dir = folders[0].Path.LocalPath;
            try
            {
                var used = new HashSet<string>();
                var missing = new List<string>();
                int saved = 0;
                int files = 0;
                foreach (var m in monsters)
                {
                    if (all)
                    {
                        StatusText.Text = $"Exporting {m.Name} ({saved + missing.Count + 1}/{monsters.Count})…";
                        var positions = await System.Threading.Tasks.Task.Run(() => AllPositions(m));
                        if (positions.Count == 0) { missing.Add(m.Name); continue; }
                        string folder = Path.Combine(dir, Path.GetFileNameWithoutExtension(PictureFileName(m.Name, used)));
                        Directory.CreateDirectory(folder);
                        foreach (var (file, bytes) in positions)
                            await File.WriteAllBytesAsync(Path.Combine(folder, file), bytes);
                        files += positions.Count;
                        saved++;
                        continue;
                    }
                    byte[]? png = PicturePng(m);
                    if (png == null) { missing.Add(m.Name); continue; }
                    await File.WriteAllBytesAsync(Path.Combine(dir, PictureFileName(m.Name, used)), png);
                    saved++;
                }
                StatusText.Text = (all ? $"Saved all positions of {saved} monsters ({files} files)" : $"Saved {saved} pictures") + $" to {dir}" + (missing.Count > 0
                    ? $"; {missing.Count} without a picture in this client: {string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? "…" : "")}"
                    : "");
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Export failed: {ex.Message}";
            }
        }

        private void RefreshList()
        {
            string? filter = SearchBox.Text?.Trim();
            IEnumerable<LuaMonsterData> q = MonsterRegistry.Monsters.OrderBy(m => m.Name);
            if (!string.IsNullOrEmpty(filter))
            {
                q = q.Where(m =>
                    m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    m.RaceId.ToString().Contains(filter) ||
                    (m.BestiaryClass ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase));
            }
            _filtered = new ObservableCollection<LuaMonsterData>(q);
            MonsterList.ItemsSource = _filtered;
        }

        private async void LoadFolder_Click(object? sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Pick the monster/ folder",
            });
            if (folders.Count == 0) return;
            string path = folders[0].Path.LocalPath;
            LoadFolder(path);
        }

        public void LoadFolder(string path)
        {
            int count = MonsterRegistry.LoadFolder(path);
            PathText.Text = path;
            StatusText.Text = $"Loaded {count} monsters from {path}";
            MainWindow.AddRecentMonsterFolder(path);
            RefreshList();
        }

        private void SaveCurrent_Click(object? sender, RoutedEventArgs e)
        {
            if (_current == null) { ErrorManager.ShowInfo("No monster selected."); return; }
            if (_current.ReadOnly)
            {
                ErrorManager.ShowWarning($"{_current.Name} can't be saved: {_current.ReadOnlyReason}. Edit the .lua file directly.");
                return;
            }
            if (_current.Revscript != null && !string.IsNullOrEmpty(_current.SourcePath))
            {
                // Patch only the changed calls / loot blocks; the rest of the file stays byte-identical.
                if (!RevscriptPatcher.HasPendingChanges(_current))
                {
                    StatusText.Text = $"{_current.Name}: no changes to save";
                    return;
                }
                if (RevscriptPatcher.Save(_current, _current.SourcePath, out _, out string? error))
                {
                    StatusText.Text = $"Patched {_current.Name} → {_current.SourcePath} (original kept as {Path.GetFileName(_current.SourcePath)}-bak)  |  reload the server scripts to apply";
                    PopulateDetail(_current);
                }
                else ErrorManager.ShowError($"Save failed: {error}");
                return;
            }
            if (string.IsNullOrEmpty(_current.SourcePath))
            {
                // Newly-added monster — drop it into the loaded folder under a
                // filename derived from the name.
                if (string.IsNullOrEmpty(MonsterRegistry.LoadedFolder))
                {
                    ErrorManager.ShowError("Load a monster folder first (so we know where to save).");
                    return;
                }
                string fileName = _current.Name.ToLower().Replace(' ', '_') + ".lua";
                _current.SourcePath = Path.Combine(MonsterRegistry.LoadedFolder, fileName);
            }

            if (LuaMonsterGenerator.SaveToFile(_current))
                StatusText.Text = $"Saved {_current.Name} → {_current.SourcePath}  |  reload the server scripts to apply";
            else ErrorManager.ShowError("Save failed.");
        }

        private void SaveAll_Click(object? sender, RoutedEventArgs e)
        {
            int ok = 0, fail = 0, readOnly = 0, unchanged = 0;
            foreach (var m in MonsterRegistry.Monsters)
            {
                if (string.IsNullOrEmpty(m.SourcePath))
                {
                    // Skip new unsaved monsters — user should Save Current first.
                    continue;
                }
                if (m.ReadOnly) { readOnly++; continue; }
                // Revscript files are only touched when something in them changed.
                if (m.Revscript != null && !RevscriptPatcher.HasPendingChanges(m)) { unchanged++; continue; }
                if (LuaMonsterGenerator.SaveToFile(m)) ok++; else fail++;
            }
            StatusText.Text = (fail == 0 ? $"Saved {ok} monsters" : $"Saved {ok}, failed {fail} (see log)")
                + (unchanged > 0 ? $", {unchanged} revscript monsters unchanged" : "")
                + (readOnly > 0 ? $", skipped {readOnly} read-only monsters" : "");
            if (_current != null) PopulateDetail(_current);
        }

        private void AddNew_Click(object? sender, RoutedEventArgs e)
        {
            uint raceId = MonsterRegistry.NextFreeRaceId();
            var m = new LuaMonsterData
            {
                Name = $"New Monster {raceId}",
                RaceId = raceId,
                Description = $"a new monster {raceId}",
                LookType = 1,
            };
            // Default to Bestiary (typical monsters). Boss toggle flips this.
            LuaMonsterParser.AutoFillBestiary(m);
            MonsterRegistry.Monsters.Add(m);
            RefreshList();
            MonsterList.SelectedItem = _filtered.FirstOrDefault(x => x.RaceId == raceId);
            StatusText.Text = $"Added {m.Name}";
        }

        private void Duplicate_Click(object? sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            uint raceId = MonsterRegistry.NextFreeRaceId();
            var copy = new LuaMonsterData
            {
                Name = _current.Name + " Copy",
                Description = _current.Description,
                RaceId = raceId,
                Health = _current.Health, MaxHealth = _current.MaxHealth,
                Experience = _current.Experience, Speed = _current.Speed,
                Corpse = _current.Corpse, Race = _current.Race, ManaCost = _current.ManaCost,
                LookType = _current.LookType, LookTypeEx = _current.LookTypeEx,
                LookHead = _current.LookHead, LookBody = _current.LookBody,
                LookLegs = _current.LookLegs, LookFeet = _current.LookFeet,
                LookAddons = _current.LookAddons, LookMount = _current.LookMount,
                Summonable = _current.Summonable, Attackable = _current.Attackable,
                Hostile = _current.Hostile, Convinceable = _current.Convinceable,
                Pushable = _current.Pushable, RewardBoss = _current.RewardBoss,
                Illusionable = _current.Illusionable, CanPushItems = _current.CanPushItems,
                CanPushCreatures = _current.CanPushCreatures,
                StaticAttackChance = _current.StaticAttackChance,
                TargetDistance = _current.TargetDistance, RunHealth = _current.RunHealth,
                HealthHidden = _current.HealthHidden,
                CanWalkOnEnergy = _current.CanWalkOnEnergy,
                CanWalkOnFire = _current.CanWalkOnFire,
                CanWalkOnPoison = _current.CanWalkOnPoison,
                HasBestiary = _current.HasBestiary,
                BestiaryClass = _current.BestiaryClass, BestiaryRace = _current.BestiaryRace,
                BestiaryToKill = _current.BestiaryToKill,
                BestiaryFirstUnlock = _current.BestiaryFirstUnlock,
                BestiarySecondUnlock = _current.BestiarySecondUnlock,
                BestiaryCharmsPoints = _current.BestiaryCharmsPoints,
                BestiaryStars = _current.BestiaryStars,
                BestiaryOccurrence = _current.BestiaryOccurrence,
                BestiaryLocations = _current.BestiaryLocations,
                HasBosstiary = _current.HasBosstiary,
                BosstiaryRaceId = _current.BosstiaryRaceId,
                BosstiaryRace = _current.BosstiaryRace,
                RawLoot = _current.RawLoot, RawAttacks = _current.RawAttacks,
                RawDefenses = _current.RawDefenses, RawElements = _current.RawElements,
                RawImmunities = _current.RawImmunities, RawVoices = _current.RawVoices,
                RawEvents = _current.RawEvents, RawChangeTarget = _current.RawChangeTarget,
                RawStrategiesTarget = _current.RawStrategiesTarget,
                RawSummon = _current.RawSummon, RawLight = _current.RawLight,
            };
            MonsterRegistry.Monsters.Add(copy);
            RefreshList();
            MonsterList.SelectedItem = _filtered.FirstOrDefault(x => x.RaceId == raceId);
            StatusText.Text = $"Duplicated as {copy.Name}";
        }

        private void Delete_Click(object? sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            MonsterRegistry.Monsters.Remove(_current);
            StatusText.Text = $"Deleted {_current.Name} (file on disk NOT removed)";
            _current = null;
            RefreshList();
            ClearDetail();
        }

        private void AutoFill_Click(object? sender, RoutedEventArgs e)
        {
            if (_current == null) return;
            if (_current.RewardBoss)
            {
                LuaMonsterParser.AutoFillBosstiary(_current, MonsterRegistry.NextFreeBossRaceId());
                StatusText.Text = "Bosstiary auto-filled.";
            }
            else
            {
                LuaMonsterParser.AutoFillBestiary(_current);
                StatusText.Text = "Bestiary auto-filled.";
            }
            PopulateDetail(_current);
        }

        private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e) => RefreshList();

        private void MonsterList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            _current = MonsterList.SelectedItem as LuaMonsterData;
            if (_current == null) { ClearDetail(); return; }
            PopulateDetail(_current);
        }

        private void ClearDetail()
        {
            _suspend = true;
            HeaderText.Text = "No selection";
            HeaderHint.Text = "Pick a monster, or ➕ create a new one.";
            HeaderImage.Source = null;
            NameBox.Text = ""; DescriptionBox.Text = "";
            RaceIdBox.Value = 0; HealthBox.Value = 0; MaxHealthBox.Value = 0;
            ExperienceBox.Value = 0; SpeedBox.Value = 0; CorpseBox.Value = 0;
            ManaCostBox.Value = 0; RaceBox.SelectedIndex = 0;
            LookTypeBox.Value = 0; LookTypeExBox.Value = 0;
            LookHeadBox.Value = 0; LookBodyBox.Value = 0;
            LookLegsBox.Value = 0; LookFeetBox.Value = 0;
            LookAddonsBox.Value = 0; LookMountBox.Value = 0;
            SummonableCb.IsChecked = false; AttackableCb.IsChecked = true;
            HostileCb.IsChecked = true; ConvinceableCb.IsChecked = false;
            PushableCb.IsChecked = false; RewardBossCb.IsChecked = false;
            IllusionableCb.IsChecked = false; CanPushItemsCb.IsChecked = false;
            CanPushCreaturesCb.IsChecked = false; HealthHiddenCb.IsChecked = false;
            CanWalkOnEnergyCb.IsChecked = false; CanWalkOnFireCb.IsChecked = false;
            CanWalkOnPoisonCb.IsChecked = false;
            StaticAttackBox.Value = 90; TargetDistanceBox.Value = 1; RunHealthBox.Value = 0;
            HasBestiaryCb.IsChecked = false;
            BestiaryClassBox.Text = ""; BestiaryRaceBox.Text = "";
            BestiaryToKillBox.Value = 0; BestiaryStarsBox.Value = 0;
            BestiaryFirstBox.Value = 0; BestiarySecondBox.Value = 0;
            BestiaryCharmsBox.Value = 0; BestiaryOccurrenceBox.Value = 0;
            BestiaryLocationsBox.Text = "";
            HasBosstiaryCb.IsChecked = false; BossRaceIdBox.Value = 0;
            BossRarityBox.SelectedIndex = 0;
            RawLootBox.Text = ""; RawAttacksBox.Text = ""; RawDefensesBox.Text = "";
            RawElementsBox.Text = ""; RawImmunitiesBox.Text = ""; RawVoicesBox.Text = "";
            RawLightBox.Text = ""; RawEventsBox.Text = "";
            RawChangeTargetBox.Text = ""; RawStrategiesBox.Text = ""; RawSummonBox.Text = "";
            PreviewBox.Text = "";
            LootList.ItemsSource = null;
            UpdateEditability(null);
            _suspend = false;
        }

        // Revscript monsters are saved by patching individual calls, so only the fields the
        // patcher knows (and that parsed unambiguously) stay editable; everything else is
        // disabled with the reason as tooltip. Canary-table and new monsters edit everything.
        private void UpdateEditability(LuaMonsterData? d)
        {
            bool revscript = d != null && d.IsRevscript;
            var src = d?.Revscript;
            foreach (var (key, control) in _fieldControls)
            {
                string? reason = null;
                if (d != null && d.ReadOnly) reason = $"Read-only: {d.ReadOnlyReason}";
                else if (src != null && src.IsLocked(key)) reason = $"Not editable: {src.LockReason(key)}";
                control.IsEnabled = reason == null;
                ToolTip.SetTip(control, reason);
            }
            RaceIdBox.IsEnabled = !revscript;
            RewardBossCb.IsEnabled = !revscript;
            ToolTip.SetTip(RaceIdBox, revscript ? "TFS revscript monsters have no race id" : null);
            BestiaryTab.IsEnabled = !revscript;
            BosstiaryTab.IsEnabled = !revscript;
            RawTab.IsEnabled = !revscript;

            LootTab.IsEnabled = revscript;
            bool lootEditable = src != null && !d!.ReadOnly && !src.LootLocked;
            LootList.IsEnabled = lootEditable;
            LootAddButton.IsEnabled = lootEditable;
            LootHint.Text = d == null || !revscript ? ""
                : d.ReadOnly ? $"Read-only: {d.ReadOnlyReason}"
                : src!.LootLocked ? $"Loot is not editable: {src.LootLockReason}"
                : "Chance is out of 100000. Only changed entries are rewritten; a changed id drops the old '-- item name' comment unless you edit it.";
            if (DetailTabs.SelectedItem is TabItem { IsEnabled: false }) DetailTabs.SelectedIndex = 0;

            FormatText.Text = d == null ? ""
                : d.ReadOnly ? $"TFS revscript - read-only ({d.ReadOnlyReason})"
                : revscript ? "TFS revscript - saving patches only the changed lines"
                : "Canary table format";
            GeneratedBadge.IsVisible = d != null && d.IsGenerated;
            ToolTip.SetTip(GeneratedBadge, d?.GeneratedNote == null ? null
                : d.GeneratedNote + "\n\nIf this file is regenerated by its tool, changes made here are lost - change the tool's source data too.");
            PreviewHint.Text = revscript
                ? "The file with your changes patched in (unchanged lines are kept byte-for-byte)."
                : "Read-only view of what will be written to disk.";
        }

        private void LootAdd_Click(object? sender, RoutedEventArgs e)
        {
            if (_current?.Revscript == null || _current.ReadOnly || _current.Revscript.LootLocked) return;
            var entry = new MonsterLootEntry { IsNew = true, Id = 0, Chance = 1000, MaxCount = 1 };
            _current.Loot.Add(entry);
            LootList.SelectedItem = entry;
            LootList.ScrollIntoView(entry);
        }

        private void LootDelete_Click(object? sender, RoutedEventArgs e)
        {
            if (_current == null || (sender as Control)?.DataContext is not MonsterLootEntry entry) return;
            _current.Loot.Remove(entry);
            UpdatePreview();
        }

        private void PopulateDetail(LuaMonsterData d)
        {
            _suspend = true;
            HeaderText.Text = d.Display;
            HeaderHint.Text = string.IsNullOrEmpty(d.SourcePath) ? "(new, not saved yet)" : d.SourcePath;
            LoadImageFor(d);
            HeaderImage.Source = d.Image;

            NameBox.Text = d.Name;
            DescriptionBox.Text = d.Description ?? "";
            RaceIdBox.Value = d.RaceId;
            HealthBox.Value = d.Health; MaxHealthBox.Value = d.MaxHealth;
            ExperienceBox.Value = d.Experience; SpeedBox.Value = d.Speed;
            CorpseBox.Value = d.Corpse; ManaCostBox.Value = d.ManaCost;
            RaceBox.SelectedIndex = RaceOptionIndex(d.Race);

            LookTypeBox.Value = d.LookType; LookTypeExBox.Value = d.LookTypeEx;
            LookHeadBox.Value = d.LookHead; LookBodyBox.Value = d.LookBody;
            LookLegsBox.Value = d.LookLegs; LookFeetBox.Value = d.LookFeet;
            LookAddonsBox.Value = d.LookAddons; LookMountBox.Value = d.LookMount;

            SummonableCb.IsChecked = d.Summonable;
            AttackableCb.IsChecked = d.Attackable;
            HostileCb.IsChecked = d.Hostile;
            ConvinceableCb.IsChecked = d.Convinceable;
            PushableCb.IsChecked = d.Pushable;
            RewardBossCb.IsChecked = d.RewardBoss;
            IllusionableCb.IsChecked = d.Illusionable;
            CanPushItemsCb.IsChecked = d.CanPushItems;
            CanPushCreaturesCb.IsChecked = d.CanPushCreatures;
            HealthHiddenCb.IsChecked = d.HealthHidden;
            CanWalkOnEnergyCb.IsChecked = d.CanWalkOnEnergy;
            CanWalkOnFireCb.IsChecked = d.CanWalkOnFire;
            CanWalkOnPoisonCb.IsChecked = d.CanWalkOnPoison;
            StaticAttackBox.Value = d.StaticAttackChance;
            TargetDistanceBox.Value = d.TargetDistance;
            RunHealthBox.Value = d.RunHealth;

            HasBestiaryCb.IsChecked = d.HasBestiary;
            BestiaryClassBox.Text = d.BestiaryClass ?? "";
            BestiaryRaceBox.Text = d.BestiaryRace ?? "";
            BestiaryToKillBox.Value = d.BestiaryToKill;
            BestiaryStarsBox.Value = d.BestiaryStars;
            BestiaryFirstBox.Value = d.BestiaryFirstUnlock;
            BestiarySecondBox.Value = d.BestiarySecondUnlock;
            BestiaryCharmsBox.Value = d.BestiaryCharmsPoints;
            BestiaryOccurrenceBox.Value = d.BestiaryOccurrence;
            BestiaryLocationsBox.Text = d.BestiaryLocations ?? "";

            HasBosstiaryCb.IsChecked = d.HasBosstiary;
            BossRaceIdBox.Value = d.BosstiaryRaceId;
            BossRarityBox.SelectedIndex = d.BosstiaryRace switch
            {
                "RARITY_ARCHFOE" => 1,
                "RARITY_NEMESIS" => 2,
                _ => 0,
            };

            RawLootBox.Text = d.RawLoot ?? "";
            RawAttacksBox.Text = d.RawAttacks ?? "";
            RawDefensesBox.Text = d.RawDefenses ?? "";
            RawElementsBox.Text = d.RawElements ?? "";
            RawImmunitiesBox.Text = d.RawImmunities ?? "";
            RawVoicesBox.Text = d.RawVoices ?? "";
            RawLightBox.Text = d.RawLight ?? "";
            RawEventsBox.Text = d.RawEvents ?? "";
            RawChangeTargetBox.Text = d.RawChangeTarget ?? "";
            RawStrategiesBox.Text = d.RawStrategiesTarget ?? "";
            RawSummonBox.Text = d.RawSummon ?? "";

            LootList.ItemsSource = d.Loot;
            UpdateEditability(d);

            _suspend = false;
            UpdatePreview();
        }

        // Avalonia XAML requires the handler signature to match the event's
        // delegate type exactly, so route every change into one ApplyFields
        // body via typed wrappers.
        private void Field_Text(object? sender, TextChangedEventArgs e) => ApplyFields();
        private void Field_Num(object? sender, NumericUpDownValueChangedEventArgs e) => ApplyFields();
        private void Field_Bool(object? sender, RoutedEventArgs e) => ApplyFields();
        private void Field_Sel(object? sender, SelectionChangedEventArgs e) => ApplyFields();

        private void ApplyFields()
        {
            if (_suspend || _current == null) return;
            _current.Name = NameBox.Text ?? "";
            _current.Description = DescriptionBox.Text;
            _current.RaceId = (uint)(RaceIdBox.Value ?? 0);
            _current.Health = (uint)(HealthBox.Value ?? 0);
            _current.MaxHealth = (uint)(MaxHealthBox.Value ?? 0);
            _current.Experience = (uint)(ExperienceBox.Value ?? 0);
            _current.Speed = (uint)(SpeedBox.Value ?? 0);
            _current.Corpse = (uint)(CorpseBox.Value ?? 0);
            _current.ManaCost = (uint)(ManaCostBox.Value ?? 0);
            // Only take the combo's value when the user picked another entry, so a race the
            // combo doesn't list isn't silently replaced by "blood".
            if (RaceBox.SelectedItem is ComboBoxItem cbi && RaceBox.SelectedIndex != RaceOptionIndex(_current.Race))
                _current.Race = cbi.Content?.ToString() ?? "blood";

            uint prevLookType = _current.LookType, prevLookEx = _current.LookTypeEx;
            _current.LookType = (uint)(LookTypeBox.Value ?? 0);
            _current.LookTypeEx = (uint)(LookTypeExBox.Value ?? 0);
            // If the outfit ID changed, drop the cached image so the next
            // PopulateDetail / list-render picks up the new sprite.
            if (prevLookType != _current.LookType || prevLookEx != _current.LookTypeEx)
            {
                _current.Image = null;
                LoadImageFor(_current);
                HeaderImage.Source = _current.Image;
            }
            _current.LookHead = (uint)(LookHeadBox.Value ?? 0);
            _current.LookBody = (uint)(LookBodyBox.Value ?? 0);
            _current.LookLegs = (uint)(LookLegsBox.Value ?? 0);
            _current.LookFeet = (uint)(LookFeetBox.Value ?? 0);
            _current.LookAddons = (uint)(LookAddonsBox.Value ?? 0);
            _current.LookMount = (uint)(LookMountBox.Value ?? 0);

            _current.Summonable = SummonableCb.IsChecked == true;
            _current.Attackable = AttackableCb.IsChecked == true;
            _current.Hostile = HostileCb.IsChecked == true;
            _current.Convinceable = ConvinceableCb.IsChecked == true;
            _current.Pushable = PushableCb.IsChecked == true;
            _current.RewardBoss = RewardBossCb.IsChecked == true;
            _current.Illusionable = IllusionableCb.IsChecked == true;
            _current.CanPushItems = CanPushItemsCb.IsChecked == true;
            _current.CanPushCreatures = CanPushCreaturesCb.IsChecked == true;
            _current.HealthHidden = HealthHiddenCb.IsChecked == true;
            _current.CanWalkOnEnergy = CanWalkOnEnergyCb.IsChecked == true;
            _current.CanWalkOnFire = CanWalkOnFireCb.IsChecked == true;
            _current.CanWalkOnPoison = CanWalkOnPoisonCb.IsChecked == true;
            _current.StaticAttackChance = (uint)(StaticAttackBox.Value ?? 0);
            _current.TargetDistance = (uint)(TargetDistanceBox.Value ?? 0);
            _current.RunHealth = (uint)(RunHealthBox.Value ?? 0);

            _current.HasBestiary = HasBestiaryCb.IsChecked == true;
            _current.BestiaryClass = BestiaryClassBox.Text;
            _current.BestiaryRace = BestiaryRaceBox.Text;
            _current.BestiaryToKill = (uint)(BestiaryToKillBox.Value ?? 0);
            _current.BestiaryStars = (uint)(BestiaryStarsBox.Value ?? 0);
            _current.BestiaryFirstUnlock = (uint)(BestiaryFirstBox.Value ?? 0);
            _current.BestiarySecondUnlock = (uint)(BestiarySecondBox.Value ?? 0);
            _current.BestiaryCharmsPoints = (uint)(BestiaryCharmsBox.Value ?? 0);
            _current.BestiaryOccurrence = (uint)(BestiaryOccurrenceBox.Value ?? 0);
            _current.BestiaryLocations = BestiaryLocationsBox.Text;

            _current.HasBosstiary = HasBosstiaryCb.IsChecked == true;
            _current.BosstiaryRaceId = (uint)(BossRaceIdBox.Value ?? 0);
            if (BossRarityBox.SelectedItem is ComboBoxItem brCbi)
                _current.BosstiaryRace = brCbi.Content?.ToString();

            _current.RawLoot = NullIfEmpty(RawLootBox.Text);
            _current.RawAttacks = NullIfEmpty(RawAttacksBox.Text);
            _current.RawDefenses = NullIfEmpty(RawDefensesBox.Text);
            _current.RawElements = NullIfEmpty(RawElementsBox.Text);
            _current.RawImmunities = NullIfEmpty(RawImmunitiesBox.Text);
            _current.RawVoices = NullIfEmpty(RawVoicesBox.Text);
            _current.RawLight = NullIfEmpty(RawLightBox.Text);
            _current.RawEvents = NullIfEmpty(RawEventsBox.Text);
            _current.RawChangeTarget = NullIfEmpty(RawChangeTargetBox.Text);
            _current.RawStrategiesTarget = NullIfEmpty(RawStrategiesBox.Text);
            _current.RawSummon = NullIfEmpty(RawSummonBox.Text);

            HeaderText.Text = _current.Display;
        }

        private void RefreshPreview_Click(object? sender, RoutedEventArgs e) => UpdatePreview();

        private void UpdatePreview()
        {
            if (_current == null) { PreviewBox.Text = ""; return; }
            try
            {
                PreviewBox.Text = _current.Revscript != null ? RevscriptPatcher.PreviewText(_current)
                    : _current.ReadOnly ? $"-- read-only: {_current.ReadOnlyReason}"
                    : LuaMonsterGenerator.GenerateFullLua(_current);
            }
            catch (Exception ex) { PreviewBox.Text = $"-- preview failed: {ex.Message}"; }
        }

        private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

        private static int RaceOptionIndex(string? race) => race switch
        {
            "venom"   => 1,
            "undead"  => 2,
            "fire"    => 3,
            "energy"  => 4,
            "ink"     => 5,
            _         => 0,
        };
    }
}
