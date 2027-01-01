using Ganss.Xss;
using TradingTools.Blazor.Services.Reviews;

namespace TradingTools.Blazor.Tests.Reviews
{
    /// <summary>The text of a summary as the Reviews Summary page shows it.</summary>
    public class ReviewTextTests
    {
        private static string Read(string html) => ReviewText.ForReading(html, new HtmlSanitizer());

        [Theory]
        [InlineData("rgb(74, 74, 74)")]
        [InlineData("rgba(255, 255, 255, 1)")]
        [InlineData("rgb(133, 135, 150)")]
        [InlineData("#333")]
        [InlineData("black")]
        public void Black_white_and_grey_text_takes_the_colour_of_the_page(string color)
        {
            string html = Read($"<div style=\"font-weight: bolder; color: {color}; text-align: left\">Wait.</div>");

            html.Should().Contain("Wait.").And.Contain("font-weight: bolder").And.Contain("text-align: left");
            html.Should().NotContain("color");
        }

        [Fact]
        public void A_real_colour_and_a_background_stay()
        {
            string html = Read("<span style=\"color: rgb(230, 40, 40)\">Mistake</span><span style=\"background-color: rgb(80, 80, 80)\">marked</span>");

            html.Should().Contain("230, 40, 40").And.Contain("background-color: rgba(80, 80, 80");
        }

        [Fact]
        public void Scripts_are_removed_and_the_formatting_stays()
        {
            Read("<ul><li><b>Patience</b></li></ul><script>alert(1)</script><img src=\"x\" onerror=\"alert(1)\">")
                .Should().Contain("<ul><li><b>Patience</b></li></ul>").And.NotContain("alert");
        }
    }
}
