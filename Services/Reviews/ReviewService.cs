using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Trades;
using Shared.Enums;
using SharedEnums.Enums;
using TradingTools.Blazor.Services.Settings;

namespace TradingTools.Blazor.Services.Reviews
{
    /// <summary>A sample size with at least one review to do.</summary>
    /// <param name="SampleSizeNumber">Position of the sample size among those of its <see cref="Year"/>.</param>
    /// <param name="TradeCount">How many trades the sample size has so far (a full one has 20).</param>
    /// <param name="Reviews">The reviews to do, oldest first; the first is the one to open.</param>
    public sealed record DueReview(
        int SampleSizeId,
        SampleSizeType Account,
        Strategy Strategy,
        TimeFrame TimeFrame,
        int SampleSizeNumber,
        int TradeCount,
        IReadOnlyList<ReviewKind> Reviews)
    {
        /// <summary>The year the sample size started in; null without trades.</summary>
        public int? Year { get; init; }

        public bool IsComplete => TradeCount >= ReviewSchedule.TradesPerSampleSize;
    }

    /// <summary>The summary of one sample size, for reading them one after the other.</summary>
    /// <param name="SampleSizeNumber">Position of the sample size among those of its <see cref="Year"/>.</param>
    /// <param name="Html">The text as stored (HTML from the editor); null while it isn't written.</param>
    public sealed record SampleSizeSummary(
        int SampleSizeId,
        SampleSizeType Account,
        Strategy Strategy,
        TimeFrame TimeFrame,
        int SampleSizeNumber,
        int TradeCount,
        string? Html)
    {
        /// <summary>The year the sample size started in; null without trades.</summary>
        public int? Year { get; init; }

        /// <summary>The dates of its first and last trade; null without trades.</summary>
        public (DateOnly First, DateOnly Last)? Dates { get; init; }
    }

    public interface IReviewService
    {
        /// <summary>
        /// The summaries of every account and year, the oldest sample size first: those written, also of a sample size that
        /// isn't complete, and without a text those still to be written (the sample size is complete).
        /// </summary>
        Task<IReadOnlyList<SampleSizeSummary>> GetSummariesAsync(CancellationToken cancellationToken = default);

        /// <summary>The sample sizes of the default account with reviews to do, newest first.</summary>
        Task<IReadOnlyList<DueReview>> GetDueAsync(CancellationToken cancellationToken = default);

        /// <summary>The reviews to do for one sample size; null when there are none.</summary>
        Task<DueReview?> GetDueForSampleSizeAsync(int sampleSizeId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Works out which reviews are due (see <see cref="ReviewSchedule"/>) from the trades of each sample size and
    /// the review texts. Nothing is stored: a review is due until it has text, so it can't get out of step.
    /// A sample size without a review record can't be reviewed and is left out.
    /// </summary>
    public class ReviewService(ApplicationDbContext db, ISettingsService settings) : IReviewService
    {
        private readonly ApplicationDbContext _db = db;
        private readonly ISettingsService _settings = settings;

        public async Task<IReadOnlyList<DueReview>> GetDueAsync(CancellationToken cancellationToken = default)
        {
            var account = await _settings.GetDefaultAccountAsync(cancellationToken);
            var due = await LoadAsync(cancellationToken);

            return [.. due.Where(d => d.Account == account).OrderByDescending(d => d.SampleSizeId)];
        }

        public async Task<DueReview?> GetDueForSampleSizeAsync(int sampleSizeId, CancellationToken cancellationToken = default) =>
            (await LoadAsync(cancellationToken)).FirstOrDefault(d => d.SampleSizeId == sampleSizeId);

        public async Task<IReadOnlyList<SampleSizeSummary>> GetSummariesAsync(CancellationToken cancellationToken = default)
        {
            var summaries = new List<SampleSizeSummary>();
            foreach (var (sampleSize, review, number, year, tradeCount, dates) in await LoadReviewedAsync(cancellationToken))
            {
                bool written = ReviewSchedule.IsFilled(review.Summary);
                if (!written && tradeCount < ReviewSchedule.TradesNeeded(ReviewKind.Summary)) continue;

                summaries.Add(new SampleSizeSummary(
                    sampleSize.Id, sampleSize.SampleSizeType, sampleSize.Strategy, sampleSize.TimeFrame,
                    number, tradeCount, written ? review.Summary : null) { Year = year, Dates = dates });
            }

            return [.. summaries.OrderBy(s => s.SampleSizeId)];
        }

        private async Task<List<DueReview>> LoadAsync(CancellationToken cancellationToken)
        {
            var result = new List<DueReview>();
            foreach (var (sampleSize, review, number, year, tradeCount, _) in await LoadReviewedAsync(cancellationToken))
            {
                var reviews = ReviewSchedule.Due(tradeCount, review);
                if (reviews.Count == 0) continue;

                result.Add(new DueReview(
                    sampleSize.Id, sampleSize.SampleSizeType, sampleSize.Strategy, sampleSize.TimeFrame,
                    number, tradeCount, reviews) { Year = year });
            }

            return result;
        }

        private sealed record ReviewedSampleSize(
            SampleSize SampleSize, Review Review, int Number, int? Year, int TradeCount, (DateOnly First, DateOnly Last)? Dates);

        /// <summary>Every sample size with a review record, research left out, with its number, year and trades.</summary>
        private async Task<List<ReviewedSampleSize>> LoadReviewedAsync(CancellationToken cancellationToken)
        {
            var sampleSizes = await _db.SampleSizes.AsNoTracking()
                .Include(s => s.Review)
                .Where(s => s.SampleSizeType != SampleSizeType.Research)
                .ToListAsync(cancellationToken);

            // Numbered among all of them, as the Trades page and the Data check do.
            var years = await SampleSizeYears.LoadAsync(_db, await _settings.GetYearsAsync(cancellationToken), cancellationToken);
            var numbers = SampleSizeNumbering.Number(sampleSizes, years);

            var trades = (await _db.Set<BaseTrade>().AsNoTracking()
                    .GroupBy(t => t.SampleSizeId)
                    .Select(g => new { SampleSizeId = g.Key, Count = g.Count(), First = g.Min(t => t.Date), Last = g.Max(t => t.Date) })
                    .ToListAsync(cancellationToken))
                .ToDictionary(x => x.SampleSizeId);

            var result = new List<ReviewedSampleSize>();
            foreach (var sampleSize in sampleSizes)
            {
                if (sampleSize.Review is null) continue;

                var ofSampleSize = trades.GetValueOrDefault(sampleSize.Id);
                result.Add(new ReviewedSampleSize(
                    sampleSize, sampleSize.Review, numbers.GetValueOrDefault(sampleSize.Id), years.YearOf(sampleSize.Id),
                    ofSampleSize?.Count ?? 0, ofSampleSize is null ? null : (ofSampleSize.First, ofSampleSize.Last)));
            }

            return result;
        }
    }
}
