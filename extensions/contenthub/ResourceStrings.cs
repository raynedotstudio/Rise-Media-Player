using System.Collections.Generic;
using System.Reflection;
using Rise.Extensions.Shared;

namespace Rise.ContentHub;

internal static class ResourceStrings
{
    private static readonly Dictionary<string, string> Values =
        EmbeddedResw.Load(Assembly.GetExecutingAssembly(), "RiseContentHub.Strings.en-US.Resources.resw");

    internal static string Get(string key) => EmbeddedResw.Lookup(Values, key);
}
