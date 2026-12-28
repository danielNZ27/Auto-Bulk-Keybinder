using System;
using System.Collections.Generic;
using System.Linq;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Json;
using Game.Input;
using Game.Modding;
using Game.Reflection;
using Game.Settings;
using Game.UI.Localization;
using Game.UI.Menu;
using Game.UI.Widgets;
using static Game.UI.Menu.AutomaticSettings;

namespace AutoKeybinder
{
    [FileLocation("ModsSettings/AutoKeybinder/AutoKeybinder")]
    [SettingsUITabOrder("Plan", "Library")]
    [SettingsUIGroupOrder("Overview", "Rules", "Review", "Filters")]
    [SettingsUIShowGroupName]
    public sealed class Preferences : ModSetting
    {
        private readonly Mod host;
        internal readonly Session Session;
        private bool fill = true, resolve = true, protect = true;
        public Preferences(Mod mod) : base(mod)
        {
            host = mod;
            Session = new Session(this);
        }

        [Exclude, SettingsUISection("Plan", "Overview")]
        public string Inventory { get { Session.Refresh(); return Session.Summary; } }

        [Exclude, SettingsUISection("Plan", "Overview")]
        public string Keyboard { get { Session.Refresh(); return Session.Issues; } }

        [Exclude, SettingsUISection("Plan", "Overview")]
        public string Result => Session.Message;

        [SettingsUISection("Plan", "Rules")]
        public bool FillEmpty
        {
            get => fill;
            set { fill = value; Session.Invalidate(); }
        }

        [SettingsUISection("Plan", "Rules")]
        public bool Resolve
        {
            get => resolve;
            set { resolve = value; Session.Invalidate(); }
        }

        [SettingsUISection("Plan", "Rules")]
        public bool ProtectCustom
        {
            get => protect;
            set { protect = value; Session.Invalidate(); }
        }

        [SettingsUISection("Plan", "Rules")]
        public bool RunOnLoad { get; set; }

        [Exclude, SettingsUISection("Plan", "Review"), SettingsUIMultilineText]
        public string Instructions => "The keys on the right are proposals. Your current shortcut appears beside each action and stays active until you confirm Apply changes.\nSelect a proposed key to edit it, or clear it to skip that action.";

        [SettingsUISection("Plan", "Review"), SettingsUIButtonGroup("AutoKeybinder.Actions")]
        public bool Rescan { set => host.Scan(); }

        [SettingsUISection("Plan", "Review"), SettingsUIButtonGroup("AutoKeybinder.Actions")]
        [SettingsUIDisableByCondition(typeof(Preferences), nameof(NoEdits))]
        public bool DiscardEdits { set => Session.Discard(); }

        [SettingsUISection("Plan", "Review"), SettingsUIButtonGroup("AutoKeybinder.Actions")]
        [SettingsUIButton, SettingsUIConfirmation, SettingsUIDisableByCondition(typeof(Preferences), nameof(NoChanges))]
        public bool Assign { set => Session.Run(false); }

        [SettingsUISection("Plan", "Review"), SettingsUIButtonGroup("AutoKeybinder.Actions")]
        [SettingsUIButton, SettingsUIConfirmation, SettingsUIDisableByCondition(typeof(Preferences), nameof(NoUndo))]
        public bool Undo { set => Session.Run(true); }

        public bool NoChanges() => !Session.CanApply;
        public bool NoEdits() => !Session.HasEdits;
        public bool NoUndo() => !Session.CanUndo;

        public enum View { All, Unbound, Conflicts, Proposed, Changed, NeedsAttention }
        public enum Devices { All, Keyboard, Mouse, Gamepad }

        [Exclude, SettingsUISection("Library", "Filters"), SettingsUITextInput]
        public string Search { get; set; } = "";

        [Exclude, SettingsUISection("Library", "Filters")]
        public View Show { get; set; }

        [Exclude, SettingsUISection("Library", "Filters")]
        public Devices Device { get; set; }

        [SettingsUISection("Library", "Filters")]
        public bool ClearFilters { set { Search = ""; Show = View.All; Device = Devices.All; } }

        [Exclude, SettingsUISection("Library", "Filters")]
        public string Matches
        {
            get
            {
                Session.Refresh();
                int count = Session.Rows.Count(Visible);
                return count == 0 ? "No matching shortcuts" : $"{count} of {Session.Rows.Count}";
            }
        }

