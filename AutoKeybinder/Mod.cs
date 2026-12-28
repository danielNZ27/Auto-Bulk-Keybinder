using System;
using System.Collections.Generic;
using System.Linq;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Colossal.Serialization.Entities;
using Game;
using Game.Input;
using Game.Modding;
using Game.SceneFlow;

namespace AutoKeybinder
{
    public sealed class Mod : IMod
    {
        internal static readonly ILog Log = LogManager.GetLogger("AutoKeybinder").SetShowsErrorsInUI(false);
        private Preferences options;
        private English locale;
        private MenuConflicts notifications;
        private bool startupDone;

        public void OnLoad(UpdateSystem updateSystem)
        {
            startupDone = false;
            options = new Preferences(this);
            AssetDatabase.global.LoadSettings(nameof(AutoKeybinder), options, new Preferences(this));
            notifications = new MenuConflicts(options);
            GameManager.instance.onGamePreload += Preload;
            GameManager.instance.onGameLoadingComplete += Loaded;
            if (Scan() && GameManager.instance.gameMode == GameMode.MainMenu)
                notifications.Enter();
        }

        private void Preload(Purpose purpose, GameMode mode) => notifications.Leave();

        private void Loaded(Purpose purpose, GameMode mode)
        {
            notifications.Leave();
            if (!Scan()) return;
            if (!startupDone && options.Session.Rows.Count != 0)
            {
                startupDone = true;
                if (options.RunOnLoad && !options.Session.HasEdits) options.Session.Run(false);
            }
            if (mode == GameMode.MainMenu) notifications.Enter();
        }

        internal bool Scan()
        {
            try
            {
                options.Session.Discover();
                var manager = GameManager.instance.localizationManager;
                var next = new English(options);
                if (!next.Matches(locale))
                {
                    if (locale != null) manager.RemoveSource("en-US", locale);
                    locale = next;
                    manager.AddSource("en-US", locale);
                }
                // RegisterSetting replaces a page with the same ID, keeping its index.
                options.RegisterInOptionsUI();
                notifications.QueueRefresh();
                Log.Info($"Catalogued {options.Session.Rows.Count} mod bindings.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not rebuild the shortcut catalog.");
                options.Session.Message = "Scan failed. Check AutoKeybinder.log.";
                return false;
            }
        }

        public void OnDispose()
        {
            GameManager.instance.onGamePreload -= Preload;
            GameManager.instance.onGameLoadingComplete -= Loaded;
            notifications?.Leave();
            options?.UnregisterInOptionsUI();
            if (locale != null) GameManager.instance.localizationManager.RemoveSource("en-US", locale);
            options = null;
            locale = null;
        }
    }

    internal sealed class Session
    {
        private readonly Preferences options;
        public List<Entry> Rows { get; private set; } = new();
        public string Message = "Ready to review";
        public string Summary = "";
        public string Issues = "";
        public int Revision { get; private set; }
        private int version = -1;
        private Planner plan;
        private List<Slot> slots;
        public int ConflictCount { get; private set; }
        public int UnboundCount { get; private set; }
        public string ReviewNotice { get; private set; }
        private readonly Dictionary<string, Draft> drafts = new(StringComparer.Ordinal);
        public bool HasEdits => drafts.Count != 0;
        private readonly Dictionary<string, (ProxyBinding Before, Chord After)> undo = new();
        public bool CanUndo => undo.Count > 0;
        public bool CanApply { get { Refresh(); return plan != null && plan.ReadyCount > 0; } }

        public Session(Preferences options) => this.options = options;

        public void Discover()
        {
            Rows = Catalog.Discover();
            Refresh(true);
        }

        public void Invalidate() => version = -1;

        public void Edit(Entry row, ProxyBinding value)
        {
            if (!row.Suggested.HasValue || row.Hidden() || row.Disabled() ||
                !value.isKeyboard || Catalog.Identity(value) != row.Id) return;
            var choice = Catalog.Read(value);
            if (choice.Equals(row.Suggested.Value) || (choice.Empty && row.Suggested.Value.Empty))
                drafts.Remove(row.Id);
            else
                drafts[row.Id] = new Draft(Catalog.Read(row.Binding), choice);
            Message = HasEdits ? "Edits pending" : "Ready to review";
            Invalidate();
        }

