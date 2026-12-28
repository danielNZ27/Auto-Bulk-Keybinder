using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Colossal.IO.AssetDatabase;
using Game.Input;
using Game.Modding;
using Game.SceneFlow;
using Game.Settings;
using Game.UI.Menu;
using static Game.UI.Menu.AutomaticSettings;

namespace AutoKeybinder
{
    internal sealed class Entry
    {
        public ModSetting Owner;
        public SettingItemData Source;
        public string Id, Group, ModName, Label;
        public ProxyBinding Binding;
        public bool Present, Locked;
        public string Details, SearchText, Problem;
        public Chord? Suggested;
        public Chord Pending;
        public bool Edited;
        public bool Hidden() => !Present || Check(Source.hideAction);
        public bool Disabled() => !Binding.isRebindable || Check(Source.disableAction);
        private static bool Check(Func<bool> condition)
        {
            try { return condition?.Invoke() == true; }
            catch { return true; } // A broken owner condition must never enable an edit.
        }
    }

    internal static class Catalog
    {
        public static string Identity(ProxyBinding b) =>
            $"{b.mapName}\u001f{b.actionName}\u001f{(int)b.device}\u001f{(int)b.component}";

        static string Lookup(string id, string fallback)
        {
            var dict = GameManager.instance.localizationManager.activeDictionary;
            return dict != null && dict.TryGetValue(id, out var value) &&
                !string.IsNullOrWhiteSpace(value) ? value : fallback;
        }

        static string Words(string name) =>
            Regex.Replace(name.Replace('_', ' '), @"(?<=[a-z0-9])(?=[A-Z])", " ").Trim();

