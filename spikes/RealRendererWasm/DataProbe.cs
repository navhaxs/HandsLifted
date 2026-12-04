using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using ReactiveUI.Builder;
using HandsLiftedApp.Data.Models;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Rendering.Builders;
using Newtonsoft.Json;
using SkiaSharp;

namespace RealSpike;

/// <summary>
/// 0e probe: do the real HandsLiftedApp.Data models (ReactiveObject, XmlSerializer, Newtonsoft) work in the browser under
/// trimming, and can a theme loaded through them drive the Rendering library? Each step reports ok / the exception.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class DataProbe
{
    private static string Step(string name, Func<string> body)
    {
        var sw = Stopwatch.StartNew();
        try { return $"{name}: ok ({sw.Elapsed.TotalMilliseconds:F0} ms) {body()}"; }
        catch (Exception e) { var inner = e; while (inner.InnerException != null) inner = inner.InnerException; return $"{name}: FAILED {e.GetType().Name}: {e.Message} | root: {inner.GetType().Name}: {inner.Message} @ {string.Join(" <- ", (inner.StackTrace ?? "").Split((char)10).Take(6).Select(l => l.Trim()))}"; }
    }

    [JSExport]
    public static string Run()
    {
        var lines = new List<string>();
        lines.Add(Step("ReactiveUI init (RxAppBuilder.WithCoreServices().BuildApp())", () =>
        {
            RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();
            ReactiveUI.RxSchedulers.MainThreadScheduler = System.Reactive.Concurrency.ImmediateScheduler.Instance;
            ReactiveUI.RxSchedulers.TaskpoolScheduler = System.Reactive.Concurrency.ImmediateScheduler.Instance;
            return "schedulers set to Immediate (no threads in browser)";
        }));
        BaseSlideTheme? theme = null;

        lines.Add(Step("reflection: constructors of XmlColor / converter", () =>
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var a = typeof(XmlColor).GetConstructors(flags).Length;
            var b = typeof(XmlColorJsonConverter).GetConstructors(flags).Length;
            var c = Activator.CreateInstance(typeof(XmlColor)) != null;
            var d = typeof(XmlColor).GetConstructor(flags, null, Type.EmptyTypes, null) != null;
            return $"XmlColor ctors={a}, converter ctors={b}, Activator ok={c}, GetConstructor(empty) found={d}";
        }));

        lines.Add(Step("construct BaseSlideTheme (ReactiveObject + WhenAnyValue/ToProperty/ObserveOn)", () =>
        {
            theme = new BaseSlideTheme { Name = "Probe", FontSize = 80, TextArgb = ArgbColor.Parse("#336699"), FontWeight = (XmlFontWeight)SlideFontWeight.Bold };
            return $"FontSize={theme.FontSize} LineHeight={theme.LineHeight}";
        }));

        lines.Add(Step("property change notification (RaiseAndSetIfChanged)", () =>
        {
            var seen = new List<string>();
            theme!.PropertyChanged += (_, e) => seen.Add(e.PropertyName ?? "");
            theme.FontSize = 90;
            return "raised: " + string.Join(",", seen.Distinct());
        }));

        string? xml = null;
        lines.Add(Step("XmlSerializer write", () =>
        {
            using var sw = new StringWriter();
            new XmlSerializer(typeof(BaseSlideTheme)).Serialize(sw, theme!);
            xml = sw.ToString();
            return $"{xml.Length} chars, TextColour in xml: {xml.Contains("<TextColour>")}";
        }));

        lines.Add(Step("XmlSerializer read", () =>
        {
            using var sr = new StringReader(xml!);
            var back = (BaseSlideTheme)new XmlSerializer(typeof(BaseSlideTheme)).Deserialize(sr)!;
            return $"FontSize={back.FontSize} text={back.TextArgb} weight={(int)(SlideFontWeight)back.FontWeight}";
        }));

        lines.Add(Step("Newtonsoft JSON round trip", () =>
        {
            XmlColor c = "#80ff0000";
            var json = JsonConvert.SerializeObject(c);
            var back = JsonConvert.DeserializeObject<XmlColor>(json);
            return $"{json} -> {back}";
        }));

        lines.Add(Step("SongItem + stanza default colour (ArgbColor maths)", () =>
        {
            var stanza = new SongStanza(Guid.NewGuid(), "Verse 2", "x");
            return $"colour={stanza.Colour}";
        }));

        lines.Add(Step("render a song slide with a theme read through the model", () =>
        {
            var t = theme!;
            var snapshot = new ThemeSnapshot(
                FontFamily: t.FontFamilyAsText, FontWeight: (int)(SlideFontWeight)t.FontWeight, Italic: false, FontSize: t.FontSize, LineHeight: t.FontSize,
                LineHeightEm: (float)t.LineHeightEm, TextColor: new SKColor(t.TextArgb.R, t.TextArgb.G, t.TextArgb.B, t.TextArgb.A),
                TextAlign: TextAlign.Center, AutofitEnabled: false, AutofitMinFontSizeRatio: 0.5f, TitleFontSize: 100,
                CopyrightFontSize: 45, TitleVerticalAlign: VerticalAlign.Center, TitleTextAlign: TextAlign.Center,
                CopyrightTextAlign: TextAlign.Center, Shadow: null,
                BackgroundColor: new SKColor(t.BackgroundArgb.R, t.BackgroundArgb.G, t.BackgroundArgb.B, t.BackgroundArgb.A),
                BackgroundOpacity: 100, BackgroundGraphicPath: null);
            var spec = SongSlideSpecBuilder.Build("Amazing grace\nHow sweet the sound", snapshot, false);
            using var bmp = SlideRenderer.RenderToSKBitmap(spec, 1920, 1080, null, 1f);
            var px = bmp.GetPixel(10, 10);
            return $"{bmp.Width}x{bmp.Height}, corner pixel={px}";
        }));

        lines.Add(Step("Portal contract JSON (source-generated System.Text.Json, trimmed, no reflection)", () =>
        {
            var plan = new HandsLiftedApp.Portal.PlanRecord(
                new HandsLiftedApp.Portal.RecordMeta(Guid.NewGuid(), 2, DateTimeOffset.UtcNow),
                new DateOnly(2026, 12, 6), "Sunday",
                new[] { new HandsLiftedApp.Portal.SlotRecord(Guid.NewGuid(), HandsLiftedApp.Portal.SlotType.Song, 1, "Opening", Status: HandsLiftedApp.Portal.SlotStatus.Ready) });
            var json = HandsLiftedApp.Portal.PortalJson.Serialize(plan);
            var back = HandsLiftedApp.Portal.PortalJson.Deserialize<HandsLiftedApp.Portal.PlanRecord>(json)!;
            return $"{json.Length} chars, slots={back.Slots.Count}, status={back.Slots[0].Status}, date={back.Date}";
        }));

        lines.Add(Step("Portal mappers: song + theme to JSON and back to the Data models", () =>
        {
            var song = new SongItem { Title = "Amazing Grace", MotionBackgroundVideoPath = "Media/Motion/g.mp4" };
            var verse = new SongStanza(Guid.NewGuid(), "Verse 1", "Amazing grace");
            song.Stanzas.Add(verse);
            song.Arrangements["Standard"] = new List<Guid> { verse.Id };
            var songJson = HandsLiftedApp.Portal.PortalJson.Serialize(HandsLiftedApp.Portal.SongMapper.ToRecord(song, 1, DateTimeOffset.UtcNow));
            var song2 = HandsLiftedApp.Portal.SongMapper.ToSong(HandsLiftedApp.Portal.PortalJson.Deserialize<HandsLiftedApp.Portal.SongRecord>(songJson)!);

            var theme = new BaseSlideTheme { Name = "Blue", FontSize = 77, TextArgb = ArgbColor.Parse("#336699") };
            var themeJson = HandsLiftedApp.Portal.PortalJson.Serialize(HandsLiftedApp.Portal.ThemeMapper.ToRecord(theme, 1, DateTimeOffset.UtcNow));
            var theme2 = HandsLiftedApp.Portal.ThemeMapper.ToTheme(HandsLiftedApp.Portal.PortalJson.Deserialize<HandsLiftedApp.Portal.ThemeRecord>(themeJson)!);
            return $"song '{song2.Title}' stanzas={song2.Stanzas.Count} arr={song2.Arrangements["Standard"].Count} bg={song2.MotionBackgroundVideoPath}; theme '{theme2.Name}' size={theme2.FontSize} text={theme2.TextArgb}";
        }));

        return string.Join("\n", lines);
    }
}
