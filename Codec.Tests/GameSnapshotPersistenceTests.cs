using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Codec.Models;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// Saves serialize the detached snapshot, so a persisted field the snapshot misses is lost
    /// from library.json without any error.
    /// </summary>
    [Trait("Story", "US-100")]
    public sealed class GameSnapshotPersistenceTests
    {
        [Fact]
        public void HydrationSnapshot_SerializesIdenticallyToTheGame()
        {
            var game = new Game();
            int seed = 1;
            foreach (PropertyInfo property in typeof(Game).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanRead || !property.CanWrite || property.SetMethod?.IsPublic != true ||
                    property.GetCustomAttribute<JsonIgnoreAttribute>() != null)
                    continue;

                property.SetValue(game, NonDefault(property.PropertyType, property.Name, seed++));
            }

            var options = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };
            string expected = JsonSerializer.Serialize(game, options);
            string actual = JsonSerializer.Serialize(game.CreateHydrationSnapshot(), options);

            // Guards the test itself: every written property carries a value, so none is skipped.
            using JsonDocument document = JsonDocument.Parse(expected);
            Assert.DoesNotContain(document.RootElement.EnumerateObject(), item => item.Value.ValueKind == JsonValueKind.Null);

            Assert.Equal(expected, actual);
        }

        private static object? NonDefault(Type type, string name, int seed)
        {
            Type t = Nullable.GetUnderlyingType(type) ?? type;
            if (t == typeof(string)) return $"{name}-{seed}";
            if (t == typeof(bool)) return true;
            if (t == typeof(int)) return seed + 10;
            if (t == typeof(long)) return seed + 10L;
            if (t == typeof(double)) return seed + 0.5;
            if (t == typeof(Guid)) return Guid.NewGuid();
            if (t == typeof(DateTime)) return new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(seed);
            if (t.IsEnum) return Enum.GetValues(t).Cast<object>().Last();
            if (t == typeof(List<string>)) return new List<string> { $"{name}-{seed}" };
            if (t == typeof(List<FranchiseGameRef>))
                return new List<FranchiseGameRef> { new(seed, $"{name}-{seed}", null, null, "c", "u", 1, ["p"]) };
            throw new NotSupportedException($"Give {name} ({type}) a non-default value in this test.");
        }
    }
}
