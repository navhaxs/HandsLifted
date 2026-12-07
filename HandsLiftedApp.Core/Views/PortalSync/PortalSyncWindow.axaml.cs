using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.PortalSync;
using HandsLiftedApp.Portal;
using ReactiveUI;
using Serilog;

namespace HandsLiftedApp.Core.Views.PortalSync
{
    /// <summary>Sign in to the portal, pull its songs / themes / plans, and open a plan as a playlist. Code-behind on purpose:
    /// it is one small dialog with no state beyond <see cref="PortalSyncService"/>.</summary>
    public partial class PortalSyncWindow : Window
    {
        private readonly PortalSyncService _service;
        private string _shownPlans = "";
        private string _shownConflicts = "";

        public PortalSyncWindow() : this(Globals.Instance.PortalSync)
        {
        }

        public PortalSyncWindow(PortalSyncService service)
        {
            _service = service;
            InitializeComponent();
            ServerBox.Text = service.State.ServerUrl;
            EmailBox.Text = service.State.Email;

            SignInButton.Click += async (_, _) => await Guard(SignIn);
            SignOutButton.Click += (_, _) => { _service.SignOut(); PushList.ItemsSource = null; ShowState(); Say(""); };
            PullButton.Click += async (_, _) => await Guard(() => Pull());
            PullAllButton.Click += async (_, _) => await Guard(() => Pull(true));
            OpenPlanButton.Click += (_, _) => OpenSelectedPlan();
            PlanList.SelectionChanged += (_, _) => OpenPlanButton.IsEnabled = PlanList.SelectedIndex >= 0;
            FindPushButton.Click += async (_, _) => await Guard(FindPush);
            PushButton.Click += async (_, _) => await Guard(Push);
            PushList.SelectionChanged += (_, _) => PushButton.IsEnabled = PushList.SelectedItems?.Count > 0;
            ConflictList.SelectionChanged += (_, _) => UpdateConflictButtons();
            KeepMineButton.Click += async (_, _) => await Guard(KeepMine);
            KeepPortalsButton.Click += (_, _) => KeepPortals();
            MergePartsButton.Click += async (_, _) => await Guard(MergeParts);
            Opened += async (_, _) => { if (await _service.TryResumeAsync()) { ShowState(); Say("Signed in again from last time."); } };

            AutoPullBox.IsChecked = service.State.AutoPull;
            AutoPullBox.IsCheckedChanged += (_, _) => _service.SetAutoPull(AutoPullBox.IsChecked == true);
            _service.Changed += RefreshFromService;
            var live = Globals.Instance.PortalLive;
            if (live != null) live.StatusChanged += ShowLiveStatus;
            Closed += (_, _) =>
            {
                _service.Changed -= RefreshFromService;
                if (live != null) live.StatusChanged -= ShowLiveStatus;
            };
            ShowState();
            RefreshFromService();
            ShowLiveStatus();
        }

        private void ShowLiveStatus() => LiveStatusText.Text = Globals.Instance.PortalLive?.Status ?? "";

        /// <summary>The plans, the conflicts and the last-synced time live in the service (a background pull can change them while
        /// this window is open). A list is only rebuilt when it really changed, so a choice being made is not wiped by a quiet
        /// background check.</summary>
        private void RefreshFromService()
        {
            var plans = _service.Plans.Select(p => $"{p.Date:yyyy-MM-dd}  {p.Name}  ({p.Slots.Count} slots)").ToList();
            var plansKey = string.Join("|", plans);
            if (plansKey != _shownPlans)
            {
                _shownPlans = plansKey;
                PlanList.ItemsSource = plans;
            }

            var conflicts = _service.Conflicts.ToList();
            var conflictsKey = string.Join("|", conflicts.Select(c => $"{c.Id}:{c.Server.Meta.Version}"));
            if (conflictsKey != _shownConflicts)
            {
                _shownConflicts = conflictsKey;
                ConflictList.ItemsSource = conflicts;
                ConflictPanel.IsVisible = conflicts.Count > 0;
                UpdateConflictButtons();
            }

            LastSyncText.Text = _service.LastSynced is { } t ? $"Last pulled from the portal at {t:HH:mm}." : "";
        }

        private void ShowState()
        {
            var session = _service.Session;
            SignInPanel.IsVisible = session == null;
            SignedInPanel.IsVisible = session != null;
            WhoText.Text = session == null ? "" : $"Signed in as {session.Email} ({session.Role})";
            PushPanel.IsVisible = session?.CanEditLibrary == true;
        }

        private void Say(string text, string notes = "")
        {
            StatusText.Text = text;
            NotesText.Text = notes;
        }