        public static List<Entry> Discover()
        {
            var results = new Dictionary<string, Entry>(StringComparer.Ordinal);
            var owners = AssetDatabase.global.GetAssets<SettingAsset>().SelectMany(asset => asset)
                .Select(f => f.source).OfType<ModSetting>()
                .Where(o => o.keyBindingRegistered).GroupBy(o => o.id);
            int group = 0;
            foreach (var registrations in owners)
            {
                var owner = registrations.First();
                try
                {
                    // Use the same visibility, platform and developer filters as Options.
                    var page = AutomaticSettings.FillSettingsPage(owner, owner.id, true);
                    var modName = Lookup(owner.GetBindingMapLocaleID(),
                        Lookup(owner.GetSettingsLocaleID(), Words(owner.id.Split('.')[0])));
                    var groupId = "Map" + group++;
                    foreach (var item in page.tabs.SelectMany(t => t.items))
                    {
                        if (item.widgetType != WidgetType.KeyBinding || !item.property.canWrite ||
                            !item.property.canRead || item.property.HasAttribute<SettingsUIBindingMimicAttribute>())
                            continue;
                        try
                        {
                            var b = (ProxyBinding)item.property.GetValue(owner);
                            if (b.mapName != owner.id || string.IsNullOrEmpty(b.actionName) ||
                                !InputManager.instance.TryFindAction(b, out var action) || action.isBuiltIn ||
                                !action.TryGetBinding(b, out var live) || live.isBuiltIn || live.developerOnly)
                                continue;
                            string id = Identity(live);
                            if (results.ContainsKey(id)) continue;
                            string label = Lookup(owner.GetOptionLabelLocaleID(item.property.name),
                                Lookup("Options.OPTION[" + live.title + "]", Words(item.property.name)));
                            results.Add(id, new Entry
                            {
                                Id = id, Group = groupId, Owner = owner, Source = item,
                                ModName = modName, Label = label, Binding = live, Present = true
                            });
                        }
                        catch (Exception ex) { Mod.Log.Warn($"Skipped {owner.id}.{item.property.name} – {ex.Message}"); }
                    }
                }
                catch (Exception ex) { Mod.Log.Warn($"Skipped {owner.id} – {ex.Message}"); }
            }
            return results.Values.OrderBy(r => r.ModName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r.Group).ThenBy(r => r.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static Chord Read(ProxyBinding b)
        {
            Mods mask = Mods.None;
            foreach (var m in b.modifiers)
            {
                if (m.m_Path == InputManager.kCtrlName) mask |= Mods.Ctrl;
                else if (m.m_Path == InputManager.kAltName) mask |= Mods.Alt;
                else if (m.m_Path == InputManager.kShiftName) mask |= Mods.Shift;
            }
            string path = b.path ?? "";
            return new Chord(path.Substring(path.LastIndexOf('/') + 1), mask);
        }

        public static ProxyBinding Write(ProxyBinding b, Chord chord)
        {
            b.path = chord.Empty ? "" : "<Keyboard>/" + chord.Control;
            if (b.allowModifiers && b.isModifiersRebindable)
            {
                var list = new List<ProxyModifier>();
                void Add(Mods flag, string path)
                {
                    if ((chord.Mask & flag) != 0)
                        list.Add(new ProxyModifier { m_Component = b.component,
                            m_Name = InputManager.GetModifierName(b.component), m_Path = path });
                }
                Add(Mods.Alt, InputManager.kAltName);
                Add(Mods.Ctrl, InputManager.kCtrlName);
                Add(Mods.Shift, InputManager.kShiftName);
                b.modifiers = list.ToArray();
            }
            return b;
        }

        // Use the native key picker with a detached composite. A preview has no live
        // usage contexts, so the picker cannot offer to swap/unset real conflicts.
        // The planner checks both live keys and the entire draft batch instead.
        public static ProxyBinding Preview(Entry row)
        {
            var live = row.Binding;
            var contexts = Usages.defaultUsages.Copy(false);
            foreach (int usage in contexts.ToArray()) contexts[usage] = false;
            var source = new CompositeInstance("Keyboard")
            {
                builtIn = false, canBeEmpty = true, usages = contexts,
                rebindOptions = live.rebindOptions, modifierOptions = live.modifierOptions
            };
            var field = new ProxyBinding(live.mapName, live.actionName, live.component, live.name, source)
            {
                device = live.device, modifiers = live.modifiers
            };
            var suggestion = Write(field, row.Suggested ?? default);
            field.originalPath = suggestion.path;
            field.originalModifiers = suggestion.modifiers;
            field = Write(field, row.Pending);
            if (row.Pending.Empty) field.modifiers = Array.Empty<ProxyModifier>();
            return field;
        }

        public static Planner Plan(List<Entry> entries, Preferences settings,
            IReadOnlyDictionary<string, Draft> drafts, out List<Slot> slots)
        {
            var bindings = InputManager.instance.GetBindings(InputManager.PathType.Effective,
                InputManager.BindingOptions.ExcludeDummy);
            var byId = bindings.ToLookup(Identity);
            slots = new List<Slot>();
            var editable = new Dictionary<string, Entry>();
            foreach (var row in entries)
            {
                row.Suggested = null;
                row.Pending = default;
                row.Problem = null;
                row.Edited = false;
                var matches = byId[row.Id];
                row.Present = matches.Count() == 1;
                if (!row.Present) continue;
                var b = row.Binding = matches.First();
                row.Locked = row.Hidden() || row.Disabled() || b.isBuiltIn || b.developerOnly;
                var key = Read(b);
                row.SearchText = $"{row.ModName} {row.Label} {b.actionName} {key}";
                row.Details = row.ModName + "  ·  " + Device(b);
                if (row.Locked) row.Details += "  ·  Read only";
                if (b.hasConflicts != ProxyBinding.ConflictType.None)
                    row.Details += "\nConflicts with " + string.Join(", ", b.conflicts.Select(other =>
                        Lookup("Options.INPUT_MAP[" + other.mapName + "]", other.mapName.Split('.')[0]) +
                        " / " + Lookup("Options.OPTION[" + other.title + "]", Words(other.actionName))).Distinct());
                if (!row.Locked && b.device == InputManager.DeviceType.Keyboard &&
                    (b.isSet || b.canBeEmpty) && (!settings.ProtectCustom || b.isOriginal))
                    editable.Add(row.Id, row);
            }

            foreach (var b in bindings.Where(b => b.isKeyboard))
            {
                var slot = new Slot { Id = Identity(b), Current = Read(b),
                    Label = b.mapName.Split('.')[0] + " / " + b.actionName,
                    AnyModifiers = !b.allowModifiers };
                if (editable.TryGetValue(slot.Id, out var row))
                {
                    slot.Custom = !b.isOriginal;
                    slot.Label = row.ModName + " / " + row.Label;
                    slot.Hint = b.actionName + row.ModName;
                    slot.ChangeKey = b.isKeyRebindable;
                    slot.ChangeModifiers = b.allowModifiers && b.isModifiersRebindable;
                    slot.Conflicts = b.conflicts.Select(Identity).Where(id => id != slot.Id).ToArray();
                }
                slots.Add(slot);
            }
            // The detached key picker deliberately has no usages. Compare copies
            // of the real mod bindings so different tool modes can share a key.
            bool Conflicts(Slot a, Chord first, Slot b, Chord second)
            {
                var proposed = Write(byId[a.Id].First(), first);
                foreach (var live in byId[b.Id])
                {
                    var other = second.Equals(b.Current) ? live : Write(live, second);
                    if (ProxyBinding.ConflictsWith(proposed, other, checkUsage: true)) return true;
                }
                return false;
            }
            var plan = new Planner(slots, settings.FillEmpty, settings.Resolve, drafts, Conflicts);
            foreach (var row in entries)
            {
                if (!plan.Suggestions.TryGetValue(row.Id, out var suggestion)) continue;
                row.Suggested = suggestion;
                row.Edited = drafts.ContainsKey(row.Id);
                plan.Changes.TryGetValue(row.Id, out row.Pending);
                plan.Problems.TryGetValue(row.Id, out row.Problem);
            }
            return plan;
        }

        public static string Device(ProxyBinding b) => b.isKeyboard ? "Keyboard" : b.isMouse ? "Mouse" : "Gamepad";
    }
}
