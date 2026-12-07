using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Portal;
using Serilog;

namespace HandsLiftedApp.Core.PortalSync
{
    /// <summary>What <see cref="PortalLiveSync"/> needs from the portal service (so the loop can be tested without a server).</summary>
    public interface ILivePullSource
    {
        bool SignedIn { get; }
        System.Collections.Generic.IReadOnlyList<PortalConflict> Conflicts { get; }
        Task<bool> TryResumeAsync(CancellationToken ct = default);
        Task<PullReport?> PullWhileAsync(Func<bool> proceed, CancellationToken ct = default);
    }

    /// <summary>
    /// Keeps this computer up to date with the portal in the background: once a minute (when the person turned it on) it pulls
    /// what changed and applies it, so a song fixed on the web on Friday is already here on Saturday. It only ever pulls: sending
    /// edits back stays an explicit choice. Safety rules, in order:
    /// <list type="bullet">
    /// <item>Nothing is fetched while the projector (or stage display) is on, and the check is made again right before the
    /// fetched changes are applied, because the projector may have come on while the request was out. A held pull changes
    /// nothing, so the next one covers the same ground.</item>
    /// <item>Only <see cref="PullReport"/> things happen that a manual pull would do: untouched records are replaced, clean merges are
    /// applied, real clashes are queued as conflicts for the person (never decided here).</item>
    /// <item>Offline or a server error is silent apart from the status text; the next tick tries again.</item>
    /// </list>
    /// UI thread only (it applies to UI-thread-only collections).
    /// </summary>
    public sealed class PortalLiveSync : IDisposable
    {
        public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(60);

        private readonly ILivePullSource _source;
        private readonly Func<bool> _enabled;
        private readonly Func<bool> _isLive;
        private readonly Action<string> _notify;
        private DispatcherTimer? _timer;
        private bool _busy;

        public PortalLiveSync(ILivePullSource source, Func<bool> enabled, Func<bool> isLive, Action<string> notify)
        {
            _source = source;
            _enabled = enabled;
            _isLive = isLive;
            _notify = notify;
        }

        /// <summary>One line for the Portal Sync window: when it last looked, or why it is waiting.</summary>
        public string Status { get; private set; } = "";

        public event Action? StatusChanged;

        public void Start(TimeSpan? interval = null)
        {
            if (_timer != null) return;
            _timer = new DispatcherTimer { Interval = interval ?? DefaultInterval };
            _timer.Tick += async (_, _) => await TickAsync();
            _timer.Start();
            DispatcherTimer.RunOnce(async () => await TickAsync(), TimeSpan.FromSeconds(15)); // soon after startup, not a minute later
        }

        public void Dispose()
        {
            _timer?.Stop();
            _timer = null;
        }

        /// <summary>One check. True when a pull ran and was applied.</summary>
        public async Task<bool> TickAsync()
        {
            if (_busy || !_enabled()) return false;
            _busy = true;
            try
            {
                if (_isLive()) { SetStatus("Paused while the projector is on."); return false; }
                if (!_source.SignedIn && !await _source.TryResumeAsync()) { SetStatus("Not signed in to the portal."); return false; }

                var known = _source.Conflicts.Select(c => c.Id).ToHashSet();
                var report = await _source.PullWhileAsync(() => !_isLive());
                if (report == null)
                {
                    SetStatus(_isLive() ? "Paused while the projector is on." : "Busy; will check again shortly.");
                    return false;
                }

                SetStatus($"Checked the portal at {DateTime.Now:HH:mm}.");
                // the overlap re-sees a recent record: tell the person only about conflicts that were not already waiting
                if (Describe(report, report.Conflicts.Count(c => !known.Contains(c.Id))) is { } text) _notify(text);
                return true;
            }
            catch (PortalException ex)
            {
                SetStatus("Could not reach the portal; will try again. " + ex.Message);
                return false;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "PortalSync: background pull failed");
                SetStatus("Background sync failed: " + ex.Message);
                return false;
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>The toast for a pull that changed something; null when there is nothing worth interrupting for.</summary>
        internal static string? Describe(PullReport r, int newConflicts)
        {
            var songs = r.SongsAdded + r.SongsUpdated;
            var themes = r.ThemesAdded + r.ThemesUpdated;
            var parts = new System.Collections.Generic.List<string>();
            if (songs > 0) parts.Add($"{songs} song{(songs == 1 ? "" : "s")}");
            if (themes > 0) parts.Add($"{themes} theme{(themes == 1 ? "" : "s")}");
            var text = parts.Count > 0 ? $"Portal: {string.Join(" and ", parts)} updated" : "";
            if (r.Merged > 0) text += (text.Length > 0 ? "; " : "Portal: ") + $"{r.Merged} merged with your changes";
            if (newConflicts > 0)
                text += (text.Length > 0 ? "; " : "Portal: ") + $"{newConflicts} need{(newConflicts == 1 ? "s" : "")} your decision (Portal Sync)";
            return text.Length == 0 ? null : text;
        }

        private void SetStatus(string text)
        {
            Status = text;
            StatusChanged?.Invoke();
        }
    }
}
