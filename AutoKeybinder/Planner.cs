using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoKeybinder
{
    [Flags]
    internal enum Mods { None = 0, Ctrl = 1, Shift = 2, Alt = 4 }

    internal readonly struct Chord : IEquatable<Chord>
    {
        public readonly string Key, Control;
        public readonly Mods Mask;
        public Chord(string key, Mods mask)
        {
            Control = key ?? "";
            Key = Control.ToLowerInvariant();
            Mask = mask;
        }
        public bool Empty => string.IsNullOrEmpty(Key);
        public bool Equals(Chord other) => Key == other.Key && Mask == other.Mask;
        public override bool Equals(object obj) => obj is Chord other && Equals(other);
        public override int GetHashCode() => (Key?.GetHashCode() ?? 0) * 31 + (int)Mask;
        public override string ToString() => Empty ? "Unbound" :
            ((Mask & Mods.Ctrl) != 0 ? "Ctrl + " : "") +
            ((Mask & Mods.Alt) != 0 ? "Alt + " : "") +
            ((Mask & Mods.Shift) != 0 ? "Shift + " : "") + Key.ToUpperInvariant();
    }

    // The game identifies existing conflicts using action contexts. New shortcuts
    // are more conservative and reserve the chord across all contexts.
    internal sealed class Slot
    {
        public string Id, Hint, Label;
        public Chord Current;
        public bool Custom, AnyModifiers, ChangeKey, ChangeModifiers;
        public string[] Conflicts = Array.Empty<string>();
    }

    internal readonly struct Draft
    {
        public readonly Chord Before, Choice;
        public Draft(Chord before, Chord choice) { Before = before; Choice = choice; }
    }

    internal sealed class Planner
    {
        private const string Keys = "abcdefghijklmnopqrstuvwxyz1234567890";
        private static readonly Mods[] Masks =
        {
            Mods.Ctrl | Mods.Shift, Mods.Alt | Mods.Shift, Mods.Ctrl, Mods.Alt,
            Mods.Shift, Mods.Ctrl | Mods.Alt, Mods.Ctrl | Mods.Alt | Mods.Shift
        };
        private readonly HashSet<Chord> used = new();
        private readonly HashSet<string> wildcard = new();
        private readonly HashSet<string> usedKeys = new();
        public readonly Dictionary<string, Chord> Changes = new(StringComparer.Ordinal);
        public readonly HashSet<string> NoSpace = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Chord> Suggestions = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Problems = new(StringComparer.Ordinal);
        public int ReadyCount => Changes.Count - Problems.Count;
        public bool IsReady(string id) => Changes.ContainsKey(id) && !Problems.ContainsKey(id);
        internal delegate bool ConflictCheck(Slot a, Chord first, Slot b, Chord second);

        public Planner(IEnumerable<Slot> source, bool fill, bool resolve,
            IReadOnlyDictionary<string, Draft> drafts = null, ConflictCheck check = null)
            : this(source, fill, resolve, drafts, false, check) { }

        // Menu fixes fill empty keys and resolve conflicts, preserving staged edits.
        public static Planner AutoFix(IEnumerable<Slot> slots, IReadOnlyDictionary<string, Draft> drafts) =>
            new Planner(slots, true, true, drafts, true, null);

        private Planner(IEnumerable<Slot> source, bool fill, bool resolve,
            IReadOnlyDictionary<string, Draft> drafts, bool fromMenu, ConflictCheck check)
        {
            var slots = source.ToList();
            foreach (var slot in slots)
            {
                Reserve(slot.Current, slot.AnyModifiers);
                if (fromMenu && drafts.TryGetValue(slot.Id, out var draft))
                    Reserve(draft.Choice, slot.AnyModifiers);
            }

            // A conflict with a protected or unknown action always moves the mod.
            // Among editable actions keep custom assignments first, then stable IDs.
            var candidates = slots.Where(s => (s.ChangeKey || s.ChangeModifiers) &&
                (!fromMenu || !drafts.ContainsKey(s.Id)) &&
                (s.Current.Empty ? fill && s.ChangeKey : resolve && s.Conflicts.Length > 0))
                .OrderBy(s => s.Current.Empty).ThenByDescending(s => s.Custom)
                .ThenBy(s => s.Id, StringComparer.Ordinal).ToList();
            var pending = new HashSet<string>(candidates.Select(s => s.Id), StringComparer.Ordinal);
            foreach (var slot in candidates)
            {
                pending.Remove(slot.Id);
                if (!slot.Current.Empty && !slot.Conflicts.Any(id =>
                    !pending.Contains(id) && !Changes.ContainsKey(id))) continue;

                var next = FindFree(slot);
                if (next.Empty)
                    NoSpace.Add(slot.Id);
                else
                {
                    Changes.Add(slot.Id, next);
                    Reserve(next, slot.AnyModifiers);
                }
            }
            foreach (var change in Changes) Suggestions.Add(change.Key, change.Value);
            foreach (string id in NoSpace) Suggestions.Add(id, default);
            if (!fromMenu && drafts != null && drafts.Count > 0) Review(slots, drafts, check);
        }

        private Chord FindFree(Slot slot) => Choices(slot).FirstOrDefault(c =>
            !used.Contains(c) && !wildcard.Contains(c.Key) &&
            !(slot.AnyModifiers && usedKeys.Contains(c.Key)));

        // Manual choices use the owning actions' real contexts. Automatic picks
        // remain conservative. Never silently change a key the user selected.
        private void Review(List<Slot> slots, IReadOnlyDictionary<string, Draft> drafts, ConflictCheck check)
        {
            var rows = slots.Where(s => Suggestions.ContainsKey(s.Id)).ToDictionary(s => s.Id);
            bool Clashes(Slot a, Chord first, Slot b, Chord second) =>
                first.Key == second.Key && !first.Empty &&
                (check?.Invoke(a, first, b, second) ??
                 (a.AnyModifiers || b.AnyModifiers || first.Mask == second.Mask));

            foreach (var pair in drafts)
            {
                if (!rows.TryGetValue(pair.Key, out var row)) continue;
                var choice = pair.Value.Choice;
                if (choice.Empty) { Changes.Remove(row.Id); continue; }
                Changes[row.Id] = choice;
                if (!pair.Value.Before.Equals(row.Current))
                    Problems[row.Id] = "Current key changed. Pick again.";
                else if ((!row.ChangeKey && choice.Key != row.Current.Key) ||
                         (!row.ChangeModifiers && choice.Mask != row.Current.Mask))
                    Problems[row.Id] = "This mod locks part of the shortcut.";
                else
                {
                    var other = slots.FirstOrDefault(s => s.Id != row.Id && Clashes(row, choice, s, s.Current));
                    if (other != null) Problems[row.Id] = $"Already used by {other.Label ?? other.Id}.";
                    else if (choice.Equals(row.Current)) Problems[row.Id] = "This is already the current key.";
                }
            }

            var edits = Changes.Where(p => drafts.ContainsKey(p.Key) && !Problems.ContainsKey(p.Key)).ToList();
            foreach (var edit in edits)
            {
                var row = rows[edit.Key];
                var other = edits.FirstOrDefault(p => p.Key != edit.Key &&
                    Clashes(row, edit.Value, rows[p.Key], p.Value));
                if (other.Key != null)
                    Problems[row.Id] = $"Also selected for {rows[other.Key].Label ?? other.Key}.";
            }

            // Move only untouched proposals displaced by a valid edit.
            var displaced = Changes.Where(p => !drafts.ContainsKey(p.Key) && edits.Any(e =>
                !Problems.ContainsKey(e.Key) && Clashes(rows[e.Key], e.Value, rows[p.Key], p.Value)))
                .Select(p => p.Key).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (displaced.Length == 0) return;
            foreach (string id in displaced) Changes.Remove(id);
            used.Clear();
            usedKeys.Clear();
            wildcard.Clear();
            foreach (var slot in slots) Reserve(slot.Current, slot.AnyModifiers);
            foreach (var p in Changes) Reserve(p.Value, rows[p.Key].AnyModifiers);
            foreach (string id in displaced)
            {
                var next = FindFree(rows[id]);
                if (next.Empty) NoSpace.Add(id);
                else
                {
                    Changes[id] = next;
                    Reserve(next, rows[id].AnyModifiers);
                }
            }
        }

        private void Reserve(Chord chord, bool any)
        {
            if (chord.Empty) return;
            used.Add(chord);
            usedKeys.Add(chord.Key);
            if (any) wildcard.Add(chord.Key);
        }

        private static IEnumerable<Chord> Choices(Slot slot)
        {
            var masks = slot.ChangeModifiers ? Masks : new[] { slot.Current.Mask };
            // Prefer retaining the key and changing its modifiers for a clash.
            var keys = (slot.Current.Key + (slot.Hint ?? "").ToLowerInvariant() + Keys)
                .Where(c => Keys.IndexOf(c) >= 0).Distinct().ToArray();
            if (!slot.Current.Empty && (slot.Current.Key.Length == 1 || !slot.ChangeKey))
                foreach (var mask in masks)
                    if (Safe(slot.Current.Key, mask)) yield return new Chord(slot.Current.Key, mask);
            if (!slot.ChangeKey) yield break;
            foreach (var mask in masks)
                foreach (char key in keys)
                    if (Safe(key.ToString(), mask)) yield return new Chord(key.ToString(), mask);
        }

        private static bool Safe(string key, Mods mask)
        {
            // Avoid OS navigation, close and common overlay shortcuts.
            if (key.Length != 1 || Keys.IndexOf(key[0]) < 0) return false;
            return !(mask == Mods.Alt && (key == "z" || key == "r")) &&
                   !(mask == Mods.Ctrl && (key == "w" || key == "q")) &&
                   !(mask == (Mods.Ctrl | Mods.Shift) && key == "q");
        }
    }
}
