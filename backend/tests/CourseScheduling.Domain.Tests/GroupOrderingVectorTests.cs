using System.Text.Json;
using CourseScheduling.Domain.LectureSplitting;

namespace CourseScheduling.Domain.Tests;

/// <summary>
/// Runs the shared vectors (TestVectors/group-order.json) against the C# implementation. The frontend runs the same file against its
/// port (frontend/tests/groupOrder.test.ts), so the two cannot drift apart without a test failing.
/// </summary>
public class GroupOrderingVectorTests
{
    private static readonly JsonElement Vectors = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestVectors", "group-order.json"))).RootElement;

    [Fact]
    public void Natural_comparison_matches_every_shared_vector()
    {
        foreach (var row in Vectors.GetProperty("compare").EnumerateArray())
        {
            var a = row[0].ValueKind == JsonValueKind.Null ? null : row[0].GetString();
            var b = row[1].ValueKind == JsonValueKind.Null ? null : row[1].GetString();
            Assert.True(row[2].GetInt32() == GroupOrdering.CompareNatural(a, b), $"{a ?? "null"} vs {b ?? "null"}");
        }
    }

    [Fact]
    public void Ordering_matches_every_shared_vector()
    {
        foreach (var v in Vectors.GetProperty("order").EnumerateArray())
        {
            var groups = v.GetProperty("groups").EnumerateArray()
                .Select(g => SplitFixtures.G(g.GetProperty("id").GetInt32(), g.GetProperty("name").GetString()!,
                    section: g.GetProperty("sectionName").ValueKind == JsonValueKind.Null ? null : g.GetProperty("sectionName").GetString()))
                .ToList();
            var expected = v.GetProperty("expected").EnumerateArray().Select(x => x.GetInt32()).ToList();
            Assert.True(expected.SequenceEqual(GroupOrdering.Order(groups).Select(g => g.Id)), v.GetProperty("name").GetString());
        }
    }

    [Fact]
    public void Ranges_match_every_shared_vector()
    {
        foreach (var v in Vectors.GetProperty("ranges").EnumerateArray())
        {
            var ordered = v.GetProperty("ordered").EnumerateArray().Select(x => x.GetInt32()).ToList();
            var result = LectureSplitRules.ExpandRange(ordered, v.GetProperty("from").GetInt32(), v.GetProperty("to").GetInt32());
            var error = v.GetProperty("error").GetString();
            Assert.Equal(error, result.Error switch
            {
                RangeError.None => "none", RangeError.FromNotInList => "fromNotInList", RangeError.ToNotInList => "toNotInList", _ => "toBeforeFrom",
            });
            Assert.True(v.GetProperty("expected").EnumerateArray().Select(x => x.GetInt32()).SequenceEqual(result.GroupIds), v.ToString());
        }
    }

    [Fact]
    public void Runs_match_every_shared_vector()
    {
        foreach (var v in Vectors.GetProperty("runs").EnumerateArray())
        {
            var ordered = v.GetProperty("ordered").EnumerateArray().Select(x => x.GetInt32()).ToList();
            var members = v.GetProperty("members").EnumerateArray().Select(x => x.GetInt32()).ToList();
            var actual = LectureSplitRules.Runs(ordered, members).Select(r => (r.FirstGroupId, r.LastGroupId, r.Count)).ToList();
            var expected = v.GetProperty("expected").EnumerateArray().Select(r => (r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32())).ToList();
            Assert.Equal(expected, actual);
        }
    }
}
