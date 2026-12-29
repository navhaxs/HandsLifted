namespace HandsLiftedApp.Importer.GoogleSlides
{
    /// <summary>
    /// The import failed. <see cref="Exception.Message"/> is always safe to show the user as is
    /// (the parameterless constructor used to leave .NET's "Exception of type ... was thrown." text).
    /// </summary>
    public class ImportFailureException : Exception
    {
        public const string DefaultMessage = "Could not import this Google Slides presentation. Check the log for details.";

        public ImportFailureException() : base(DefaultMessage)
        {
        }

        public ImportFailureException(string message) : base(string.IsNullOrWhiteSpace(message) ? DefaultMessage : message)
        {
        }

        public ImportFailureException(string message, Exception innerException)
            : base(string.IsNullOrWhiteSpace(message) ? DefaultMessage : message, innerException)
        {
        }

        /// <summary>Turns an unexpected exception into a short, user-readable failure.</summary>
        public static ImportFailureException FromException(Exception e)
        {
            string message = e switch
            {
                HttpRequestException or System.Net.Sockets.SocketException or TaskCanceledException or TimeoutException =>
                    "Could not reach Google. Check your internet connection and try again.",
                UnauthorizedAccessException or IOException =>
                    "Could not save the imported presentation to disk: " + e.Message,
                ArgumentException or UriFormatException =>
                    "This does not look like a valid Google Slides link.",
                _ => DefaultMessage,
            };
            return new ImportFailureException(message, e);
        }
    }

    public class TokenExpiredImportException : ImportFailureException
    {
        public TokenExpiredImportException() : base("Your Google sign-in has expired. Please sign in again.")
        {
        }
    }
}
