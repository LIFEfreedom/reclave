using System.Text.Json;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 I11: массивы фикстур обязаны доказывать сравнение — опустевшая или заново снятая
/// пустой фикстура роняет тест, а не проходит молча без единого сравнения.</summary>
internal static class Fixture
{
    internal static JsonElement.ArrayEnumerator Rows(JsonElement owner, string property)
    {
        var rows = owner.GetProperty(property);
        Assert.True(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() > 0,
            $"Fixture property '{property}' must be a non-empty array.");
        return rows.EnumerateArray();
    }

    internal static JsonElement Array(JsonElement owner, string property)
    {
        var rows = owner.GetProperty(property);
        Assert.True(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() > 0,
            $"Fixture property '{property}' must be a non-empty array.");
        return rows;
    }

    /// <summary>Легитимно пустой массив: рядом обязано быть сравнение количества или содержимого,
    /// иначе это немая фикстура из пункта выше.</summary>
    internal static JsonElement.ArrayEnumerator RowsOrEmpty(JsonElement owner, string property)
        => owner.GetProperty(property).EnumerateArray();

    internal static JsonElement.ArrayEnumerator NonEmpty(JsonElement rows, string? property = null)
    {
        Assert.True(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() > 0,
            $"Fixture property '{property ?? "?"}' must be a non-empty array.");
        return rows.EnumerateArray();
    }
}
