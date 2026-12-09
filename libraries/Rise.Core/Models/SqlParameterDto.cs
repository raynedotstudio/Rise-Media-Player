namespace Screenbox.Core.Models;

public sealed class SqlParameterDto
{
    public string Name { get; set; } = string.Empty;

    public object? Value { get; set; }
}