        public void Discard()
        {
            drafts.Clear();
            Message = "Ready to review";
            Invalidate();
        }

        public void Refresh(bool force = false)
        {
            int current = InputManager.instance.actionVersion;
            if (!force && current == version) return;
            version = current;
            Revision++;
            try
            {
                plan = Catalog.Plan(Rows, options, drafts, out slots);
                foreach (var id in drafts.Keys.Except(plan.Suggestions.Keys).ToArray()) drafts.Remove(id);
                if (!HasEdits && Message == "Edits pending") Message = "Ready to review";
                var visible = Rows.Where(r => !r.Hidden()).ToList();
                var keys = visible.Where(r => r.Binding.isKeyboard).ToList();
                Summary = $"{visible.Select(r => r.Group).Distinct().Count()} mods   ·   {visible.Count} bindings";
                ConflictCount = keys.Count(r => r.Binding.hasConflicts != ProxyBinding.ConflictType.None);
                UnboundCount = keys.Count(r => !r.Binding.isSet);
                Issues = $"{UnboundCount} unbound   ·   {ConflictCount} in conflict   ·   {plan.ReadyCount} ready";
                ReviewNotice = null;
                if (plan.Problems.Count > 0)
                {
                    var first = keys.FirstOrDefault(r => r.Problem != null);
                    string status = plan.ReadyCount == 0 ? "No changes ready. Pick another key or reset." :
                        $"Apply changes will save {plan.ReadyCount} and skip {plan.Problems.Count} flagged.";
                    ReviewNotice = first == null ? status : $"{status}\n{first.Label}  ·  {first.Problem}";
                }
                if (visible.Count == 0) Issues = "No shortcuts found. Try Scan again.";
            }
            catch (Exception ex)
            {
                plan = null;
                ConflictCount = UnboundCount = 0;
                ReviewNotice = null;
                foreach (var row in Rows) row.Suggested = null;
                Issues = "Scan unavailable";
                Message = "Check AutoKeybinder.log";
                Mod.Log.Error(ex, "Error planning shortcuts.");
            }
        }

        public void Run(bool restore)
        {
            var previous = plan;
            Refresh(true);
            if (plan == null) return;
            if (!restore && plan.ReadyCount == 0) return;
            if (!restore && (previous == null || previous.Changes.Count != plan.Changes.Count ||
                plan.Changes.Any(p => !previous.Changes.TryGetValue(p.Key, out var old) || !old.Equals(p.Value) ||
                    previous.IsReady(p.Key) != plan.IsReady(p.Key))))
            {
                Message = "Bindings changed. Review the new plan.";
                return;
            }

            ApplyBatch(plan, restore, false);
        }

        public void AutoFix()
        {
            Refresh(true);
            if (plan == null || ConflictCount + UnboundCount == 0) return;
            var fixes = Planner.AutoFix(slots, drafts);
            if (fixes.Changes.Count == 0)
            {
                Message = "Remaining shortcuts need manual review";
                return;
            }
            ApplyBatch(fixes, false, true);
        }

