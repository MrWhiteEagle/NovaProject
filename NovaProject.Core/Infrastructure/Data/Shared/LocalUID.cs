using System.Text.Json.Serialization;

namespace NovaProject.Core.Infrastructure.Data.Shared;

public record LocalUid(
    [property: JsonPropertyName("Name")] string Name, 
    [property: JsonPropertyName("UserName")] string UserName, 
    [property: JsonPropertyName("Tag")] string Tag, 
    [property: JsonPropertyName("RelayAddress")] string RelayAddress
)
{

    public virtual bool Equals(LocalUid? other)
    {
        if (other is null) return false;
        return string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Tag, other.Tag, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(RelayAddress, other.RelayAddress, StringComparison.OrdinalIgnoreCase);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(
            Name?.ToLowerInvariant(),
            Tag?.ToLowerInvariant(),
            RelayAddress?.ToLowerInvariant()
        );
    }

    public override string ToString() => $"[{Name}#{Tag}@{RelayAddress};]";

    public static LocalUid Parse(string input)
    {
        var trimmed = input.Trim().TrimStart('[').TrimEnd(']');
        if (trimmed.EndsWith(';'))
            trimmed = trimmed[..^1];

        int hashIdx = trimmed.IndexOf('#');
        int atIdx = trimmed.IndexOf('@', hashIdx + 1);

        if (hashIdx <= 0 || atIdx <= hashIdx + 1 || atIdx >= trimmed.Length - 1)
            throw new FormatException($"Invalid LocalUid format: '{input}'");

        string name = trimmed[..hashIdx];
        string tag = trimmed[(hashIdx + 1)..atIdx];
        string relayAddress = trimmed[(atIdx + 1)..];

        return new LocalUid(name, "", tag, relayAddress);
    }

    public UserListDisplayItem ToDisplayItem()
    {
        return new UserListDisplayItem(this.Name, this.UserName, this.Tag, this.RelayAddress);
    }

}