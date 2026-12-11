using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Data;

/// <summary>Brings the database up to this build's model when the app starts.</summary>
public static class DatabaseStart
{
    public const string ResetSetting = "Database:ResetIfMismatched";

    /// <summary>
    /// Applies the migrations this build has. Three cases where the database holds migrations this build does not know:
    /// <list type="bullet">
    /// <item>Every migration this build knows is applied and the database merely has newer ones: an older build was
    /// deployed again (a rollback). Newer migrations only add, so this build runs on that schema: a warning, and on.</item>
    /// <item>Some of this build's migrations are missing too: the database was made by an older line of migrations
    /// that was replaced. Without <see cref="ResetSetting"/> the app refuses to start and says why, so nobody loses data.</item>
    /// <item>With <see cref="ResetSetting"/> true, outside Production only, its tables are dropped and it is built again.
    /// In Production the setting is refused: a reset there is never what anybody wants.</item>
    /// </list>
    /// </summary>
    public static async Task PrepareAsync(AppDbContext db, IConfiguration config, ILogger logger, IHostEnvironment? environment = null,
        CancellationToken ct = default)
    {
        var known = db.Database.GetMigrations().ToList();
        var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
        var strangers = applied.Where(id => !known.Contains(id)).ToList();

        if (strangers.Count > 0)
        {
            var missing = known.Where(id => !applied.Contains(id)).ToList();
            if (missing.Count == 0)
            {
                logger.LogWarning(
                    "The database has migrations newer than this build ({Migrations}); it looks like a rollback. Starting on the newer schema",
                    string.Join(", ", strangers));
                return;
            }

            if (!config.GetValue<bool>(ResetSetting))
                throw new InvalidOperationException(
                    $"The database holds migrations this version does not know ({string.Join(", ", strangers)}). " +
                    $"It was made by an older line of migrations. To drop its tables and build it again, start once with {ResetSetting.Replace(":", "__")}=true " +
                    "(not possible in Production), then remove the setting.");
            if (environment is null || environment.IsProduction())
                throw new InvalidOperationException(
                    $"{ResetSetting.Replace(":", "__")} is set, but a database reset is never done in Production. Remove the setting; " +
                    "to rebuild a database, do it by hand or from a non-Production environment.");

            logger.LogWarning("Database reset: dropping every table (unknown migrations {Migrations}) and building it again", string.Join(", ", strangers));
            await db.Database.ExecuteSqlRawAsync("DROP SCHEMA public CASCADE; CREATE SCHEMA public;", ct);
        }

        await db.Database.MigrateAsync(ct);
    }
}
