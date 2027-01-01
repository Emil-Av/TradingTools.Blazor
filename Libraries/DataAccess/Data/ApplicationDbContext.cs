using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Models;
using Models.Screenshots;
using Models.Tom;
using Models.Trades;
using Models.ViewModels;
using System.Linq;
using System.Text.Json;

namespace DataAccess.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        // When the class gets injected, the connection string is passed to the DbContext as a paramater in the constructor
        public ApplicationDbContext(DbContextOptions options) : base(options)
        {

        }

        public DbSet<ResearchCandleBracketing> ResearchCandleBracketing { get; set; }
        public DbSet<ResearchCradle> ResearchCradles { get; set; }
        public DbSet<BaseTrade> BaseTrades { get; set; }

        public DbSet<Trade> Trades { get; set; }

        public DbSet<ResearchFirstBarPullback> ResearchFirstBarPullbacks { get; set; }
        public DbSet<Journal> Journals { get; set; }

        public DbSet<Review> Reviews { get; set; }

        public DbSet<SampleSize> SampleSizes { get; set; }

        public DbSet<UserSettings> UserSettings { get; set; }

        public DbSet<SRS> SRS { get; set; }

        public DbSet<BrunchBreak> BrunchBreak { get; set; }

        public DbSet<Espresso> Espresso { get; set; }

        public DbSet<TradeAddOn> TradeAddOns { get; set; }

        public DbSet<InstrumentSpread> InstrumentSpreads { get; set; }

        public DbSet<AccountSetting> AccountSettings { get; set; }

        public DbSet<FundsChange> FundsChanges { get; set; }

        public DbSet<YearClosing> YearClosings { get; set; }

        public DbSet<AppPreference> AppPreferences { get; set; }

        public DbSet<CalculatorSetting> CalculatorSettings { get; set; }

        public DbSet<TomStream> TomStreams { get; set; }

        public DbSet<TomTrade> TomTrades { get; set; }

        public DbSet<Screenshot> Screenshots { get; set; }

        public DbSet<ScreenshotContent> ScreenshotContents { get; set; }

        public DbSet<ScreenshotImport> ScreenshotImports { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Provider-specific configuration for ScreenshotsUrls
            ConfigureScreenshots(modelBuilder);

            // TPT Configuration: Maps each derived class to its own table
            modelBuilder.Entity<BaseTrade>().ToTable("BaseTrades");
            modelBuilder.Entity<Trade>().ToTable("Trades");
            modelBuilder.Entity<ResearchFirstBarPullback>().ToTable("ResearchFirstBarPullbacks");
            modelBuilder.Entity<ResearchCradle>().ToTable("ResearchCradles");
            modelBuilder.Entity<ResearchCandleBracketing>().ToTable("ResearchCandleBracketing");
            modelBuilder.Entity<SRS>().ToTable("SRS");
            modelBuilder.Entity<BrunchBreak>().ToTable("BrunchBreak");
            modelBuilder.Entity<Espresso>().ToTable("Espresso");

            // Configure the primary key inheritance (TPT) - derived -> BaseTrade (shared PK)
            modelBuilder.Entity<Trade>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<Trade>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<ResearchCradle>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<ResearchCradle>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<ResearchFirstBarPullback>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<ResearchFirstBarPullback>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<ResearchCandleBracketing>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<ResearchCandleBracketing>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<SRS>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<SRS>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<BrunchBreak>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<BrunchBreak>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<Espresso>()
                .HasOne<BaseTrade>()
                .WithOne()
                .HasForeignKey<Espresso>(t => t.Id)
                .OnDelete(DeleteBehavior.NoAction);


            // Include SampleSize relationship on BaseTrade
            modelBuilder.Entity<BaseTrade>()
                .HasOne(b => b.SampleSize)
                .WithMany()
                .HasForeignKey(b => b.SampleSizeId)
                .OnDelete(DeleteBehavior.NoAction);

            // Add-ons belong to their trade: deleting the trade deletes them.
            modelBuilder.Entity<TradeAddOn>().ToTable("TradeAddOns");
            modelBuilder.Entity<BaseTrade>()
                .HasMany(b => b.AddOns)
                .WithOne()
                .HasForeignKey(a => a.BaseTradeId)
                .OnDelete(DeleteBehavior.Cascade);

            // Settings: one spread per instrument, one start amount per account and year.
            modelBuilder.Entity<InstrumentSpread>().HasIndex(s => s.Symbol).IsUnique();
            modelBuilder.Entity<AccountSetting>().HasIndex(a => new { a.AccountType, a.Year }).IsUnique();
            modelBuilder.Entity<YearClosing>().HasIndex(y => y.Year).IsUnique();
            modelBuilder.Entity<FundsChange>().HasIndex(f => new { f.AccountType, f.Date });

            // Tom: the streams of Tom and Andi and the trades they took in them; a stream's trades go with it.
            modelBuilder.Entity<TomStream>()
                .HasMany(s => s.Trades)
                .WithOne()
                .HasForeignKey(t => t.TomStreamId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<TomStream>().HasIndex(s => s.Date);

            ConfigureScreenshotTables(modelBuilder);
        }

        /// <summary>
        /// Screenshots in the database: the metadata (owner, position, file name) in Screenshots, the image in
        /// ScreenshotContents with the same Id. Each screenshot belongs to exactly one trade - of the journal or a
        /// Tom trade - and is deleted with it, its content with it.
        /// </summary>
        private static void ConfigureScreenshotTables(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Screenshot>(screenshot =>
            {
                screenshot.ToTable("Screenshots", t => t.HasCheckConstraint(
                    "CK_Screenshots_OneOwner", "(\"BaseTradeId\" IS NULL) <> (\"TomTradeId\" IS NULL)"));
                screenshot.Property(s => s.FileName).IsRequired();
                screenshot.HasIndex(s => new { s.BaseTradeId, s.Position }).IsUnique();
                screenshot.HasIndex(s => new { s.TomTradeId, s.Position }).IsUnique();
                screenshot.HasOne(s => s.Content)
                    .WithOne()
                    .HasForeignKey<ScreenshotContent>(c => c.Id)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ScreenshotContent>(content =>
            {
                content.ToTable("ScreenshotContents");
                content.Property(c => c.Id).ValueGeneratedNever();
                content.Property(c => c.Data).IsRequired();
            });

            modelBuilder.Entity<BaseTrade>()
                .HasMany(b => b.Screenshots)
                .WithOne()
                .HasForeignKey(s => s.BaseTradeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<TomTrade>()
                .HasMany(t => t.Screenshots)
                .WithOne()
                .HasForeignKey(s => s.TomTradeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ScreenshotImport>().ToTable("ScreenshotImports");
        }

        private void ConfigureScreenshots(ModelBuilder modelBuilder)
        {
            ConfigureScreenshotList<BaseTrade>(modelBuilder, b => b.ScreenshotsUrls);
            ConfigureScreenshotList<TomTrade>(modelBuilder, t => t.ScreenshotsUrls);
        }

        private void ConfigureScreenshotList<TEntity>(ModelBuilder modelBuilder, System.Linq.Expressions.Expression<Func<TEntity, List<string>?>> property)
            where TEntity : class
        {
            var providerName = Database.ProviderName;

            if (providerName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
            {
                var propertyBuilder = modelBuilder.Entity<TEntity>()
                    .Property(property)
                    .HasColumnType("jsonb")
                    .HasConversion(
                        v => JsonSerializer.Serialize(v ?? new List<string>(), (JsonSerializerOptions)null),
                        v => string.IsNullOrWhiteSpace(v)
                            ? new List<string>()
                            : JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions)null) ?? new List<string>());

                propertyBuilder.Metadata.SetValueComparer(
                    new ValueComparer<List<string>>(
                        (c1, c2) => (c1 == null && c2 == null) || (c1 != null && c2 != null && c1.SequenceEqual(c2)),
                        c => c == null
                            ? 0
                            : c.Aggregate(0, (acc, value) => HashCode.Combine(acc, value == null ? 0 : value.GetHashCode())),
                        c => c == null ? null : c.ToList()));
            }
            else
            {
                modelBuilder.Entity<TEntity>()
                    .PrimitiveCollection(property);
            }
        }
    }
}
