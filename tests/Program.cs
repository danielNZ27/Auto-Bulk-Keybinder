using System;
using System.Linq;
using AutoKeybinder;
using static AutoKeybinder.Mods;

internal static class Program
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        Console.WriteLine("PASS  " + message);
    }

    static Slot Binding(string id, string key = "", Mods mask = None, params string[] conflicts) =>
        new Slot { Id = id, Label = id, Hint = id, Current = new Chord(key, mask), Conflicts = conflicts,
                   ChangeModifiers = true, ChangeKey = true };

    static void Main()
    {
        // Representative standard bindings. An empty conflict list means that the
        // game reports no overlap (including shortcuts on mutually exclusive tools).
        var sample = new[]
        {
            Binding("ToolToggle"), Binding("PlaceToggle"), Binding("ToggleLaneConnectorTool", "r", Ctrl),
            Binding("TogglePrioritiesTool", "t", Ctrl), Binding("PrioritiesPriority", "1", Ctrl),
            Binding("RemoveAllConnections", "1", Ctrl)
        };
        var plan = new Planner(sample, true, true);
        Check(plan.Changes.Count == 2 && plan.Changes["ToolToggle"].Key == "t" &&
              plan.Changes["PlaceToggle"].Key == "p", "Empty slots filled with mnemonic keys");
        var drafts = new System.Collections.Generic.Dictionary<string, Draft>();
        var tool = plan.Changes["ToolToggle"];
        var place = plan.Changes["PlaceToggle"];
        drafts["ToolToggle"] = new Draft(sample[0].Current, place);
        var edited = new Planner(sample, true, true, drafts);
        Check(edited.Problems.Count == 0 && edited.Changes["ToolToggle"].Equals(place) &&
            !edited.Changes["PlaceToggle"].Equals(place), "User edit takes priority over an automatic suggestion");
        drafts["PlaceToggle"] = new Draft(sample[1].Current, tool);
        edited = new Planner(sample.Reverse(), true, true, drafts);
        Check(edited.Problems.Count == 0 && edited.Changes["ToolToggle"].Equals(place) &&
            edited.Changes["PlaceToggle"].Equals(tool) && edited.Suggestions["ToolToggle"].Equals(tool),
            "Swapped keys persist through rescan and retain original suggestions");
        drafts["ToolToggle"] = new Draft(sample[0].Current, new Chord("R", Ctrl));
        edited = new Planner(sample, true, true, drafts);
        Check(edited.Problems.ContainsKey("ToolToggle") && !edited.IsReady("ToolToggle") &&
            edited.ReadyCount == 1 && edited.IsReady("PlaceToggle"), "A live conflict blocks only the affected row");
        drafts["ToolToggle"] = new Draft(sample[0].Current, default);
        drafts["PlaceToggle"] = new Draft(sample[1].Current, new Chord("leftArrow", Shift));
        edited = new Planner(sample, true, true, drafts);
        Check(edited.Changes.Count == 1 && edited.Changes["PlaceToggle"].Control == "leftArrow" &&
            edited.Problems.Count == 0, "Clear skips one row and preserves native control casing");
        Check(new Planner(sample, false, true, drafts).Changes.Count == 0,
            "Drafts cannot override disabled rules");
        Check(!plan.Changes.ContainsKey("PrioritiesPriority") && !plan.Changes.ContainsKey("RemoveAllConnections"),
            "Context-specific reuse stays intact");
        var anarchy = new[] { Binding("Step"), Binding("Debug"), Binding("Lower"), Binding("Raise") };
        var picked = new Chord("s", Shift | Ctrl);
        var picks = new System.Collections.Generic.Dictionary<string, Draft>
        {
            ["Debug"] = new Draft(anarchy[1].Current, picked)
        };
        var reused = new Planner(anarchy, true, true, picks, (x, c, y, d) => false);
        Check(reused.ReadyCount == 4 && reused.Changes["Debug"].Equals(picked) &&
            reused.Changes["Step"].Equals(picked), "Anarchy Step and Debug may share Ctrl+Shift+S in separate contexts");
        picks["Step"] = new Draft(anarchy[0].Current, picked);
        var duplicate = new Planner(anarchy, true, true, picks);
        Check(duplicate.ReadyCount == 2 && !duplicate.IsReady("Debug") && !duplicate.IsReady("Step") &&
            duplicate.IsReady("Raise") && duplicate.IsReady("Lower"), "Conflicting manual picks do not block valid rows");
        picks.Clear();
        var fromMenu = Planner.AutoFix(anarchy, picks);
        Check(fromMenu.ReadyCount == 4 && fromMenu.Changes.Values.Distinct().Count() == 4,
            "Menu fix assigns four empty keyboard slots with no conflicts");
        var game = Binding("Game", "t", Ctrl | Shift);
        game.ChangeKey = game.ChangeModifiers = false;
        var a = Binding("A", "t", Ctrl | Shift, "Game", "B");
        var b = Binding("B", "t", Ctrl | Shift, "A", "Game");
        var locked = Binding("Locked", "t", None);
        locked.AnyModifiers = true;
        locked.ChangeKey = locked.ChangeModifiers = false;
        var clash = new[] { b, a, game, locked };
        plan = new Planner(clash, true, true);
        Check(plan.Changes.Count == 2 && plan.Changes.Values.Distinct().Count() == 2 &&
              plan.Changes.Values.All(c => c.Key != "t"), "Game and modifier-insensitive keys protected");
        Check(new Planner(clash, true, false).Changes.Count == 0 &&
              new Planner(sample, false, true).Changes.Count == 0, "Independent rule switches");
        var menuSlots = clash.Concat(new[] { Binding("Unbound"), Binding("Working", "v", Ctrl) });
        var menuDrafts = new System.Collections.Generic.Dictionary<string, Draft>();
        var fixes = Planner.AutoFix(menuSlots, menuDrafts);
        Check(fixes.Changes.Count == 3 && fixes.Changes.ContainsKey("A") && fixes.Changes.ContainsKey("B") &&
            fixes.Changes.ContainsKey("Unbound"), "Menu action fixes clashes and empty keys while preserving working shortcuts");
        var reserved = fixes.Changes["B"];
        menuDrafts["A"] = new Draft(a.Current, reserved);
        fixes = Planner.AutoFix(menuSlots, menuDrafts);
        Check(fixes.Changes.Count == 2 && !fixes.Changes["B"].Equals(reserved) && !fixes.Changes.ContainsKey("A"),
            "Menu action protects pending edits and their proposed keys");
        menuDrafts["B"] = new Draft(b.Current, default);
        menuDrafts["Unbound"] = new Draft(new Chord("", None), default);
        Check(Planner.AutoFix(menuSlots, menuDrafts).Changes.Count == 0,
            "Menu action respects skipped rows and protected keys");
        a.Conflicts = new[] { "B" };
        b.Conflicts = new[] { "A" };
        plan = new Planner(new[]{ b, a }, true, true);
        Check(plan.Changes.Count == 1 && plan.Changes.ContainsKey("B"), "One winner per conflicting pair");
        b.Custom = true;
        plan = new Planner(new[]{ a, b }, true, true);
        Check(plan.Changes.Count == 1 && plan.Changes.ContainsKey("A"), "Custom key takes precedence");
        b.ChangeKey = b.ChangeModifiers = false;
        b.Custom = false;
        Check(new Planner(new[]{ a, b }, true, true).Changes.ContainsKey("A"), "Locked binding always wins");
        Check(Planner.AutoFix(new[]{ a, b }, new System.Collections.Generic.Dictionary<string, Draft>())
            .Changes.Keys.SequenceEqual(new[] { "A" }), "Menu action moves only the unlocked side of a conflict");
        var modOnly = Binding("Modifiers", "g", Ctrl, "Protected");
        modOnly.ChangeKey = false;
        var keyOnly = Binding("Key", "r", Shift, "Protected");
        keyOnly.ChangeModifiers = false;
        var fixedKey = Binding("Fixed", "", None);
        fixedKey.ChangeKey = false;
        plan = new Planner(new[]{ modOnly, keyOnly, fixedKey }, true, true);
        Check(plan.Changes["Modifiers"].Key == "g" && plan.Changes["Key"].Mask == Shift &&
            !plan.Changes.ContainsKey("Fixed"), "Rebinding restrictions enforced");

        var many = Enumerable.Range(0, 1000).Select(i => Binding("Action" + i)).Append(game).ToList();
        plan = new Planner(many, true, true);
        Check(plan.Changes.Count > 200 && plan.Changes.Count + plan.NoSpace.Count == 1000 &&
              plan.Changes.Values.Distinct().Count() == plan.Changes.Count &&
              !plan.Changes.Values.Contains(game.Current), "Exhausted pool leaves remaining actions unassigned");
        many.Reverse();
        var again = new Planner(many, true, true);
        Check(plan.Changes.SequenceEqual(again.Changes), "Registration order does not affect results");
        foreach (var item in many)
            if (plan.Changes.TryGetValue(item.Id, out var chord)) item.Current = chord;
        Check(new Planner(many, true, true).Changes.Count == 0, "Repeat run makes no additional changes");
        Console.WriteLine($"{plan.Changes.Count} unique assignments in stress scenario.");
    }
}
