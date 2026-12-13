using System;

namespace Rise.Player.Extensions;

// Implemented by every extension. The app creates the type named in the assembly's RiseExtensionAttribute
// and calls Initialize once. The extension then registers its named handlers through the host.
public interface IRiseExtension
{
    void Initialize(IExtensionHost host);
}

// Marks the extension's entry type. Replaces the manifest "provider" field.
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class RiseExtensionAttribute : Attribute
{
    public RiseExtensionAttribute(Type entryType) => EntryType = entryType;

    public Type EntryType { get; }
}
