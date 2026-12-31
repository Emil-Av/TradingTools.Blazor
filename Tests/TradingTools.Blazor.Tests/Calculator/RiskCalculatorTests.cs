using TradingTools.Blazor.Services.Calculator;

namespace TradingTools.Blazor.Tests.Calculator
{
    /// <summary>The calculator's fields: the percentage and the euro amount follow each other.</summary>
    public class RiskCalculatorTests
    {
        private readonly RiskCalculator _calculator = new();

        [Fact]
        public void Entering_the_percentage_sets_the_euro_amount()
        {
            _calculator.SetBalance(2000);
            _calculator.SetRiskPercent(1.5m);

            _calculator.RiskEuro.Should().Be(30);
        }

        [Fact]
        public void Entering_the_euro_amount_sets_the_percentage()
        {
            _calculator.SetBalance(2000);
            _calculator.SetRiskEuro(35);

            _calculator.RiskPercent.Should().Be(1.75m);
        }

        [Fact]
        public void A_new_balance_keeps_the_euro_amount_when_that_was_entered_last()
        {
            _calculator.SetBalance(2000);
            _calculator.SetRiskPercent(1);
            _calculator.SetRiskEuro(35);
            _calculator.SetBalance(3000);

            _calculator.RiskEuro.Should().Be(35);
            _calculator.RiskPercent.Should().Be(1.17m);
        }

        [Fact]
        public void A_new_balance_keeps_the_percentage_when_that_was_entered_last()
        {
            _calculator.SetBalance(2000);
            _calculator.SetRiskEuro(35);
            _calculator.SetRiskPercent(1);
            _calculator.SetBalance(3000);

            _calculator.RiskPercent.Should().Be(1);
            _calculator.RiskEuro.Should().Be(30);
        }

        [Fact]
        public void Emptying_the_balance_and_filling_it_in_again_loses_nothing()
        {
            _calculator.SetBalance(2000);
            _calculator.SetRiskPercent(1);
            _calculator.SetBalance(null);
            _calculator.RiskEuro.Should().BeNull();
            _calculator.SetBalance(5000);

            _calculator.RiskPercent.Should().Be(1);
            _calculator.RiskEuro.Should().Be(50);
        }

        [Fact]
        public void The_volume_follows_from_what_is_filled_in()
        {
            _calculator.SetBalance(2000);
            _calculator.SetRiskEuro(35);
            _calculator.EntryPrice = 25000;
            _calculator.StopPrice = 24890;

            _calculator.Result!.Position.Should().Be(new SizedPosition(0.4m, 44m, 2.2m));
            _calculator.Result!.Lower.Should().Be(new SizedPosition(0.3m, 33m, 1.65m));
            _calculator.Hint.Should().BeNull();
        }

        [Fact]
        public void The_hint_says_what_to_fill_in_next()
        {
            _calculator.Hint.Should().Contain("balance and the risk");
            _calculator.SetRiskPercent(1);
            _calculator.Hint.Should().Contain("balance");
            _calculator.SetBalance(2000);
            _calculator.Hint.Should().Contain("entry");
            _calculator.EntryPrice = 25000;
            _calculator.Hint.Should().Contain("stop");
            _calculator.StopPrice = 25000;
            _calculator.Hint.Should().Contain("same");
            _calculator.StopPrice = decimal.MaxValue;
            _calculator.Hint.Should().Contain("too large");
        }

        [Fact]
        public void Extreme_numbers_never_fail()
        {
            _calculator.SetBalance(decimal.MaxValue);
            _calculator.SetRiskPercent(decimal.MaxValue);
            _calculator.SetRiskEuro(decimal.MaxValue);
            _calculator.SetBalance(0.0000000000000000000000000001m);
            _calculator.SetRiskEuro(PositionSize.MaxInput);

            _calculator.Result.Should().BeNull();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void What_was_entered_comes_back_the_next_time(bool inPercent)
        {
            _calculator.SetBalance(3000);
            if (inPercent) _calculator.SetRiskPercent(1.2m); else _calculator.SetRiskEuro(35);

            var next = new RiskCalculator();
            next.Restore(_calculator.Values!);

            _calculator.Values.Should().Be(new CalculatorValues(3000, inPercent ? 1.2m : 1.17m, inPercent ? 36 : 35, inPercent), "both are kept, as shown");
            next.Balance.Should().Be(3000);
            next.RiskPercent.Should().Be(_calculator.RiskPercent);
            next.RiskEuro.Should().Be(_calculator.RiskEuro);
            next.RiskInPercent.Should().Be(inPercent);
            next.EntryPrice.Should().BeNull();
        }

        [Fact]
        public void An_unfinished_balance_or_risk_is_not_kept()
        {
            _calculator.Values.Should().BeNull();
            _calculator.SetBalance(2000);
            _calculator.Values.Should().BeNull();
            _calculator.SetRiskPercent(1);
            _calculator.Values.Should().NotBeNull();
            _calculator.SetBalance(null);
            _calculator.Values.Should().BeNull();
        }
    }
}
