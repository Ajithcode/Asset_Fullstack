using System.Text.RegularExpressions;
using MongoDB.Bson;

namespace A360.SharedPlatform.Repository.Common;

/// <summary>Case-insensitive text filters shared by every engine's repositories.</summary>
public static class MongoText
{
    /// <summary>The whole value, ignoring case.</summary>
    public static BsonRegularExpression Exactly(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");

    /// <summary>Anywhere in the value, ignoring case.</summary>
    public static BsonRegularExpression Containing(string value) => new(Regex.Escape(value.Trim()), "i");
}
