using System.Text;
using System.Text.Json;

namespace HandsLiftedApp.Portal;

/// <summary>
/// <see cref="RecordMerge"/> over JSON strings, for callers that only speak the Portal JSON contract (the web page, through the WASM
/// core). Reflection-free like the rest of Portal (hand-written reader and writer), so it trims and compiles to WASM.
/// Result: <c>{"merged": record, "conflicts": [{"key","label","mine","theirs"}], "tookTheirs": [...], "keptMine": [...]}</c>.
/// <c>choicesJson</c> is <c>{"&lt;part key&gt;": "mine" | "theirs"}</c> (or empty / null for no choices).
/// </summary>
public static class RecordMergeJson
{
    public static string Song(string baseJson, string mineJson, string theirsJson, string? choicesJson) =>
        Write(RecordMerge.Song(Read<SongRecord>(baseJson), Read<SongRecord>(mineJson), Read<SongRecord>(theirsJson), Choices(choicesJson)),
            PortalJson.Serialize);

    public static string Theme(string baseJson, string mineJson, string theirsJson, string? choicesJson) =>
        Write(RecordMerge.Theme(Read<ThemeRecord>(baseJson), Read<ThemeRecord>(mineJson), Read<ThemeRecord>(theirsJson), Choices(choicesJson)),
            PortalJson.Serialize);

    private static T Read<T>(string json) =>
        PortalJson.Deserialize<T>(json) ?? throw new ArgumentException("not a " + typeof(T).Name);

    private static Dictionary<string, MergeSide>? Choices(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var choices = new Dictionary<string, MergeSide>();
        foreach (var p in doc.RootElement.EnumerateObject())
            choices[p.Name] = string.Equals(p.Value.GetString(), "theirs", StringComparison.OrdinalIgnoreCase) ? MergeSide.Theirs : MergeSide.Mine;
        return choices;
    }

    private static string Write<T>(MergeResult<T> result, Func<T, string> serialize) where T : notnull
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WritePropertyName("merged");
            w.WriteRawValue(serialize(result.Merged));
            w.WriteStartArray("conflicts");
            foreach (var c in result.Conflicts)
            {
                w.WriteStartObject();
                w.WriteString("key", c.Key);
                w.WriteString("label", c.Label);
                w.WriteString("mine", c.Mine);
                w.WriteString("theirs", c.Theirs);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            Strings(w, "tookTheirs", result.TookTheirs);
            Strings(w, "keptMine", result.KeptMine);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Strings(Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WriteStartArray(name);
        foreach (var v in values) w.WriteStringValue(v);
        w.WriteEndArray();
    }
}
