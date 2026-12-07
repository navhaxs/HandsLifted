using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Serilog;

namespace HandsLiftedApp.Core.PortalSync
{
    /// <summary>What was last applied from the server for one record: its version, and a hash of the local copy right after
    /// applying it. A later pull compares the local copy's hash with this one to tell "edited here since" from "untouched".</summary>
    public sealed class AppliedRecord
    {
        public int Version { get; set; }
        public string Hash { get; set; } = "";

        /// <summary>The portal record (JSON) this computer last agreed on with the server: the common starting point for a
        /// three-way merge. Null for records synced before merging existed: those can only conflict as a whole.</summary>
        public string? Base { get; set; }
    }

    /// <summary>
    /// The desktop's memory of the portal: where the server is, who signed in (the token, never the password), and what has been
    /// applied. Kept in the app data folder as JSON. The token is stored as plain text, like the rest of the user's config, so
    /// anyone with access to the profile folder can act as that portal user until the token expires.
    /// </summary>
    public sealed class PortalSyncState
    {
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        public string ServerUrl { get; set; } = "";
        public string Email { get; set; } = "";
        public string Token { get; set; } = "";
        public DateTimeOffset? LastPull { get; set; }

        /// <summary>Pull in the background once a minute (paused while the projector is on). Off until the person ticks it:
        /// library files change on their own otherwise.</summary>
        public bool AutoPull { get; set; }

        /// <summary>This computer's Google Drive folder (the Drive for desktop mount, e.g. <c>G:\My Drive\Church</c>). Drive files in
        /// songs and themes are found by their path under it. Empty = not set: those files draw as missing.</summary>
        public string DriveRoot { get; set; } = "";
        public Dictionary<Guid, AppliedRecord> Applied { get; set; } = new();

        public static PortalSyncState Load(string path)
        {
            try
            {
                if (File.Exists(path))
                    return JsonSerializer.Deserialize<PortalSyncState>(File.ReadAllText(path), Options) ?? new PortalSyncState();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "PortalSync: could not read {Path}; starting with no sync history", path);
            }

            return new PortalSyncState();
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, path, overwrite: true);
        }
    }
}
