using System.Collections.Generic;
using System.Reflection;
using Rise.Extensions.Shared;

namespace Rise.DeviceSupport;

internal static class ResourceStrings
{
    private static readonly Dictionary<string, string> Values =
        EmbeddedResw.Load(Assembly.GetExecutingAssembly(), "risems_ex_device_support.Strings.en-US.Resources.resw");

    internal static string Get(string key) => EmbeddedResw.Lookup(Values, key);

    internal static string Format(string key, params object[] args) => string.Format(Get(key), args);
}
