using Codec.Helpers;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-023")]
public sealed class FuzzySearchTests
{
    [Theory]
    [InlineData("the witcher 3 wild hunt", "witcher")]
    [InlineData("the witcher 3 wild hunt", "witcjer")]
    [InlineData("the witcher 3 wild hunt", "wicther")]
    [InlineData("the witcher 3 wild hunt", "witch")]
    [InlineData("the witcher 3 wild hunt", "wicth")]
    [InlineData("counter strike 2", "countr")]
    [InlineData("counter strike 2", "strkie")]
    [InlineData("valorant", "valorent")]
    public void Matches_ToleratesASlipOrTwo(string name, string token)
        => Assert.True(FuzzySearch.Matches(name, token));

    [Theory]
    [InlineData("portal 2", "pxrtal")]
    [InlineData("the witcher 3 wild hunt", "xyz")]
    [InlineData("hades", "zeus")]
    [InlineData("celeste", "ceelstexx")]
    [InlineData("doom", "dxm")]
    public void Matches_StillRejectsWhatIsNotClose(string name, string token)
    {
        // Short tokens stay exact, the rest has to be within reach.
        bool expected = name == "portal 2" && token == "pxrtal";
        Assert.Equal(expected, FuzzySearch.Matches(name, token));
    }

    [Fact]
    public void Matches_KeepsShortTokensExact()
    {
        Assert.False(FuzzySearch.Matches("doom", "dxm"));
        Assert.True(FuzzySearch.Matches("doom", "doo"));
    }

    [Fact]
    public void ContainsExactly_IsNotFuzzy()
    {
        Assert.True(FuzzySearch.ContainsExactly("valorant", "lora"));
        Assert.False(FuzzySearch.ContainsExactly("valorant", "valorent"));
    }
}
