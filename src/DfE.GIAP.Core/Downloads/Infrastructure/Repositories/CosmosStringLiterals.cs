using System.Text.Json;

namespace DfE.GIAP.Core.Downloads.Infrastructure.Repositories;

// The Cosmos query handler only takes query text, so values are written as JSON string
// literals, which Cosmos SQL parses with the same escaping. A value can't end its literal.
internal static class CosmosStringLiterals
{
    public static string Join(IEnumerable<string> values) =>
        string.Join(",", values.Select(value => JsonSerializer.Serialize(value)));
}
