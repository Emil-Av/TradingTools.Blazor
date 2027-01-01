using Models;
using Models.RequestModels;
using Models.Trades;
using Models.ViewModels;
using SharedEnums.Enums;
using Microsoft.AspNetCore.Http;

namespace TradingTools.Blazor.Services.Interfaces
{
    public interface ITradesService
    {
        TradesVM InitializeNewTradeTradesViewModel();
        Task<TradesVM> InitializeTradesViewModelAsync(int? year);

        /// <summary>Whether a sample size with this id exists (one the Trades page shows, so not research).</summary>
        Task<bool> SampleSizeExistsAsync(int sampleSizeId);
        /// <summary>Saves the trade. With a date in another trading year it moves to a sample size of that year: its SampleSizeId is then the new one.</summary>
        Task UpdateTradeDataAsync(BaseTrade tradeData);
        Task UpdateReviewAsync(Review review);
        Task UpdateJournalAsync(Journal journal);
        Task UpdateResearchData(UpdateResearchDataModel updateResearchData);
        Task DeleteTrade(DeleteTradeRequestModel deleteTradeRequest);

        // The year limits the sample sizes to those with trades in it; null = all years. The result says which year it shows.

        /// <summary>One sample size. When it isn't of the given year, its own year is shown.</summary>
        Task<TradesVM> LoadSampleSizeNumberAsync(int sampleSizeId, int? year);
        Task<TradesVM> LoadTimeFrameAsync(TradesLoadTimeFrameRequestModel requestModel, int? year);
        Task<TradesVM> LoadStrategyAsync(Strategy strategy, SampleSizeType sampleSizeType, int? year);
        Task<TradesVM> LoadTypeAsync(SampleSizeType sampleSizeType, Strategy strategy, int? year);
        Task<List<Models.Screenshots.Screenshot>> UploadScreenshotsAsync(int tradeId, IFormFile[] files);

        /// <summary>The sample size a trade belongs to, or null if the trade doesn't exist (used to open a trade directly from a link).</summary>
        Task<int?> GetSampleSizeIdOfTradeAsync(int tradeId);

        /// <summary>The trades of a strategy, account and timeframe that match the filter, across all their sample sizes, oldest first - or in the order of the filter's ranking.</summary>
        Task<List<object>> LoadFilteredTradesAsync(Strategy strategy, SampleSizeType sampleSizeType, TimeFrame timeFrame, TradeFilter filter);
    }
}
