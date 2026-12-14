using EsCode.Application.Services;

namespace EsCode.Tests.Agent.Regression;

public sealed class ToolCallSignatureTests
{
    [Theory]
    [InlineData("{\"path\":\"a.txt\",\"startLine\":1}", "{ \"startLine\" : 1,\n \"path\" : \"a.txt\" }")]
    [InlineData("{\"a\":{\"x\":1,\"y\":[1,2,{\"k\":true,\"j\":null}]}}", "{\"a\":{\"y\":[1,2,{\"j\":null,\"k\":true}],\"x\":1}}")]
    [InlineData("", "{}")]
    [InlineData("   ", "{ }")]
    public void EquivalentArguments_NormaliseToTheSameText(string left, string right) =>
        Assert.Equal(ToolCallSignature.NormalizeArguments(left), ToolCallSignature.NormalizeArguments(right));

    [Theory]
    [InlineData("{\"path\":\"a.txt\"}", "{\"path\":\"b.txt\"}")]
    [InlineData("{\"path\":\"a b.txt\"}", "{\"path\":\"ab.txt\"}")]
    [InlineData("{\"items\":[1,2]}", "{\"items\":[2,1]}")]
    [InlineData("{\"path\":\"a.txt\"}", "{\"path\":\"a.txt\",\"startLine\":1}")]
    public void DifferentArguments_StayDifferent(string left, string right) =>
        Assert.NotEqual(ToolCallSignature.NormalizeArguments(left), ToolCallSignature.NormalizeArguments(right));

    [Fact]
    public void NullArguments_AreAnEmptyObject() =>
        Assert.Equal("{}", ToolCallSignature.NormalizeArguments(null));

    [Fact]
    public void InvalidJson_IsComparedWithoutInsignificantWhitespace()
    {
        Assert.Equal(
            ToolCallSignature.NormalizeArguments("{\"path\": \"a b.txt\""),
            ToolCallSignature.NormalizeArguments("{ \"path\":\"a b.txt\""));
        Assert.NotEqual(
            ToolCallSignature.NormalizeArguments("{\"path\": \"a b.txt\""),
            ToolCallSignature.NormalizeArguments("{\"path\": \"ab.txt\""));
    }
}
