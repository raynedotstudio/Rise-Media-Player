using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace Rise.Extensions.Shared;

// Reads an extension's embedded Strings\en-US\Resources.resw. Missing keys return the key itself.
// Linked into each extension project; each extension passes its own assembly and resource name.
internal static class EmbeddedResw
{
    internal static Dictionary<string, string> Load(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidDataException($"Missing embedded resource '{resourceName}'.");
        return XDocument.Load(stream).Descendants("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string?)data.Element("value") ?? "");
    }

    internal static string Lookup(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : key;
}
