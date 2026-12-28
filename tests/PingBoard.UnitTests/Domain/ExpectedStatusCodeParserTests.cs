using AwesomeAssertions;
using PingBoard.Domain.Services;
using Xunit;

namespace PingBoard.UnitTests.Domain;

public sealed class ExpectedStatusCodeParserTests
{
    [Theory]
    [InlineData("200-399", 200, true)]
    [InlineData("200-399", 304, true)]
    [InlineData("200-399", 404, false)]
    [InlineData("200-299,301,418", 301, true)]
    [InlineData("200-299,301,418", 418, true)]
    [InlineData("200-299,301,418", 302, false)]
    public void IsMatch_EvaluatesRangesAndSingleCodes(string expression, int statusCode, bool expected)
    {
        ExpectedStatusCodeParser.IsMatch(expression, statusCode).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("300-200")]
    [InlineData("99")]
    [InlineData("600")]
    [InlineData("200,,300")]
    public void TryParse_WithInvalidExpression_ReturnsFalse(string invalid)
    {
        ExpectedStatusCodeParser.TryParse(invalid, out _).Should().BeFalse();
    }
}
