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
        private IReadOnlyList<PlanRecord> _plans = Array.Empty<PlanRecord>();

        public PortalSyncWindow() : this(new PortalSyncService())
        {
        }

        public PortalSyncWindow(PortalSyncService service)
        {
            _service = service;
            InitializeComponent();
            ServerBox.Text = service.State.ServerUrl;
            EmailBox.Text = service.State.Email;

            SignInButton.Click += async (_, _) => await Guard(SignIn);
            SignOutButton.Click += (_, _) => { _service.SignOut(); _plans = Array.Empty<PlanRecord>(); PlanList.ItemsSource = null; ShowState(); Say(""); };
            PullButton.Click += async (_, _) => await Guard(Pull);
            OpenPlanButton.Click += (_, _) => OpenSelectedPlan();
            PlanList.SelectionChanged += (_, _) => OpenPlanButton.IsEnabled = PlanList.SelectedIndex >= 0;
            Opened += async (_, _) => { if (await _service.TryResumeAsync()) { ShowState(); Say("Signed in again from last time."); } };
            ShowState();
        }

        private void ShowState()
        {
            var session = _service.Session;
            SignInPanel.IsVisible = session == null;
            SignedInPanel.IsVisible = session != null;
            WhoText.Text = session == null ? "" : $"Signed in as {session.Email}";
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

        private async System.Threading.Tasks.Task Pull()
        {
            Say("Pulling...");
            var report = await _service.PullAsync();
            _plans = report.Plans;
            PlanList.ItemsSource = _plans.Select(p => $"{p.Date:yyyy-MM-dd}  {p.Name}  ({p.Slots.Count} slots)").ToList();
            Say(report.Summary, string.Join(Environment.NewLine, report.Notes));
        }

        private void OpenSelectedPlan()
        {
            if (PlanList.SelectedIndex < 0 || PlanList.SelectedIndex >= _plans.Count) return;
            try
            {
                var result = _service.BuildPlaylist(_plans[PlanList.SelectedIndex]);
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
