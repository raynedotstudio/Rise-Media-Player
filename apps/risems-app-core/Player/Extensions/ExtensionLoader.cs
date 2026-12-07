using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Rise.Extensibility;

namespace Rise.App.Player.Extensions;

// Loads an installed extension by its [RiseExtension] attribute and gives it an ExtensionHost.
// Each load works from a fresh shadow copy, so the install folder can be replaced while the app runs.
internal static class ExtensionLoader
{
    internal static LoadedExtension? Load(string id, string shadowFolder, string entry)
    {
        var assembly = Assembly.LoadFrom(Path.Combine(shadowFolder, entry));

        var attribute = assembly.GetCustomAttribute<RiseExtensionAttribute>();
        if (attribute == null) return null;

        var instance = Activator.CreateInstance(attribute.EntryType) as IRiseExtension;
        if (instance == null) return null;

        var host = new ExtensionHost(id);
        instance.Initialize(host);
        return new LoadedExtension(id, host);
    }
}

// An extension that has been initialised. Requests are sent through Invoke.
internal sealed record LoadedExtension(string Id, ExtensionHost Host)
{
    internal Task<JsonElement?> Invoke(string name, JsonElement? payload = null) => Host.Invoke(name, payload);
}
