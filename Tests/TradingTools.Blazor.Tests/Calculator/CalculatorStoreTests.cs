using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using TradingTools.Blazor.Services.Calculator;

namespace TradingTools.Blazor.Tests.Calculator
{
    /// <summary>What the calculator keeps, against an in-memory database.</summary>
    public class CalculatorStoreTests : IDisposable
    {
        private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"calculator-{Guid.NewGuid()}").Options);

        public void Dispose() => _db.Dispose();

        [Fact]
        public async Task Nothing_is_kept_until_it_is_used()
        {
            (await new CalculatorStore(_db).GetAsync()).Should().BeNull();
        }

        [Fact]
        public async Task The_last_values_are_kept_in_a_single_row()
        {
            var store = new CalculatorStore(_db);
            await store.SaveAsync(new CalculatorValues(2000, 1.5m, 30, true));
            await store.SaveAsync(new CalculatorValues(3000, 1.17m, 35, false));

            (await store.GetAsync()).Should().Be(new CalculatorValues(3000, 1.17m, 35, false));
            (await _db.CalculatorSettings.CountAsync()).Should().Be(1);
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(2000, 0)]
        [InlineData(-1, 1)]
        public async Task A_wrong_value_changes_nothing(double balance, double risk)
        {
            var store = new CalculatorStore(_db);
            await store.SaveAsync(new CalculatorValues(2000, 1, 20, true));

            await FluentActions.Awaiting(() => store.SaveAsync(new CalculatorValues((decimal)balance, (decimal)risk, 20, true)))
                .Should().ThrowAsync<ArgumentOutOfRangeException>();

            (await store.GetAsync()).Should().Be(new CalculatorValues(2000, 1, 20, true));
        }
    }
}
