using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HandsLiftedApp.Core.Services
{
    /// <summary>A dialog to show the user.</summary>
    public sealed record StartupWarning(string Title, string Message);

    /// <summary>One feature that failed to initialise. <paramref name="Key"/> de-duplicates repeat reports.</summary>
    public sealed record StartupIssue(string Key, string Title, string Message);

    /// <summary>
    /// Collects native/init failures (missing DLLs, libmpv, NDI, licence, helper processes) so the user
    /// hears about all of them in one dialog instead of only finding out when a feature silently does nothing.
    /// Issues reported during startup are shown together once the main window is up; one reported later
    /// (e.g. NDI, created when the projector opens) raises <see cref="Reported"/> so it can be shown then.
    /// Thread-safe: reports can come from worker threads.
    /// </summary>
    public static class StartupIssues
    {
        /// <summary>Key of the combined missing-DLL issue; other native-load failures skip themselves when it is present.</summary>
        public const string MissingFilesKey = "native-files";

        private static readonly object Gate = new();
        private static readonly List<StartupIssue> All = new();
        private static int _shownCount;

        /// <summary>Raised (on the reporting thread) after a new issue is recorded.</summary>
        public static event Action<StartupIssue>? Reported;

        /// <summary>Records an issue. Returns false (and raises nothing) when one with the same key exists.</summary>
        public static bool Report(string key, string title, string message)
        {
            var issue = new StartupIssue(key, title, message);
            lock (Gate)
            {
                if (All.Any(i => i.Key == key)) return false;
                All.Add(issue);
            }
            Reported?.Invoke(issue);
            return true;
        }

        public static bool Has(string key)
        {
            lock (Gate) return All.Any(i => i.Key == key);
        }

        /// <summary>The issues not yet handed out, marked as shown. Empty when there is nothing new.</summary>
        public static IReadOnlyList<StartupIssue> TakeUnshown()
        {
            lock (Gate)
            {
                var fresh = All.Skip(_shownCount).ToList();
                _shownCount = All.Count;
                return fresh;
            }
        }

        /// <summary>Test seam: forget everything.</summary>
        public static void Reset()
        {
            lock (Gate)
            {
                All.Clear();
                _shownCount = 0;
            }
        }

        /// <summary>Null for no issues; the issue's own text for one; a combined list for several.</summary>
        public static StartupWarning? BuildWarning(IReadOnlyList<StartupIssue> issues)
        {
            if (issues.Count == 0) return null;
            if (issues.Count == 1) return new StartupWarning(issues[0].Title, issues[0].Message);

            var sb = new StringBuilder();
            sb.Append(issues.Count).Append(" parts of the app failed to start:\n");
            foreach (var i in issues)
                sb.Append("\n• ").Append(i.Title).Append('\n').Append(i.Message).Append('\n');
            return new StartupWarning("Some features are unavailable", sb.ToString().TrimEnd());
        }
    }
}
