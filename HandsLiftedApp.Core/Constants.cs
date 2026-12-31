using System;
using System.IO;

namespace HandsLiftedApp.Core
{
    internal static class Constants
    {
        // HANDSLIFTED_DATA_DIR redirects all app state (preferences, themes, libraries) elsewhere so
        // automated UI tests never touch the user's real %APPDATA%\HandsLifted. Must be set before
        // this type is first touched. A redirected profile is self-contained: whatever defaults to a
        // place outside APP_DATA_DIR must follow DATA_DIR_OVERRIDE instead.
        public static readonly string? DATA_DIR_OVERRIDE =
            Environment.GetEnvironmentVariable("HANDSLIFTED_DATA_DIR") is { Length: > 0 } overrideDir
                ? overrideDir
                : null;

        public static readonly string APP_DATA_DIR = DATA_DIR_OVERRIDE
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HandsLifted");

        public static readonly string APP_STATE_FILEPATH = Path.Combine(APP_DATA_DIR, "appstate.json");
        public static readonly string LIBRARY_CONFIG_FILEPATH = Path.Combine(APP_DATA_DIR, "library.yml");
        public static readonly string USER_CONFIG_FILEPATH = Path.Combine(APP_DATA_DIR, "HandsLiftedApp.UserConfig.json");
        public static readonly string LOGGING_CONFIG_FILEPATH = Path.Combine(APP_DATA_DIR, "logging.yml");
        public static readonly string SLIDE_THEMES_DIR = Path.Combine(APP_DATA_DIR, "SlideThemes");

        public static readonly string[] SUPPORTED_SONG = { "txt", "xml" };
        public static readonly string[] SUPPORTED_POWERPOINT = { "ppt", "pptx", "odp" };
        public static readonly string[] SUPPORTED_VIDEO = { "mp4", "flv", "mov", "mkv", "avi", "wmv", "webm" };
        public static readonly string[] SUPPORTED_IMAGE = { "bmp", "png", "jpg", "jpeg", "heic" };
        public static readonly string[] SUPPORTED_PDF = { "pdf" };
    }
}
