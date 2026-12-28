using System;
using Colossal.Core;
using Colossal.PSI.Common;
using Game;
using Game.Input;
using Game.PSI;
using Game.SceneFlow;
using Game.UI.Localization;
using Game.UI.Menu;
using Unity.Entities;

namespace AutoKeybinder
{
    internal sealed class MenuConflicts
    {
        private const string FixId = "AutoKeybinder.Conflicts.Resolve";
        private const string ReviewId = "AutoKeybinder.Conflicts.Review";
        private readonly Preferences options;
        private InputManager input;
        private Guid queued;
        private (int Empty, int Conflicts) displayed;
        private bool inMenu => input != null && GameManager.instance.gameMode == GameMode.MainMenu;

        public MenuConflicts(Preferences options) => this.options = options;

        public void Enter()
        {
            if (input != null) return;
            input = InputManager.instance;
            input.EventActionsChanged += QueueRefresh;
            QueueRefresh();
        }

        public void Leave()
        {
            if (input != null) input.EventActionsChanged -= QueueRefresh;
            input = null;
            if (queued != Guid.Empty) MainThreadDispatcher.UnregisterUpdater(queued);
            queued = Guid.Empty;
            Clear();
        }

        // One batch can raise an event for every key. Wait until the input manager
        // has finished updating all actions before counting conflicts and updating UI.
        public void QueueRefresh()
        {
            if (input != null && queued == Guid.Empty)
                queued = MainThreadDispatcher.RegisterUpdater(Refresh);
        }

        private void Refresh()
        {
            queued = Guid.Empty;
            if (!inMenu) { Clear(); return; }
            options.Session.Refresh();
            Show();
        }

        private void Show(bool attempted = false)
        {
            int empty = options.Session.UnboundCount;
            int conflicts = options.Session.ConflictCount;
            if (empty + conflicts == 0) { Clear(); return; }
            if (!attempted && displayed == (empty, conflicts) &&
                NotificationSystem.Exist(FixId) && NotificationSystem.Exist(ReviewId)) return;

            string affected = $"{empty} unbound · {conflicts} in conflict";
            NotificationSystem.Push(FixId,
                title: LocalizedString.Value("Auto-fix all shortcuts"),
                text: LocalizedString.Value(affected + (attempted
                    ? ". Remaining keys need review." : ". Apply eligible fixes now.")),
                progressState: ProgressState.Warning, onClicked: Resolve);
            NotificationSystem.Push(ReviewId,
                title: LocalizedString.Value("Review shortcuts"),
                text: LocalizedString.Value($"Auto/Bulk Keybinder · {affected}"),
                progressState: ProgressState.Warning, onClicked: Review);
            displayed = (empty, conflicts);
        }

        private void Resolve()
        {
            if (!inMenu) return;
            options.Session.AutoFix();
            Show(attempted: true);
        }

        private void Review()
        {
            if (!inMenu) return;
            options.Session.Refresh(true);
            if (options.Session.ConflictCount + options.Session.UnboundCount == 0) { Clear(); return; }
            options.Search = "";
            options.Show = Preferences.View.NeedsAttention;
            options.Device = Preferences.Devices.Keyboard;
            World.DefaultGameObjectInjectionWorld?.GetOrCreateSystemManaged<OptionsUISystem>()
                ?.OpenPage(options.id, options.id + ".Library", isAdvanced: false);
        }

        private void Clear()
        {
            displayed = default;
            if (NotificationSystem.Exist(FixId)) NotificationSystem.Pop(FixId);
            if (NotificationSystem.Exist(ReviewId)) NotificationSystem.Pop(ReviewId);
        }
    }
}
