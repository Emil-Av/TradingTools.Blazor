using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TradingTools.Blazor.Tests
{
    /// <summary>Makes every save fail while <see cref="Fail"/> is set, like a lost database connection.</summary>
    internal sealed class FailingSave : SaveChangesInterceptor
    {
        public bool Fail { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Fail ? throw new DbUpdateException("The connection was lost.") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