        private void ApplyBatch(Planner batch, bool restore, bool fromMenu)
        {
            var changes = new Dictionary<string, (ProxyBinding, Chord)>();
            var owners = new Dictionary<string, ModSetting>();
            int skipped = restore ? undo.Keys.Except(Rows.Select(r => r.Id)).Count() : batch.Problems.Count;
            foreach (var row in Rows)
            {
                ProxyBinding before = row.Binding;
                bool written = false;
                try
                {
                    ProxyBinding target;
                    if (restore)
                    {
                        if (!undo.TryGetValue(row.Id, out var saved)) continue;
                        if (!Catalog.Read(before).Equals(saved.After)) { skipped++; continue; }
                        target = saved.Before;
                    }
                    else
                    {
                        if (!batch.IsReady(row.Id)) continue;
                        target = Catalog.Write(before, batch.Changes[row.Id]);
                    }
                    if (!row.Present || row.Hidden() || row.Disabled() || before.isBuiltIn ||
                        !before.isKeyboard || !InputManager.instance.TryFindAction(before, out var action) ||
                        action.isBuiltIn || !action.TryGetBinding(before, out var live) || !Same(live, before) ||
                        (!restore && options.ProtectCustom && !live.isOriginal) ||
                        (fromMenu && live.isSet && live.hasConflicts == ProxyBinding.ConflictType.None))
                    {
                        skipped++;
                        continue;
                    }
                    if (!InputManager.instance.SetBinding(target, out var result)) { skipped++; continue; }
                    written = true;
                    // Some composites accept a key but ignore unsupported modifiers.
                    if (!Same(result, target) || (!restore && result.hasConflicts != ProxyBinding.ConflictType.None))
                    {
                        RollBack(before);
                        skipped++;
                        continue;
                    }
                    // Follow the native binding field's callback and property order.
                    (row.Source.setterAction as Action<ProxyBinding>)?.Invoke(result);
                    row.Source.property.SetValue(row.Owner, result);
                    changes[row.Id] = (before, Catalog.Read(result));
                    owners[row.Owner.id] = row.Owner;
                    Mod.Log.Info($"{row.Owner.id} / {row.Label} from {Catalog.Read(before)} to {Catalog.Read(result)}");
                }
                catch (Exception ex)
                {
                    if (written) RollBack(before);
                    Mod.Log.Warn(ex, $"Could not update {before.title}");
                    skipped++;
                }
            }

            if (restore) undo.Clear();
            else if (changes.Count > 0)
            {
                undo.Clear();
                foreach (var change in changes)
                {
                    undo.Add(change.Key, change.Value);
                    drafts.Remove(change.Key);
                }
                // Skips are local to this batch.
                if (!fromMenu)
                    foreach (var id in drafts.Where(p => p.Value.Choice.Empty).Select(p => p.Key).ToArray())
                        drafts.Remove(id);
            }
            Message = (restore ? "Restored " : "Assigned ") + changes.Count +
                (skipped > 0 ? $"   ·   {skipped} skipped" : "");
            foreach (var owner in owners.Values)
            {
                try { owner.Apply(); }
                catch (Exception ex) { Mod.Log.Warn(ex, $"Apply failed for {owner.id}"); }
            }
            if (owners.Count > 0) Save(owners.Values);
            Refresh(true);
        }

        private static bool Same(ProxyBinding a, ProxyBinding b) =>
            Catalog.Identity(a) == Catalog.Identity(b) && Catalog.Read(a).Equals(Catalog.Read(b));

        private static void RollBack(ProxyBinding before)
        {
            try
            {
                if (!InputManager.instance.SetBinding(before, out var result) || !Same(before, result))
                    Mod.Log.Warn($"Could not roll back {before.title}");
            }
            catch (Exception ex) { Mod.Log.Warn(ex, $"Could not roll back {before.title}"); }
        }

        private async void Save(IEnumerable<ModSetting> changed)
        {
            try
            {
                // The game's targeted save matches the short class name. Use its
                // grouped save if multiple mods use the same name (often "Setting").
                var sources = AssetDatabase.global.GetAssets<SettingAsset>().SelectMany(a => a)
                    .Select(f => f.source).Where(s => s != null).ToLookup(s => s.GetType().Name);
                if (changed.Any(o => sources[o.name].Any(s => !ReferenceEquals(o, s))))
                    await AssetDatabase.global.SaveAllSettings();
                else
                    foreach (var owner in changed) await AssetDatabase.global.SaveSpecificSetting(owner.name);
            }
            catch (Exception ex)
            {
                Message = "Save failed. Changes may be temporary.";
                Mod.Log.Error(ex, "Could not save shortcut changes.");
            }
        }
    }
}
