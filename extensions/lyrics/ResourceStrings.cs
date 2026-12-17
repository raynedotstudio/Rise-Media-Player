using System.Collections.Generic;
using System.Reflection;
using Rise.Extensions.Shared;

namespace Rise.Lyrics;

internal static class ResourceStrings
{
    private static readonly Dictionary<string, string> Values =
        EmbeddedResw.Load(Assembly.GetExecutingAssembly(), "risems-ex-lyrics.Strings.en-US.Resources.resw");

    internal static string Get(string key) => EmbeddedResw.Lookup(Values, key) ?? "";

    internal static string Format(string key, params object[] args)
    {
        var format = Get(key);
        return format.Length == 0 ? "" : string.Format(format, args);
    }
}