        private async System.Threading.Tasks.Task Guard(Func<System.Threading.Tasks.Task> action)
        {
            try
            {
                await action();
            }
            catch (PortalException ex)
            {
                Say(ex.Message);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "PortalSync failed");
                Say("Something went wrong: " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task SignIn()
        {
            Say("Signing in...");
            await _service.SignInAsync(ServerBox.Text ?? "", EmailBox.Text ?? "", PasswordBox.Text ?? "");
            PasswordBox.Text = "";
            ShowState();
            await Pull();
        }

        private async System.Threading.Tasks.Task Pull(bool full = false)
        {
            Say(full ? "Pulling everything..." : "Pulling...");
            var report = await _service.PullAsync(full); // the service updates the plan and conflict lists; this window follows
            Say(report.Summary, string.Join(Environment.NewLine, report.Notes));
        }

        private PortalConflict? SelectedConflict =>
            ConflictList.SelectedIndex >= 0 && ConflictList.SelectedIndex < _service.Conflicts.Count ? _service.Conflicts[ConflictList.SelectedIndex] : null;

        private readonly Dictionary<string, MergeSide> _partChoices = new();

        /// <summary>One row per part both sides changed: the part's name and a Mine / Portal's choice (mine to begin with).</summary>
        private void ShowParts()
        {
            _partChoices.Clear();
            PartsList.Children.Clear();
            var parts = SelectedConflict?.Parts ?? Array.Empty<PartConflict>();
            PartsPanel.IsVisible = parts.Count > 0;
            foreach (var part in parts)
            {
                _partChoices[part.Key] = MergeSide.Mine;
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(new TextBlock { Text = part.Label, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
                row.Children.Add(Choice(part, MergeSide.Mine, "Mine: " + Shorten(part.Mine), true));
                row.Children.Add(Choice(part, MergeSide.Theirs, "Portal's: " + Shorten(part.Theirs), false));
                PartsList.Children.Add(row);
            }
        }

        private RadioButton Choice(PartConflict part, MergeSide side, string text, bool isChecked)
        {
            var radio = new RadioButton { GroupName = "part-" + part.Key, IsChecked = isChecked, Content = new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap } };
            radio.IsCheckedChanged += (_, _) => { if (radio.IsChecked == true) _partChoices[part.Key] = side; };
            return radio;
        }

        private static string Shorten(string text) =>
            string.Join(" ", (text.Length > 200 ? text[..200] + "..." : text).Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None));

        private async System.Threading.Tasks.Task MergeParts()
        {
            if (SelectedConflict is not { } conflict || conflict.Parts.Count == 0) return;
            Say($"Merging \"{conflict.LocalName}\"...");
            var report = await _service.ResolvePartsAsync(conflict, new Dictionary<string, MergeSide>(_partChoices));
            _service.RemoveConflict(conflict.Id);
            _service.MergeConflicts(report.Conflicts);
            var problem = report.Notes.Count > 0 || report.Conflicts.Count > 0;
            Say(report.Accepted > 0 ? $"Merged \"{conflict.LocalName}\" and sent it to the portal."
                    : problem ? report.Summary
                    : $"Merged \"{conflict.LocalName}\". It now matches the portal, so there is nothing to send.",
                string.Join(Environment.NewLine, report.Notes.Concat(report.Merges)));
        }

        private void UpdateConflictButtons()
        {
            ShowParts();
            KeepPortalsButton.IsEnabled = SelectedConflict != null;
            KeepMineButton.IsEnabled = SelectedConflict != null && _service.Session?.CanEditLibrary == true;
        }

        private async System.Threading.Tasks.Task KeepMine()
        {
            if (SelectedConflict is not { } conflict) return;
            Say($"Sending your copy of \"{conflict.LocalName}\"...");
            var report = await _service.KeepMineAsync(conflict);
            _service.RemoveConflict(conflict.Id);
            _service.MergeConflicts(report.Conflicts); // refused again: the portal copy changed once more; its newest copy replaces the old one
            Say(report.Accepted > 0 ? $"Kept yours: \"{conflict.LocalName}\" is now the portal's copy." : report.Summary,
                string.Join(Environment.NewLine, report.Notes));
        }

        private void KeepPortals()
        {
            if (SelectedConflict is not { } conflict) return;
            try
            {
                var backup = _service.KeepPortalsCopy(conflict);
                _service.RemoveConflict(conflict.Id);
                Say(backup == null
                        ? $"\"{conflict.LocalName}\" is no longer on this computer; nothing was replaced."
                        : $"Kept the portal's copy of \"{conflict.LocalName}\".",
                    backup == null ? "" : $"Your previous copy is saved at {backup}");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "PortalSync: could not keep the portal's copy");
                Say("Nothing was changed: " + ex.Message);
            }
        }

        private System.Threading.Tasks.Task FindPush()
        {
            var candidates = _service.FindPushCandidates();
            PushList.ItemsSource = candidates;
            PushList.SelectedItems?.Clear();
            foreach (var c in candidates.Where(c => !c.IsNew)) PushList.SelectedItems?.Add(c); // edited here: ticked; new here: your call
            Say(candidates.Count == 0
                ? "Nothing to send: everything here matches the portal."
                : $"{candidates.Count} to consider. Edited ones are ticked; songs and themes new on this computer are not, tick the ones you want on the portal.");
            return System.Threading.Tasks.Task.CompletedTask;
        }

        private async System.Threading.Tasks.Task Push()
        {
            var chosen = (PushList.SelectedItems ?? new System.Collections.ArrayList()).OfType<PushCandidate>().ToList();
            if (chosen.Count == 0) return;
            Say($"Sending {chosen.Count}...");
            var report = await _service.PushAsync(chosen);
            PushList.ItemsSource = _service.FindPushCandidates();
            _service.MergeConflicts(report.Conflicts);
            Say(report.Summary, string.Join(Environment.NewLine, report.Notes.Concat(report.Merges)));
        }

        private void OpenSelectedPlan()
        {
            if (PlanList.SelectedIndex < 0 || PlanList.SelectedIndex >= _service.Plans.Count) return;
            try
            {
                var result = _service.BuildPlaylist(_service.Plans[PlanList.SelectedIndex]);
                var notes = result.Issues.Select(i => $"- {(string.IsNullOrWhiteSpace(i.Title) ? "(untitled slot)" : i.Title)}: {i.Reason}");
                Say($"Opening playlist with {result.ItemCount} items.", string.Join(Environment.NewLine, notes));
                MessageBus.Current.SendMessage(new LoadPlaylistAction { FilePath = result.FilePath });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "PortalSync: could not build the playlist");
                Say("Could not build the playlist: " + ex.Message);
            }
        }
    }
}
