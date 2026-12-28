# Auto/Bulk Keybinder

Manage mod shortcuts in Cities: Skylines II. Find a key combination, fill empty bindings and resolve conflicts across mods from one settings page.

[Paradox Mods](https://mods.paradoxplaza.com/mods/174998/Windows) · [Report an issue](https://github.com/danielNZ27/Auto-Bulk-Keybinder/issues)

## Install

Subscribe on [Paradox Mods](https://mods.paradoxplaza.com/mods/174998/Windows) and enable the mod in your active playset. Open **Options → Auto/Bulk Keybinder**. Use only one copy of the mod at a time.

<p>
<img src="AutoKeybinder/Properties/Images/Image1.png" width="47%" alt="Auto-bind overview and assignment rules">
<img src="AutoKeybinder/Properties/Images/Image2.png" width="47%" alt="All shortcuts with device and status filters">
</p>

### Local Windows build

1. Follow the [build instructions](#build-and-verification) below, then close Cities: Skylines II.
2. Extract the generated **dist/Auto-Bulk-Keybinder-Windows.zip** into the game's local Mods directory. Paste the following path into File Explorer.

   `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`

3. Check that the two DLLs are directly inside **Mods\AutoKeybinder**. When upgrading, replace the two DLLs in the same folder. The mod keeps its original folder and settings ID.
4. Start the game with code mods enabled. Open **Options → Auto/Bulk Keybinder**.

## Use

**Auto-bind** shows keyboard issues and proposed changes grouped by mod. Each row shows your current shortcut beside the action. The keys on the right are proposals. Your current bindings stay active until you confirm **Apply changes**.

1. Select a proposed key and press the combination you want. The row shows **Edited** while the change is pending.
2. Use the row's reset control to restore its automatic suggestion, or clear the key to **skip** that action for this batch. **Discard edits** restores all automatic suggestions.
3. Your edits take priority over automatic suggestions. If two actions run in separate contexts, the game may allow you to assign the same key to both. Hover over a **Check key** row for details about a conflict.
4. Choose **Apply changes** and confirm to save the ready shortcuts. Flagged rows stay pending. If nothing is ready, check the explanation above the buttons. Drafts are kept in memory for this session. **Scan again** retains edits to actions still eligible under the current rules. Turning off a rule removes drafts for actions it excludes.

Manual confirmation is the default. Turn on **Auto-bind on startup** to apply the selected rules once on a future startup after mods load. The **All shortcuts** tab still edits live bindings immediately.

- **Lock custom bindings** is on by default. It protects shortcuts that differ from the mod's defaults, including cleared defaults. An explicitly saved preference takes precedence.
- **Fill empty shortcuts** assigns keys to eligible empty slots. Turn off the lock if you want to include manually cleared defaults.
- **Resolve conflicts** uses the game's conflict list. Built-in and locked bindings remain in place. Between editable shortcuts, custom changes take precedence, followed by a stable ordering of mod and action IDs. The game may permit the same key on actions that run in separate contexts.
- **Undo last batch** restores the most recent automatic or confirmed batch in the current session. Shortcuts whose current key differs from the assigned key are skipped. Undo can reintroduce conflicts. Manual edits use the game's own controls and are outside batch undo.

**All shortcuts** groups bindings by mod. Search by mod, action or key and filter by status or device. Select a shortcut to open the native rebinding dialog. Hover for conflict details. Filters only affect this tab. They do not restrict the batch.

### Main menu notifications

Two cards appear when visible mod keyboard shortcuts are unbound or in conflict. The counts refer to affected shortcuts. One change can fix both sides of a conflict.

- **Auto-fix all shortcuts** immediately fills eligible empty slots and resolves eligible conflicts. This one-time action works independently of the Auto-bind rule switches. It respects the custom binding lock and skips pending edits. Use **Undo last batch** to reverse the changes in this session.
- **Review shortcuts** opens **All shortcuts** filtered to unbound or conflicting keyboard shortcuts. Use this to review locked keys or remaining issues.

Both cards disappear when no issues remain or when you leave the main menu.

## Scope and limits

The catalog reads loaded settings objects from the game asset database. Only registered mod settings with a matching live input action and a standard, visible binding property qualify. No mod-specific hooks are used. Unloaded mods, hidden or mimicked bindings, private input handlers and actions that lack a keyboard slot cannot receive new keyboard bindings. Mouse and gamepad bindings are available for manual review where the original mod exposes them. Disabled settings stay locked.

For new assignments the planner reserves registered keys across contexts, favors mnemonic letters and modifier combinations, and leaves a slot unresolved if it runs out. It cannot detect an OS, overlay or private mod shortcut that the game does not report. If a key is intercepted, choose another in **All shortcuts**.

Changes are saved through the game to the owning mods' settings. When different mods share a settings class name, the batch uses the game's grouped settings save. Removing Auto/Bulk Keybinder does not undo saved bindings. Use undo before exiting, or reset individual keys in their original mods. To uninstall, close the game and remove only **Mods\AutoKeybinder**.

## Build and verification

Use the Cities II modding toolchain, PowerShell 7, a .NET SDK with the .NET 8 runtime and the .NET Framework 4.8 targeting pack. Run `pwsh -File ./build.ps1` from this directory. The script tests the planner, stages the official postprocessor in a fresh temporary directory, checks the native options metadata and verifies the two DLLs in the Windows archive. A plain IDE build with the default game targets can replace the local mod folder.

The reference build is Cities II **1.7.0f1**, Steam build **26983845**. Relevant API checks include **Game.dll** methods ModSetting.RegisterKeyBindings, AutomaticSettings.FillSettingsPage, AutomaticSettings.AddKeyBindingProperty, ProxyBinding.ConflictsWith, ProxyBinding.get_conflicts, InputManager.GetBindings and InputManager.SetBinding, plus **Colossal.IO.AssetDatabase.dll** methods AssetDatabase.LoadSettings, SaveSpecificSetting and SaveAllSettings.

Local metadata checks found standard registrations in Traffic (80095_32) and Road Builder (87190_45). These are examples, not dependencies. The headless smoke test uses a sample binding and the installed game assemblies. It cannot render the menu or run Unity's live input manager.

### In-game acceptance checklist

1. Enable Traffic and Road Builder. Check their visible key slots against each original options page. Confirm that hidden controls are absent.
2. With startup automation off, clear a test shortcut and create a conflict on two actions that the game flags. Edit a proposal, check that the owning mod still shows the original key and verify a duplicate leaves other valid changes ready. Try reset, clear, rescan and discard.
3. Apply once. Test both shortcuts in a disposable city and inspect the original mod settings. Run another scan and check for unexpected changes.
4. Edit one assigned shortcut by hand and undo the batch. Confirm the manual edit survives.
5. Reapply and restart. Check persistence, startup automation, UI scale, search, filters and switching between city and main menu.
6. Check both cards when there are only empty slots, only conflicts and a mix of both. Review should open the filtered list. Auto-fix should fill eligible empty slots and keep locked custom keys. Verify that undo restores the cards, entering a city clears them, and returning to the main menu restores them only if needed.
