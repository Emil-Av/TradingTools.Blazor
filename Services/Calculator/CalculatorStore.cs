using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Models;

namespace TradingTools.Blazor.Services.Calculator
{
    /// <summary>What the calculator starts with the next time it is opened.</summary>
    /// <param name="RiskInPercent">Whether the percentage was entered last, or the euro amount; the other follows from it.</param>
    public sealed record CalculatorValues(decimal Balance, decimal RiskPercent, decimal RiskEuro, bool RiskInPercent)
    {
        /// <summary>The balance and the risk that was entered make sense. The other can be rounded to 0.</summary>
        public bool IsValid =>
            PositionSize.IsUsable(Balance) && PositionSize.IsUsable(RiskInPercent ? RiskPercent : RiskEuro) && RiskPercent >= 0 && RiskEuro >= 0;
    }

    public interface ICalculatorStore
    {
        /// <summary>What was used last; null when the calculator was never used.</summary>
        Task<CalculatorValues?> GetAsync(CancellationToken cancellationToken = default);

        Task SaveAsync(CalculatorValues values, CancellationToken cancellationToken = default);
    }

    /// <summary>Keeps the calculator's balance and risk in the database (one row), so they are the same on every device.</summary>
    public class CalculatorStore(ApplicationDbContext db) : ICalculatorStore
    {
        private readonly ApplicationDbContext _db = db;

        public async Task<CalculatorValues?> GetAsync(CancellationToken cancellationToken = default)
        {
            var row = await _db.CalculatorSettings.AsNoTracking().OrderBy(c => c.Id).FirstOrDefaultAsync(cancellationToken);
            return row is null ? null : new CalculatorValues(row.Balance, row.RiskPercent, row.RiskEuro, row.RiskInPercent);
        }

        public async Task SaveAsync(CalculatorValues values, CancellationToken cancellationToken = default)
        {
            if (!values.IsValid)
                throw new ArgumentOutOfRangeException(nameof(values), "The balance and the risk must be more than 0.");

            var row = await _db.CalculatorSettings.OrderBy(c => c.Id).FirstOrDefaultAsync(cancellationToken);
            if (row is null) _db.CalculatorSettings.Add(row = new CalculatorSetting());

            row.Balance = values.Balance;
            row.RiskPercent = values.RiskPercent;
            row.RiskEuro = values.RiskEuro;
            row.RiskInPercent = values.RiskInPercent;
            await _db.SaveChangesAsync(cancellationToken);
        }
    }
}
