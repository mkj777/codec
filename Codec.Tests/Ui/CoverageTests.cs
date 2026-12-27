using System.Reflection;
using System.Text.RegularExpressions;
using Codec.Tests.Prd;
using Xunit;

namespace Codec.Tests.Ui
{
    public sealed class CoverageTests
    {
        private static HashSet<string> Tagged(string trait) =>
            typeof(CoverageTests).Assembly.GetTypes()
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                    .SelectMany(method => method.GetCustomAttributes<TraitAttribute>().Concat(type.GetCustomAttributes<TraitAttribute>())))
                .Where(attribute => attribute.Name == trait)
                .Select(attribute => attribute.Value)
                .ToHashSet();

        /// <summary>A Rust test carries its story in its name, like <c>us_084_it_does_this</c>.</summary>
        private static IEnumerable<string> StoriesOfRustTests() =>
            Repo.Files("app/src", "*.rs")
                .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"fn us_(\d+a?)_"))
                .Select(match => $"US-{match.Groups[1].Value}");

        /// <summary>A test of the website starts its name with its story, like <c>test('US-130 it does this'</c>.</summary>
        private static IEnumerable<string> StoriesOfWebsiteTests() =>
            Repo.Files("website/tests", "*.ts")
                .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"test\('(US-\d+a?) "))
                .Select(match => match.Groups[1].Value);

        [Fact]
        public void EveryPrdStory_HasAtLeastOneTest()
        {
            string prd = Repo.Read("docs/prd.md");
            var stories = Regex.Matches(prd, @"^#### (US-\d+a?):", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
            var tagged = Tagged("Story");
            tagged.UnionWith(StoriesOfRustTests());
            tagged.UnionWith(StoriesOfWebsiteTests());
            var missing = stories.Where(story => !tagged.Contains(story)).ToList();

            Assert.True(missing.Count == 0, $"{missing.Count} of {stories.Count} stories have no test tagged Story: {string.Join(", ", missing)}");
        }

        [Fact]
        public void EveryQaCaseMarkedQa_HasATestTaggedWithItsId()
        {
            string prd = Repo.Read("docs/prd.md");
            var cases = Regex.Matches(prd, @"^\| ([A-Z]+-\d+) \| (US-\d+a?) \| QA \|", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
            var tagged = Tagged("QA");
            var missing = cases.Where(id => !tagged.Contains(id)).ToList();

            Assert.NotEmpty(cases);
            Assert.True(missing.Count == 0, $"{missing.Count} of {cases.Count} QA cases have no test tagged QA: {string.Join(", ", missing)}");
        }

        [Fact]
        public void EveryQaCaseInTheReport_IsMappedInThePrd()
        {
            string prd = Repo.Read("docs/prd.md");
            string[] ids = ["SMK-001","SMK-005","SCN-001","SCN-013","LIB-001","LIB-009","NEG-001","NEG-008","PRF-001","PRF-008","SEC-001","SEC-003","UI-001","UI-010","CMP-001","CMP-002"];
            var missing = ids.Where(id => !Regex.IsMatch(prd, $@"^\| {id} \|", RegexOptions.Multiline)).ToList();

            Assert.True(missing.Count == 0, "QA cases not mapped in PRD section 9a: " + string.Join(", ", missing));
        }
    }
}
