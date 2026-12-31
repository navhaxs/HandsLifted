using System;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Data.Models.Items;
using Serilog;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Data.Slides;

namespace HandsLiftedApp.Core
{
    internal class CreateItem
    {
        public static Item? OpenPresentationFile(string filePath, PlaylistInstance currentPlaylist)
        {
            Item? returnValue = CreatePresentationItem(filePath);

            if (returnValue != null)
            {
                return ItemInstanceFactory.ToItemInstance(returnValue, currentPlaylist);
            }
            // if (returnValue == null)

            // Dispatcher.UIThread.InvokeAsync(() =>
            // {
            //     // wait for UI to update...
            //     Dispatcher.UIThread.RunJobs();
            //     // and now we can jump to view
            //     var count = currentPlaylist.Items.Count;
            //     MessageBus.Current.SendMessage(new NavigateToItemMessage() { Index = count - 1 });
            // });

            return returnValue;
        }

        public static Item? CreatePresentationItem(string filePath)
        {
            if (filePath != null && filePath is string)
            {
                // DateTime now = DateTime.Now;
                string fileName = Path.GetFileName(filePath);

                // string targetDirectory = Path.Join(currentPlaylist
                //         .PlaylistWorkingDirectory,
                //     FilenameUtils.ReplaceInvalidChars(fileName) + "_" + now.ToString("yyyy-MM-dd-HH-mm-ss"));
                // Directory.CreateDirectory(targetDirectory);

                if (fileName.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".ppt", StringComparison.OrdinalIgnoreCase))
                {
                    PowerPointPresentationItem slidesGroup =
                        new PowerPointPresentationItem()
                            { Title = fileName, SourcePresentationFile = filePath };
                    // slidesGroup._Sync();
                    return slidesGroup;
                }
                else if (filePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    PDFSlidesGroupItem mediaGroupItem = new PDFSlidesGroupItem()
                        { Title = fileName, SourcePresentationFile = filePath };

                    // foreach (var convertedFilePath in Directory.GetFiles(targetDirectory)
                    //              .OrderBy(x => x, StringComparison.OrdinalIgnoreCase.WithNaturalSort()))
                    // {
                    //     mediaGroupItem.Items.Add(new MediaGroupItem.MediaItem()
                    //         { SourceMediaFilePath = convertedFilePath });
                    // }

                    // mediaGroupItem.GenerateSlides();
                    return mediaGroupItem;
                }

                Log.Error($"Unsupported file type: {filePath}");
            }

            return null;
        }

        public static Slide? GenerateMediaContentSlide(MediaGroupItem.GroupItem item,
            MediaGroupItem parentMediaGroupItem)
        {
            Slide? slide = null;
            if (item is MediaGroupItem.MediaItem mediaItem)
            {
                string? fullFilePath = mediaItem.SourceMediaFilePath;
                string? filename = fullFilePath?.ToLower();

                if (filename == null)
                {
                    return null;
                }
                else if (filename.EndsWith(".axaml"))
                {
                    slide = new CustomAxamlSlideInstance(mediaItem);
                }
                else if (Constants.SUPPORTED_VIDEO.Any(x => filename.EndsWith(x)))
                {
                    slide = new VideoSlideInstance(fullFilePath);
                }
                else
                {
                    slide = new ImageSlideInstance(fullFilePath);
                }
            }
            else if (item is MediaGroupItem.SlideItem slideItem)
            {
                slide = slideItem.SlideData;
            }

            // generated slides always carry their item's current hidden flag
            if (slide != null) slide.IsHidden = item.IsHidden;
            return slide;
        }

        public static Item? GenerateItem(string filePath)
        {
            // TODO important - refactor to:
            // 1. Create plain Item object
            // 2. (Callee) Convert plain Item object to "ItemInstance" - refactor this code from HandsLiftedDocXmlSerializer
            string filename = filePath;

            if (filePath.ToLower().EndsWith(".xml"))
            {
                try
                {
                    var rootElementName = PeekRootElementName(filePath);
                    Type? itemType = rootElementName switch
                    {
                        "Song" => typeof(SongItem),
                        "Scripture" => typeof(ScriptureItem),
                        "SlideBlock" => typeof(SlideBlockItem),
                        _ => null
                    };

                    if (itemType == null)
                    {
                        Log.Error("Unrecognized XML root element '{RootElementName}' in {FilePath}", rootElementName, filePath);
                        return null;
                    }

                    XmlSerializer serializer = new XmlSerializer(itemType);
                    using (FileStream stream = new FileStream(filePath, FileMode.Open))
                    {
                        return (Item)serializer.Deserialize(stream);
                    }
                }
                catch (Exception e)
                {
                    Log.Error(e, "Failed to parse XML as Item");
                    return null;
                }
            }
            else if (filePath.ToLower().EndsWith(".txt"))
            {
                return SongImporter.createSongItemFromTxtFile(filePath);
            }
            else if (Constants.SUPPORTED_VIDEO.Any(x => filename.ToLower().EndsWith(x)) ||
                     Constants.SUPPORTED_IMAGE.Any(x => filename.ToLower().EndsWith(x)))
            {
                string fileName = Path.GetFileName(filePath);
                var mediaGroupItem = new MediaGroupItem()
                    { Title = fileName };

                // foreach (var filePath in filePaths)
                // {
                //     if (filePath != null && filePath is string)
                //     {
                // DateTime now = DateTime.Now;
                // string folderName = Path.GetDirectoryName(filePath);
                mediaGroupItem.Items.Add(new MediaGroupItem.MediaItem()
                    { SourceMediaFilePath = filePath });
                //     }
                // }
                // mediaGroupItem.GenerateSlides();

                return mediaGroupItem;
                // return SongImporter.createSongItemFromTxtFile(filePath);
            }
            else if (Constants.SUPPORTED_PDF.Any(x => filename.EndsWith(x, StringComparison.OrdinalIgnoreCase)) ||
                     Constants.SUPPORTED_POWERPOINT.Any(x => filename.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
            {
                return CreatePresentationItem(filename);
            }

            return null;
        }

        private static string? PeekRootElementName(string filePath)
        {
            using var reader = XmlReader.Create(filePath);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    return reader.LocalName;
                }
            }
            return null;
        }
    }
}