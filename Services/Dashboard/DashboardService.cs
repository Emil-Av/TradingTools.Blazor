using DataAccess.Repository.IRepository;
using Models.Trades;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services.AddOns;
using TradingTools.Blazor.Services.Interfaces;
using TradingTools.Blazor.Services.Calculation;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Services.Dashboard
{
    public class DashboardService(IUnitOfWork unitOfWork, ISettingsService settings) : IDashboardService
    {
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly ISettingsService _settings = settings;

        public async Task<List<DashboardTrade>> GetTradesAsync()
        {
            // Also the open ones: they count for the years of the sample sizes.
            var allTrades = await _unitOfWork.BaseTrade.GetAllAsync(
                t => (t.SampleSize!.Strategy == Strategy.SRS || t.SampleSize.Strategy == Strategy.Espresso)
                     && t.SampleSize.SampleSizeType != SampleSizeType.Research,
                includeProperties: "SampleSize," + TradeAddOns.Include);

            var sampleSizes = await _unitOfWork.SampleSize.GetAllAsync(
                s => (s.Strategy == Strategy.SRS || s.Strategy == Strategy.Espresso)
                     && s.SampleSizeType != SampleSizeType.Research);

            // Numbered from the sample sizes themselves, not from the closed trades, so one whose
            // trades are all still open keeps its place.
            var years = new SampleSizeYears(allTrades.Select(t => (t.SampleSizeId, t.Date)), await _settings.GetYearsAsync());
            var sampleSizeNumbers = SampleSizeNumbering.Number(sampleSizes, years);

            // The spread of each instrument is taken off every position's result, here and nowhere else, so the
            // dashboard and the History page (which both use this list) always agree with the Trades page.
            var spreads = await _settings.GetSpreadsAsync();

            return [.. allTrades
                .Where(t => t.Status == EStatus.Closed)
                .OrderBy(t => t.Date).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id)
                .Select(t => new DashboardTrade(
                    t.Id,
                    t.Date,
                    t.CreatedAt,
                    NormalizeSymbol(t.Symbol),
                    t.Direction,
                    t.SampleSize!.Strategy,
                    t.SampleSize.TimeFrame,
                    t.SampleSize.SampleSizeType,
                    t.SampleSizeId,
                    sampleSizeNumbers[t.SampleSizeId],
                    t.Amount,
                    TradeResults.MainPointsAfterSpread(t, spreads.For(t.Symbol)),
                    t.Outcome)
                {
                    SampleSizeYear = years.YearOf(t.SampleSizeId)!.Value,
                    MissedPoints = TradeRankings.MissedPoints(t),
                    AddOns = [.. t.AddOns
                        .OrderBy(a => a.Id)
                        .Select(a => new DashboardAddOn(TradeResults.AddOnPointsAfterSpread(t, a, spreads.For(t.Symbol)), a.Volume))]
                })];
        }

        /// <summary>The main position's result in points before the spread (see <see cref="TradeResults.MainPoints"/>).</summary>
        internal static double? SignedPoints(BaseTrade trade) => TradeResults.MainPoints(trade);

        private static string NormalizeSymbol(string? symbol) =>
            string.IsNullOrWhiteSpace(symbol) ? "Unknown" : symbol.Trim().ToUpperInvariant();
    }
}
