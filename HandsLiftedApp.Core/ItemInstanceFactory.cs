using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models;
using HandsLiftedApp.Data.Models.Items;
using Serilog;

namespace HandsLiftedApp.Core
{
    public static class ItemInstanceFactory
    {
        public static Item ToItemInstance(Item deserializedItem, PlaylistInstance? playlist)
        {
            var playlistDirectoryPath = playlist?.PlaylistWorkingDirectory;
            var mediaLibraryPath = Globals.Instance.AppPreferences?.MediaLibraryPath;
            if (deserializedItem is LogoItem i)
            {
                return new LogoItemInstance(playlist)
                {
                    UUID = i.UUID,
                    Title = i.Title,
                    SlideTransitionDurationMs = i.SlideTransitionDurationMs
                };
            }
            else if (deserializedItem is SongItemReference songReference)
            {
                var instance = new SongItemInstance(playlist)
                {
                    UUID = songReference.UUID,
                    SongId = songReference.SongId,
                    SlideTransitionDurationMs = songReference.SlideTransitionDurationMs,
                    MotionBackgroundVideoOverride = RelativeFilePathResolver.ToAbsoluteMediaPath(
                        mediaLibraryPath, playlistDirectoryPath, songReference.MotionBackgroundVideoOverridePath)
                };
                if (instance.IsMissing)
                {
                    Log.Warning("Song reference unresolved: SongId={SongId} PlaylistItemUuid={ItemUuid} IndexedSongs={Count}",
                        songReference.SongId, songReference.UUID, Globals.Instance.SongLibraryIndex.Count);
                }
                instance.RaiseForwardedPropertiesChanged();
                return instance;
            }
            else if (deserializedItem is SongItem songItem)
            {
                // Either a freshly-parsed library file (add-from-library flow — CreateItem.GenerateItem
                // just deserialized it) or legacy inline playlist content (old-format playlist file,
                // pre-dating SongItemReference). Both cases: if this UUID isn't already known to the
                // shared index, this object is the best available content for it — import it so the
                // reference resolves. If it's already known (the common add-from-library case, since
                // SongLibrary's scan already registered it), leave the existing cached entry alone
                // rather than overwriting it with what may be a stale re-parse.
                if (Globals.Instance.SongLibraryIndex.Resolve(songItem.UUID) == null)
                {
                    var libraryDirectory = playlistDirectoryPath ?? Path.GetTempPath();
                    Globals.Instance.SongLibraryIndex.ImportAndCache(songItem, libraryDirectory);
                }

                // A fresh playlist item — gets its own Item-constructor-assigned UUID (playlist-item
                // identity), distinct from SongId (which song it points at). Do NOT copy songItem.UUID
                // onto this instance's UUID: that would make this playlist item's own identity equal to
                // the song's identity, reintroducing UUID/SongId ambiguity for slide navigation.
                var instance = new SongItemInstance(playlist)
                {
                    SongId = songItem.UUID,
                    SlideTransitionDurationMs = songItem.SlideTransitionDurationMs
                };
                instance.RaiseForwardedPropertiesChanged();
                return instance;
            }
            else if (deserializedItem is SlideBlockReference blockReference)
            {
                var instance = new SlideBlockItemInstance(playlist)
                {
                    UUID = blockReference.UUID,
                    SlideBlockId = blockReference.SlideBlockId,
                    SlideTransitionDurationMs = blockReference.SlideTransitionDurationMs
                };
                if (instance.IsMissing)
                {
                    Log.Warning("Slide block reference unresolved: SlideBlockId={SlideBlockId} PlaylistItemUuid={ItemUuid} IndexedBlocks={Count}",
                        blockReference.SlideBlockId, blockReference.UUID, Globals.Instance.SlideBlockIndex.Count);
                }
                return instance;
            }
            else if (deserializedItem is SlideBlockItem slideBlockItem)
            {
                // A freshly-parsed library file (add-from-library: CreateItem.GenerateItem just read it). Must come
                // before the MediaGroupItem arm below: a block is never built as an ordinary media group. If the
                // library scan has not registered this block, this object is the best content for it, so import it.
                if (Globals.Instance.SlideBlockIndex.Resolve(slideBlockItem.UUID) == null)
                {
                    // Into a slide block library when one is configured, so the block is listed and still resolves
                    // after a restart (the playlist stores only its id). Else beside the playlist, as a last resort.
                    var blockLibrary = Globals.Instance.MainViewModel?.LibraryViewModel?.Libraries
                        ?.OfType<SlideBlockLibrary>().FirstOrDefault();
                    if (blockLibrary != null) blockLibrary.CreateFile(slideBlockItem);
                    else
                        Globals.Instance.SlideBlockIndex.ImportAndCache(slideBlockItem,
                            playlistDirectoryPath ?? Path.GetTempPath());
                }

                // A fresh playlist item with its own identity (see the SongItem arm above). The fade starts at
                // the block's own default, then belongs to this playlist item.
                return new SlideBlockItemInstance(playlist)
                {
                    SlideBlockId = slideBlockItem.UUID,
                    SlideTransitionDurationMs = slideBlockItem.SlideTransitionDurationMs
                };
            }
            else if (deserializedItem is ScriptureItem scriptureItem)
            {
                var scripture = new ScriptureItemInstance(playlist)
                {
                    UUID = scriptureItem.UUID,
                    Title = scriptureItem.Title,
                    Translation = scriptureItem.Translation,
                    Book = scriptureItem.Book,
                    StartChapter = scriptureItem.StartChapter,
                    StartVerse = scriptureItem.StartVerse,
                    EndChapter = scriptureItem.EndChapter,
                    EndVerse = scriptureItem.EndVerse,
                    Design = scriptureItem.Design,
                    SlideTransitionDurationMs = scriptureItem.SlideTransitionDurationMs
                };
                // Fire-and-forget: GenerateSlidesAsync reads USX from local disk and
                // this factory method is synchronous. Slides populate reactively
                // once the read completes; ToItemInstance's other branches are
                // similarly inconsistent about invoking their own GenerateSlides
                // (e.g. SongItem's is commented out at the time of writing).
                _ = scripture.GenerateSlidesAsync().ContinueWith(
                    t => Log.Error(t.Exception, "Failed to generate scripture slides for {Title}", scripture.Title),
                    TaskContinuationOptions.OnlyOnFaulted);
                return scripture;
            }
            else if (deserializedItem is PowerPointPresentationItem powerPointPresentationItem)
            {
                var g = new PowerPointPresentationItemInstance(playlist)
                {
                    UUID = powerPointPresentationItem.UUID,
                    Title = powerPointPresentationItem.Title,
                    Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(powerPointPresentationItem.Items
                        .Select(item =>
                        {
                            if (item is MediaGroupItem.MediaItem mediaItem)
                            {
                                // TODO deep copy
                                var newMediaItem = new MediaGroupItem.MediaItem()
                                    { SourceMediaFilePath = mediaItem.SourceMediaFilePath, Meta = mediaItem.Meta };
                                if (newMediaItem.SourceMediaFilePath != null)
                                {
                                    newMediaItem.SourceMediaFilePath =
                                        RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                                            playlistDirectoryPath, mediaItem.SourceMediaFilePath);
                                }

                                return newMediaItem;
                            }

                            return item;
                        }).ToList()),
                    HiddenSlideKeys = powerPointPresentationItem.HiddenSlideKeys.ToList(),
                    AutoAdvanceTimer = powerPointPresentationItem.AutoAdvanceTimer,
                    SourcePresentationFile = RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                        playlistDirectoryPath, powerPointPresentationItem.SourcePresentationFile),
                    SourceSlidesExportDirectory = RelativeFilePathResolver.ToAbsolutePath(playlistDirectoryPath,
                        powerPointPresentationItem.SourceSlidesExportDirectory),
                    SlideTransitionDurationMs = powerPointPresentationItem.SlideTransitionDurationMs
                };
                g.GenerateSlides();
                return g;
            }
            else if (deserializedItem is OnlineVideoItem onlineVideoItem)
            {
                var g = new OnlineVideoItemInstance(playlist)
                {
                    UUID = onlineVideoItem.UUID,
                    Title = onlineVideoItem.Title,
                    Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(onlineVideoItem.Items
                        .Select(item =>
                        {
                            if (item is MediaGroupItem.MediaItem mediaItem)
                            {
                                // TODO deep copy
                                var newMediaItem = new MediaGroupItem.MediaItem()
                                {
                                    SourceMediaFilePath = mediaItem.SourceMediaFilePath, Meta = mediaItem.Meta,
                                    IsHidden = mediaItem.IsHidden
                                };
                                if (newMediaItem.SourceMediaFilePath != null)
                                {
                                    newMediaItem.SourceMediaFilePath =
                                        RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                                            playlistDirectoryPath, mediaItem.SourceMediaFilePath);
                                }

                                return newMediaItem;
                            }

                            return item;
                        }).ToList()),
                    AutoAdvanceTimer = onlineVideoItem.AutoAdvanceTimer,
                    SourceVideoUrl = onlineVideoItem.SourceVideoUrl,
                    SlideTransitionDurationMs = onlineVideoItem.SlideTransitionDurationMs
                };
                g.GenerateSlides();
                return g;
            }
            else if (deserializedItem is PDFSlidesGroupItem pdfSlidesGroupItem)
            {
                var g = new PDFSlidesGroupItemInstance(playlist)
                {
                    UUID = pdfSlidesGroupItem.UUID,
                    Title = pdfSlidesGroupItem.Title,
                    Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(pdfSlidesGroupItem.Items
                        .Select(item =>
                        {
                            if (item is MediaGroupItem.MediaItem mediaItem)
                            {
                                // TODO deep copy
                                var newMediaItem = new MediaGroupItem.MediaItem()
                                    { SourceMediaFilePath = mediaItem.SourceMediaFilePath, Meta = mediaItem.Meta };
                                if (newMediaItem.SourceMediaFilePath != null)
                                {
                                    newMediaItem.SourceMediaFilePath =
                                        RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                                            playlistDirectoryPath, mediaItem.SourceMediaFilePath);
                                }

                                return newMediaItem;
                            }

                            return item;
                        }).ToList()),
                    HiddenSlideKeys = pdfSlidesGroupItem.HiddenSlideKeys.ToList(),
                    AutoAdvanceTimer = pdfSlidesGroupItem.AutoAdvanceTimer,
                    SourcePresentationFile = RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                        playlistDirectoryPath, pdfSlidesGroupItem.SourcePresentationFile),
                    SourceSlidesExportDirectory = RelativeFilePathResolver.ToAbsolutePath(playlistDirectoryPath,
                        pdfSlidesGroupItem.SourceSlidesExportDirectory),
                    SlideTransitionDurationMs = pdfSlidesGroupItem.SlideTransitionDurationMs
                };
                g.GenerateSlides();
                return g;
            }
            else if (deserializedItem is GoogleSlidesGroupItem googleSlidesGroupItem)
            {
                var g = new GoogleSlidesGroupItemInstance(playlist)
                {
                    UUID = googleSlidesGroupItem.UUID,
                    Title = googleSlidesGroupItem.Title,
                    Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(googleSlidesGroupItem.Items
                        .Select(item =>
                        {
                            if (item is MediaGroupItem.MediaItem mediaItem)
                            {
                                // TODO deep copy
                                var newMediaItem = new MediaGroupItem.MediaItem()
                                    { SourceMediaFilePath = mediaItem.SourceMediaFilePath, Meta = mediaItem.Meta };
                                if (newMediaItem.SourceMediaFilePath != null)
                                {
                                    newMediaItem.SourceMediaFilePath =
                                        RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                                            playlistDirectoryPath, mediaItem.SourceMediaFilePath);
                                }

                                return newMediaItem;
                            }

                            return item;
                        }).ToList()),
                    HiddenSlideKeys = googleSlidesGroupItem.HiddenSlideKeys.ToList(),
                    AutoAdvanceTimer = googleSlidesGroupItem.AutoAdvanceTimer,
                    SourceGooglePresentationId = googleSlidesGroupItem.SourceGooglePresentationId,
                    SourceSlidesExportDirectory = RelativeFilePathResolver.ToAbsolutePath(playlistDirectoryPath,
                        googleSlidesGroupItem.SourceSlidesExportDirectory),
                    SlideTransitionDurationMs = googleSlidesGroupItem.SlideTransitionDurationMs
                };
                g.GenerateSlides();
                return g;
            }
            else if (deserializedItem is MediaGroupItem mediaGroupItem)
            {
                var g = new MediaGroupItemInstance(playlist)
                {
                    UUID = mediaGroupItem.UUID,
                    Title = mediaGroupItem.Title,
                    Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(mediaGroupItem.Items.Select(item =>
                    {
                        if (item is MediaGroupItem.MediaItem mediaItem)
                        {
                            // TODO deep copy
                            var newMediaItem = new MediaGroupItem.MediaItem()
                            {
                                SourceMediaFilePath = mediaItem.SourceMediaFilePath, Meta = mediaItem.Meta,
                                IsHidden = mediaItem.IsHidden
                            };
                            if (newMediaItem.SourceMediaFilePath != null)
                            {
                                newMediaItem.SourceMediaFilePath =
                                    RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath,
                                        playlistDirectoryPath, mediaItem.SourceMediaFilePath);
                            }

                            return newMediaItem;
                        }

                        return item;
                    }).ToList()),
                    AutoAdvanceTimer = mediaGroupItem.AutoAdvanceTimer,
                    SlideTransitionDurationMs = mediaGroupItem.SlideTransitionDurationMs
                };
                g.GenerateSlides();
                return g;
            }
            else
            {
                return deserializedItem;
            }
        }
    }
}