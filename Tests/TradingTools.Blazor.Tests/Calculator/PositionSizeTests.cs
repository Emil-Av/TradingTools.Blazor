using TradingTools.Blazor.Services.Calculator;

namespace TradingTools.Blazor.Tests.Calculator
{
    /// <summary>The volume for a risk and a stop distance: rounded up to the next 0.1.</summary>
    public class PositionSizeTests
    {
        [Fact]
        public void Risking_35_euro_over_70_points_is_a_volume_of_a_half()
        {
            var result = PositionSize.Calculate(35, 25000, 24930, 2000)!;

            result.Points.Should().Be(70);
            result.IsLong.Should().BeTrue();
            result.Position.Should().Be(new SizedPosition(0.5m, 35m, 1.75m));
            result.Lower.Should().BeNull("the loss is exactly the risk");
        }

        [Fact]
        public void A_result_between_two_steps_is_rounded_up_and_shows_what_is_really_lost()
        {
            // 15.36 / 100 = 0.1536
            var result = PositionSize.Calculate(15.36m, 25000, 24900, 2000)!;

            result.Position.Should().Be(new SizedPosition(0.2m, 20m, 1m));
            result.Lower.Should().Be(new SizedPosition(0.1m, 10m, 0.5m));
        }

        [Theory]
        [InlineData(0.1)]
        [InlineData(0.3)]
        [InlineData(0.6)]
        [InlineData(0.7)]
        [InlineData(1.1)]
        [InlineData(2.3)]
        [InlineData(7)]
        public void A_result_exactly_on_a_step_stays_there(double volume)
        {
            foreach (decimal points in new[] { 0.7m, 3m, 12.3m, 70m, 110m })
                PositionSize.Calculate((decimal)volume * points, 25000, 25000 - points)!.Position.Volume.Should().Be((decimal)volume, $"{points} points");
        }

        [Fact]
        public void The_smallest_volume_is_one_step_even_when_it_loses_more_than_the_risk()
        {
            var result = PositionSize.Calculate(5, 25000, 24800, 2000)!;

            result.Position.Should().Be(new SizedPosition(0.1m, 20m, 1m));
            result.Lower.Should().BeNull("there is nothing lower to trade");
        }

        [Fact]
        public void A_stop_above_the_entry_is_a_short_with_the_same_volume()
        {
            var result = PositionSize.Calculate(35, 24930, 25000, 2000)!;

            result.IsLong.Should().BeFalse();
            result.Position.Volume.Should().Be(0.5m);
        }

        [Fact]
        public void Without_a_balance_only_the_percentage_is_missing()
        {
            PositionSize.Calculate(35, 25000, 24930)!.Position.Should().Be(new SizedPosition(0.5m, 35m, null));
        }

        [Fact]
        public void Nothing_is_calculated_while_a_value_is_missing_or_makes_no_sense()
        {
            PositionSize.Calculate(null, 25000, 24930).Should().BeNull();
            PositionSize.Calculate(0, 25000, 24930).Should().BeNull();
            PositionSize.Calculate(-35, 25000, 24930).Should().BeNull();
            PositionSize.Calculate(35, null, 24930).Should().BeNull();
            PositionSize.Calculate(35, 25000, null).Should().BeNull();
            PositionSize.Calculate(35, 25000, 25000).Should().BeNull();
        }

        [Fact]
        public void Extreme_numbers_never_fail()
        {
            PositionSize.Calculate(PositionSize.MaxInput, 1, 1.0001m, 0.0000001m).Should().NotBeNull();
            PositionSize.Calculate(1, 1, 1.0000000000001m).Should().BeNull("that is the same price");
            PositionSize.Calculate(decimal.MaxValue, decimal.MaxValue, 1).Should().BeNull();
        }
    }
}
