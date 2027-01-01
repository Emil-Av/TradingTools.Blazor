using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TradingTools.Blazor.Services.Screenshots;
using TradingTools.Blazor.Services.Validation;

namespace TradingTools.Blazor.Services.DataBackup
{
    /// <summary>
    /// Database export / import endpoints used by the Backup page. Plain HTTP endpoints rather than Blazor
    /// events: downloads and multi-hundred-MB uploads go straight through the browser, not over the
    /// SignalR circuit. Both require a signed-in user; the import is an antiforgery-protected
    /// form post (the Backup page renders the token).
    /// </summary>
    public static class BackupEndpoints
    {
        public const string PagePath = "/backup";

        /// <summary>No cap from the app itself - an nginx in front has its own (see docs/VPS-SETUP.md).</summary>
        private const long MaxUploadBytes = long.MaxValue;

        public static void MapBackupEndpoints(this IEndpointRouteBuilder app)
        {
            var group = app.MapGroup(PagePath).RequireAuthorization();

            group.MapGet("/export/database", ExportDatabase);

            group.MapPost("/import/database", ImportDatabase)
                .WithMetadata(new DisableRequestSizeLimitAttribute())
                .WithFormOptions(multipartBodyLengthLimit: MaxUploadBytes);
        }

        private static async Task<IResult> ExportDatabase(IDatabaseBackup backup, TimeProvider time, CancellationToken cancellationToken)
        {
            string file = TempFile(".dump");
            try
            {
                await backup.DumpAsync(file, cancellationToken);
            }
            catch (Exception ex)
            {
                TryDelete(file);
                return BackToPage(error: $"Database export failed: {ex.Message}");
            }

            return Results.File(OpenAndDeleteOnClose(file), "application/octet-stream", $"tradingtools-db-{Stamp(time)}.dump");
        }

        private static async Task<IResult> ImportDatabase(
            IFormFile? file,
            IDatabaseBackup backup,
            IDbContextFactory dbContextFactory,
            LegacyScreenshotMigration screenshotMigration,
            ScreenshotDatabaseImport screenshotImport,
            ITradeValidationMonitor validation,
            CancellationToken cancellationToken)
        {
            if (file is null || file.Length == 0) return BackToPage(error: "Choose a database dump file to import.");

            string temp = TempFile(Path.GetExtension(file.FileName));
            try
            {
                await using (var stream = File.Create(temp))
                {
                    await file.CopyToAsync(stream, cancellationToken);
                }

                await backup.RestoreAsync(temp, cancellationToken);
            }
            catch (Exception ex)
            {
                return BackToPage(error: $"Database import failed, nothing was changed: {ex.Message}");
            }
            finally
            {
                TryDelete(temp);
            }

            // A dump made before the latest database changes (e.g. before add-ons) is brought up to date,
            // in every environment - the app can't run against an older schema.
            try
            {
                await using var context = dbContextFactory.CreateDbContext();
                await context.Database.MigrateAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                return BackToPage(error: $"The database was imported, but updating it to the current version failed: {ex.Message}");
            }

            // An older dump may still use "ScreenshotsDev/..." paths.
            await screenshotMigration.RunAsync(cancellationToken);
            validation.RequestValidation();

            // A dump from before the screenshots moved into the database has only their paths: the files are read from
            // the old Screenshots folder, which is still on the server. A newer dump has the screenshots in it.
            string screenshots;
            try
            {
                var result = await screenshotImport.RunAsync(cancellationToken);
                screenshots = !result.Ran ? ""
                    : result.MissingPaths.Count == 0 ? $" {result.Imported} screenshot(s) moved from the Screenshots folder into the database."
                    : $" {result.Imported} screenshot(s) moved from the Screenshots folder into the database; {result.MissingPaths.Count} were not found there (see the log).";
            }
            catch (Exception ex)
            {
                return BackToPage(error: $"The database was imported, but moving its screenshots into it failed, nothing of them was moved: {ex.Message}");
            }

            return BackToPage(message: $"Database imported from {Path.GetFileName(file.FileName)}.{screenshots}");
        }

        private static IResult BackToPage(string? message = null, string? error = null)
        {
            var query = new Dictionary<string, string?>();
            if (message is not null) query["message"] = message;
            if (error is not null) query["error"] = error;
            return Results.LocalRedirect(Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(PagePath, query));
        }

        private static string TempFile(string extension) =>
            Path.Combine(Path.GetTempPath(), $"tradingtools-{Guid.NewGuid():N}{extension}");

        /// <summary>The temp file is removed as soon as the download stream is closed.</summary>
        private static FileStream OpenAndDeleteOnClose(string file) =>
            new(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);

        private static string Stamp(TimeProvider time) =>
            time.GetLocalNow().ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture);

        private static void TryDelete(string file)
        {
            try { File.Delete(file); } catch { /* temp file, best effort */ }
        }
    }
}
