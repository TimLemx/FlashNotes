using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlashNotes.Services;

/// <summary>
/// Shared JSON format for all of the app's files (notes, settings): readably indented,
/// umlauts unescaped – so any file can be rescued or edited with a text editor if needed –
/// and always written atomically.
/// </summary>
public static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Otherwise the file would contain escape sequences instead of "ü" and "+".
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,

        // Enums by name ("theme": "dark") instead of a number nobody can edit by hand.
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <exception cref="IOException">File not readable.</exception>
    /// <exception cref="JsonException">Content is not valid JSON.</exception>
    public static T? Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);

    /// <summary>
    /// Writes to a <c>.tmp</c> file first and then swaps it in atomically – a crash or power
    /// failure in the middle of writing never leaves a half-written file behind.
    /// </summary>
    /// <exception cref="IOException">e.g. because a virus scanner is holding the file open.</exception>
    public static void WriteAtomic<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options), Utf8NoBom);

        if (File.Exists(path))
            File.Replace(tmp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(tmp, path);
    }
}