        private bool Visible(Entry row)
        {
            if (row.Hidden()) return false;
            var b = row.Binding;
            if (Device != Devices.All && Catalog.Device(b) != Device.ToString()) return false;
            if (!string.IsNullOrWhiteSpace(Search) &&
                row.SearchText?.IndexOf(Search.Trim(), StringComparison.CurrentCultureIgnoreCase) < 0)
                return false;
            return Show switch
            {
                View.Unbound => !b.isSet,
                View.NeedsAttention => !b.isSet || b.hasConflicts != ProxyBinding.ConflictType.None,
                View.Conflicts => b.hasConflicts != ProxyBinding.ConflictType.None,
                View.Proposed => row.Suggested.HasValue,
                View.Changed => !b.isOriginal,
                _ => true
            };
        }

        public override SettingPageData GetPageData(string id, bool addPrefix)
        {
            var page = base.GetPageData(id, addPrefix);
            // The native help box wraps the guidance above the review buttons.
            var instructions = page["Plan"].items.FirstOrDefault(i => i.property.name == nameof(Instructions));
            if (instructions?.widget is MultilineText notice)
            {
                notice.helpBox = true;
                notice.displayNameAction = () => Session.ReviewNotice == null
                    ? instructions.displayName : LocalizedString.Value(Session.ReviewNotice);
            }
            foreach (var row in Session.Rows)
            {
                page.AddGroup(row.Group);
                page.AddGroupToShowName(row.Group);
                // The native field uses the owner's binding watcher, rebinding dialog,
                // reset and unset controls, and its normal ApplyAndSave path.
                var field = new SettingItemData(WidgetType.KeyBinding, row.Owner,
                    row.Source.property, id + ".Library." + row.Group)
                {
                    simpleGroup = row.Group,
                    displayName = LocalizedString.Value(row.Label + "  ·  " + Catalog.Device(row.Binding)),
                    dispayNameAction = null,
                    descriptionAction = () => LocalizedString.Value(row.Details ?? row.ModName),
                    disableAction = row.Disabled,
                    hideAction = () => { Session.Refresh(); return !Visible(row); },
                    valueVersionAction = () => InputManager.instance.actionVersion
                };
                page["Library"].AddItem(field);
                if (row.Binding.isKeyboard)
                    page["Plan"].AddItem(new Suggestion(row, this));
            }
            return page;
        }

        private sealed class Suggestion : SettingItemData
        {
            private readonly Entry row;
            private readonly Session session;
            public Suggestion(Entry row, Preferences options)
                : base(WidgetType.KeyBinding, row.Owner, row.Source.property,
                    options.id + ".Review." + row.Group)
            {
                this.row = row;
                session = options.Session;
                simpleGroup = row.Group;
            }

            private LocalizedString Label()
            {
                string status = row.Problem != null ? "Check key" :
                    row.Pending.Empty ? (row.Edited ? "Skipped" : "Pick a key") :
                    row.Edited ? "Edited" : "";
                var key = Catalog.Read(row.Binding);
                string current = key.Empty ? "Currently unbound" : "Current  " + key;
                return LocalizedString.Value(row.Label + "  ·  " + current +
                    (status.Length == 0 ? "" : "  ·  " + status));
            }

            protected override IWidget GetWidget() => new InputBindingField
            {
                path = path,
                displayName = Label(),
                displayNameAction = Label,
                descriptionAction = () => LocalizedString.Value(
                    (row.Problem == null ? "" : row.Problem + "\n") +
                    "Current key  ·  " + Catalog.Read(row.Binding) + "\n" +
                    (row.Pending.Empty ? "No change proposed" : "Proposed key  ·  " + row.Pending) + "\n" +
                    "Select to edit. Reset restores the suggestion. Clear skips this action.\n" + row.Details),
                hidden = () => { session.Refresh(); return !row.Suggested.HasValue || row.Hidden(); },
                disabled = row.Disabled,
                accessor = new DelegateAccessor<ProxyBinding>(() => Catalog.Preview(row),
                    value => session.Edit(row, value)),
                valueVersion = () => session.Revision
            };
        }

        public override void SetDefaults()
        {
            FillEmpty = Resolve = ProtectCustom = true;
            RunOnLoad = false;
            Session.Discard();
            ClearFilters = true;
        }
    }

