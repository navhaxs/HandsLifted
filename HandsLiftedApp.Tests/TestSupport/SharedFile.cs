using System.IO;

namespace HandsLiftedApp.Tests.TestSupport;

internal static class SharedFile
{
    /// <summary>
    /// For polling a file that the code under test is about to write. A plain read throws while the file is being
    /// written, and locks the writer out (a library save that finds its file locked is not retried).
    /// </summary>
    public static string ReadAllText(string path)
    {
        using var reader = new StreamReader(
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }
}
