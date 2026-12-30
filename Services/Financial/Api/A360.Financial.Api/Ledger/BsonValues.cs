using MongoDB.Bson;

namespace A360.Financial.Api.Ledger;

/// <summary>Row values (string, decimal, UTC DateTime, null) to and from the stored entry.</summary>
public static class BsonValues
{
    public static BsonValue ToBson(object? value) => value switch
    {
        null => BsonNull.Value,
        decimal number => new BsonDecimal128(number),
        DateTime date => new BsonDateTime(date),
        _ => new BsonString(value.ToString())
    };

    public static object? FromBson(BsonValue value) => value switch
    {
        { IsBsonNull: true } => null,
        { IsNumeric: true } => value.ToDecimal(),
        { IsValidDateTime: true } => value.ToUniversalTime(),
        _ => value.ToString()
    };

    public static bool Same(object? a, object? b) => (a, b) switch
    {
        (null or "", null or "") => true,
        (decimal x, decimal y) => x == y,
        (DateTime x, DateTime y) => Math.Abs((x - y).TotalSeconds) < 1,
        _ => Equals(a, b)
    };
}
