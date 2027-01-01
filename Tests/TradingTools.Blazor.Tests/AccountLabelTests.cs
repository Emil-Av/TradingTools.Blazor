using Shared;
using SharedEnums.Enums;

namespace TradingTools.Blazor.Tests
{
    public class AccountLabelTests
    {
        [Theory]
        [InlineData(SampleSizeType.Trade, "Real")]
        [InlineData(SampleSizeType.DemoTrading, "Demo")]
        [InlineData(SampleSizeType.PaperTrade, "Paper Trade")]
        [InlineData(SampleSizeType.Research, "Research")]
        public void Accounts_are_shown_as_real_and_demo(SampleSizeType account, string label) =>
            MyEnumConverter.AccountLabel(account).Should().Be(label);

        [Theory]
        [InlineData(SampleSizeType.Trade, "Trade")]
        [InlineData(SampleSizeType.DemoTrading, "Demo Trading")]
        public void The_stored_name_is_unchanged_because_screenshot_folders_use_it(SampleSizeType account, string name)
        {
            MyEnumConverter.TradeTypeFromEnum(account).Should().Be(name);
            MyEnumConverter.TradeTypeFromString(name).Value.Should().Be(account);
        }
    }
}