    internal sealed class English : IDictionarySource
    {
        private readonly Dictionary<string, string> strings = new();
        public bool Matches(English other) => other != null && strings.Count == other.strings.Count &&
            strings.All(pair => other.strings.TryGetValue(pair.Key, out var value) && value == pair.Value);

        public English(Preferences p)
        {
            strings[p.GetSettingsLocaleID()] = "Auto/Bulk Keybinder";
            strings[p.GetOptionTabLocaleID("Plan")] = "Auto-bind";
            strings[p.GetOptionTabLocaleID("Library")] = "All shortcuts";
            strings[p.GetOptionGroupLocaleID("Overview")] = "Shortcut overview";
            strings[p.GetOptionGroupLocaleID("Rules")] = "Assignment rules";
            strings[p.GetOptionGroupLocaleID("Review")] = "Proposed shortcuts";
            strings[p.GetOptionGroupLocaleID("Filters")] = "Find a shortcut";
            foreach (var row in p.Session.Rows) strings[p.GetOptionGroupLocaleID(row.Group)] = row.ModName;

            void Option(string key, string label, string tip)
            {
                strings[p.GetOptionLabelLocaleID(key)] = label;
                strings[p.GetOptionDescLocaleID(key)] = tip;
            }
            Option(nameof(p.Inventory), "Registered shortcuts", "Visible bindings from mods using the standard game settings API.");
            Option(nameof(p.Keyboard), "Keyboard", "Conflicts count affected bindings. Two mods sharing one key can need just one change.");
            Option(nameof(p.Result), "Last action", "Auto-bind edits stay pending until you apply them. All shortcuts edits take effect immediately.");
            Option(nameof(p.FillEmpty), "Fill empty shortcuts", "Assign unused combinations to empty keyboard slots, including manually cleared keys unless protected.");
            Option(nameof(p.Resolve), "Resolve conflicts", "Keep built-in and locked shortcuts. Prefer custom bindings over defaults, then use stable action IDs.");
            Option(nameof(p.ProtectCustom), "Lock custom bindings", "Protect shortcuts that differ from their mod defaults, including cleared defaults. This also applies to the main menu auto-fix.");
            Option(nameof(p.RunOnLoad), "Auto-bind on startup", "Apply these rules once when mods finish loading next session. Leave off to review changes manually.");
            Option(nameof(p.Rescan), "Scan again", "Refresh the mod list and proposed keys without changing any shortcuts.");
            Option(nameof(p.Instructions), p.Instructions, "Reset restores the suggestion. Open All shortcuts to see your active bindings.");
            Option(nameof(p.DiscardEdits), "Discard edits", "Restore the automatic suggestions without changing any live keys.");
            Option(nameof(p.Assign), "Apply changes", "Save ready shortcuts across mods. Flagged rows stay pending. Library filters do not limit this operation.");
            Option(nameof(p.Undo), "Undo last batch", "Restore the last automatic batch from this session. Keys edited since then are skipped.");
            strings[p.GetOptionWarningLocaleID(nameof(p.Assign))] = "Save the ready shortcuts? Flagged and skipped rows will stay unchanged.";
            strings[p.GetOptionWarningLocaleID(nameof(p.Undo))] = "Restore the previous shortcuts? This can bring back conflicts or empty keys.";
            Option(nameof(p.Search), "Search", "Enter a mod, action or key name. For example, try Traffic or Ctrl.");
            Option(nameof(p.Show), "Status", "Narrow the list by binding status. Changed means different from the mod default.");
            Option(nameof(p.Device), "Device", "Automatic assignments only affect the keyboard.");
            Option(nameof(p.ClearFilters), "Clear filters", "Show all registered shortcuts again.");
            Option(nameof(p.Matches), "Showing", "Select a shortcut to rebind it. Hover for conflict details.");
            foreach (Preferences.View v in Enum.GetValues(typeof(Preferences.View)))
                strings[p.GetEnumValueLocaleID(v)] = v == Preferences.View.All ? "All shortcuts" : v.ToString();
            strings[p.GetEnumValueLocaleID(Preferences.View.NeedsAttention)] = "Unbound or conflicting";
            foreach (Preferences.Devices v in Enum.GetValues(typeof(Preferences.Devices)))
                strings[p.GetEnumValueLocaleID(v)] = v == Preferences.Devices.All ? "All devices" : v.ToString();
        }
        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts) => strings;
        public void Unload() { }
    }
}
