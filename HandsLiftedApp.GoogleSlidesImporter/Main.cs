using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Slides.v1;
using Google.Apis.Slides.v1.Data;
using Google.Apis.Util;
using Google.Apis.Util.Store;
using Serilog;
using System.Diagnostics;
using System.Linq;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using static Google.Apis.Drive.v3.FilesResource;

namespace HandsLiftedApp.Importer.GoogleSlides
{
    public class Main
    {
        public static readonly string[] Scopes = { SlidesService.Scope.PresentationsReadonly, DriveService.Scope.DriveFile, DriveService.Scope.DriveReadonly };
        static string ApplicationName = "Google Slides API .NET Quickstart";

        static string PDF_MIME_TYPE = "application/pdf";


        private static readonly object syncSlidesLock = new object();

        public static ImportStats RunGoogleSlidesImportTask(IProgress<ImportStats>? progress, GoogleSlidesPresentationImporter task, string clientId, string clientSecret)
        {
            Log.Information($"Running Google Slides import for {task}");
            ImportStats stats = new ImportStats() { Task = task };
            lock (syncSlidesLock)
            {
                try
                {
                                       
                    string credPath = GoogleTokenStorePath.Resolve();

                    // NOTE: deliberately not GoogleWebAuthorizationBroker.AuthorizeAsync here — when the
                    // stored token is missing/revoked, that call silently launches the interactive
                    // browser sign-in itself (no exception thrown), which bypasses the
                    // GoogleSlidesReauthWindow confirmation dialog entirely. Load/refresh the stored
                    // token non-interactively instead, and surface TokenExpiredImportException so the
                    // caller can show the dialog before any browser window opens.
                    var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
                    {
                        ClientSecrets = new ClientSecrets { ClientId = clientId, ClientSecret = clientSecret },
                        Scopes = Scopes,
                        DataStore = new FileDataStore(credPath, true)
                    });

                    TokenResponse storedToken = flow.LoadTokenAsync("user", CancellationToken.None).GetAwaiter().GetResult();
                    if (storedToken == null)
                    {
                        throw new TokenExpiredImportException();
                    }

                    UserCredential credential = new UserCredential(flow, "user", storedToken);

                    if (credential.Token.IsExpired(SystemClock.Default))
                    {
                        bool refreshed;
                        try
                        {
                            refreshed = credential.RefreshTokenAsync(CancellationToken.None).GetAwaiter().GetResult();
                        }
                        catch (TokenResponseException)
                        {
                            refreshed = false;
                        }

                        if (!refreshed)
                        {
                            throw new TokenExpiredImportException();
                        }
                    }

                    // Create Google Slides API service.
                    var service = new SlidesService(new BaseClientService.Initializer
                    {
                        HttpClientInitializer = credential,
                        ApplicationName = ApplicationName
                    });

                    // Define request parameters.
                    var regex = new Regex(@"[-\w]{25,}");
                    //String fileId = regex.Match("https://docs.google.com/presentation/d/1-EGlDIgKK8cnAD_L77JI_hFNL_RZqHPAkR-rvnezmz0/edit?usp=sharing").Value;
                    //String fileId = regex.Match("https://docs.google.com/presentation/d/1IiBBcLgvc9YprZTpv9CdDHgO1p358j71KXbZj347V58/edit#slide=id.p1").Value;
                    String fileId = regex.Match(task.GoogleSlidesPresentationId).Value;
                    PresentationsResource.GetRequest request = service.Presentations.Get(fileId);

                    Presentation presentation = request.Execute();

                    double progressPercentage = 10.0d;

                    stats.JobStatus = ImportStats.JobStatusEnum.Running;
                    stats.JobPercentage = progressPercentage;

                    if (progress != null)
                        progress.Report(stats);


                    var outputFileName = ReplaceInvalidChars(presentation.Title) + ".pdf";

                    //Result result = new Result()
                    //{
                    //    Title = presentation.Title,
                    //    OutputFileName = outputFileName,
                    //    OutputFullFilePath
                    //};
                    stats.Title = presentation.Title;
                    stats.OutputFileName = outputFileName;
                    stats.OutputFullFilePath = Path.Join(task.OutputDirectory, outputFileName);

                    IList<Page> slides = presentation.Slides;
                    stats.SlideObjectIds = slides.Select(s => s.ObjectId).ToList();
                    Console.WriteLine("The presentation contains {0} slides:", slides.Count);
                    for (var i = 0; i < slides.Count; i++)
                    {
                        var slide = slides[i];
                        Debug.Print($"Slide {i}: ObjectId={slide.ObjectId}"); // ids are returned in stats.SlideObjectIds so a re-sync can keep the live slide selection stable
                        Console.WriteLine("- Slide #{0} contains {1} elements.", i + 1, slide.PageElements?.Count);
                    }

                    progressPercentage = 30.0d;

                    stats.JobStatus = ImportStats.JobStatusEnum.Running;
                    stats.JobPercentage = progressPercentage;

                    if (progress != null)
                        progress.Report(stats);


                    var driveService = new DriveService(new BaseClientService.Initializer
                    {
                        HttpClientInitializer = credential,
                        ApplicationName = ApplicationName
                    });
                    ExportRequest response = driveService.Files.Export(fileId, PDF_MIME_TYPE);
                    using (var stream = new MemoryStream())
                    {
                        var d = response.DownloadWithStatus(stream);

                        if (d.Status == Google.Apis.Download.DownloadStatus.Failed)
                        {
                            Debug.Print(d.Exception.Message);
                            // Do not write an empty PDF over a good copy: surface the failure (the Google API
                            // exception, when there is one, is mapped to a friendly message above).
                            if (d.Exception is GoogleApiException) throw d.Exception;
                            throw new ImportFailureException("Could not download the presentation from Google.", d.Exception);
                        }

                        Directory.CreateDirectory(task.OutputDirectory);
                        using (FileStream file = new FileStream(stats.OutputFullFilePath, FileMode.Create, FileAccess.Write))
                        {
                            stream.Position = 0;
                            stream.CopyTo(file);
                            file.Flush();
                        }
                    }



                    progressPercentage = 90.0d;

                    stats.JobStatus = ImportStats.JobStatusEnum.Running;
                    stats.JobPercentage = progressPercentage;

                    if (progress != null)
                        progress.Report(stats);


                    return stats;
                }
                catch (ImportFailureException)
                {
                    throw;
                }
                catch (GoogleApiException e)
                {
                    Log.Warning(e, "[GoogleSlidesImport] GoogleApiException HttpStatusCode={HttpStatusCode}", e.HttpStatusCode);
                    if (e.HttpStatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        throw new TokenExpiredImportException();
                    }
                    // fails for pptx / non-native Slides files, among other precondition failures
                    string? apiMessage = e.Error?.Errors?.FirstOrDefault()?.Message ?? e.Error?.Message;
                    string friendly = e.HttpStatusCode switch
                    {
                        System.Net.HttpStatusCode.NotFound =>
                            "Google could not find this presentation. Check the link, and that it has not been deleted.",
                        System.Net.HttpStatusCode.Forbidden =>
                            "This Google account is not allowed to open this presentation. Ask the owner to share it with you.",
                        System.Net.HttpStatusCode.TooManyRequests =>
                            "Google is limiting requests right now. Wait a minute and try again.",
                        _ => string.IsNullOrWhiteSpace(apiMessage) ? "Google Slides import failed." : apiMessage,
                    };
                    throw new ImportFailureException(friendly, e);
                }
                catch (TokenResponseException e)
                {
                    Log.Warning(e, "[GoogleSlidesImport] TokenResponseException");
                    throw new TokenExpiredImportException();
                }
                catch (Exception e)
                {
                    Log.Warning(e, "[GoogleSlidesImport] Unhandled exception type {ExceptionType}", e.GetType().FullName);
                    throw ImportFailureException.FromException(e);
                }
            }
        }

        public class GoogleSlidesPresentationImporter
        {
            public string GoogleSlidesPresentationId { get; set; }
            public string OutputDirectory { get; set; }
        }

        public static string ReplaceInvalidChars(string filename)
        {
            return string.Join("_", filename.Split(Path.GetInvalidFileNameChars()));
        }

        public class ImportStats
        {
            public String Title;
            public String OutputFileName;
            public String OutputFullFilePath;

            /// <summary>Google's stable object id of each slide, in presentation order.</summary>
            public List<string> SlideObjectIds = new();

            public GoogleSlidesPresentationImporter Task { get; set; }
            public double JobPercentage { get; set; }

            public JobStatusEnum JobStatus { get; set; }

            public DateTime CompletionTime { get; set; }

            public string FileName { get; set; }

            public enum JobStatusEnum
            {
                Running,
                CompletionSuccess,
                CompletionFailure,
            }
        }
    }

}