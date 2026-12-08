using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Umbraco.Community.NotFoundTracker.Configuration;
using Umbraco.Community.NotFoundTracker.Infrastructure;
using Umbraco.Community.NotFoundTracker.Matching;
using Umbraco.Community.NotFoundTracker.Models.Entities;

namespace Umbraco.Community.NotFoundTracker.Tests;

public class AutoPresetSeedingServiceTests : IDisposable
{
    private readonly Microsoft.Data.Sqlite.SqliteConnection _connection;
    private readonly DbContextOptions<NotFoundTrackerDbContext> _dbOptions;

    public AutoPresetSeedingServiceTests()
    {
        _connection = new Microsoft.Data.Sqlite.SqliteConnection("Filename=:memory:");
        _connection.Open();
        _dbOptions = new DbContextOptionsBuilder<NotFoundTrackerDbContext>().UseSqlite(_connection).Options;
        using var ctx = new NotFoundTrackerDbContext(_dbOptions);
        ctx.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private NotFoundTrackerDbContext Ctx() => new(_dbOptions);

    private (AutoPresetSeedingService service, IgnoreRuleMatcher matcher) Build(NotFoundTrackerOptions opts)
    {
        var factory = new TestFactory(_dbOptions);
        var loader = new IgnoreRuleLoader(factory);
        var matcher = new IgnoreRuleMatcher(loader);
        var service = new AutoPresetSeedingService(
            factory,
            matcher,
            new OptionsWrapper<NotFoundTrackerOptions>(opts),
            NullLogger<AutoPresetSeedingService>.Instance);
        return (service, matcher);
    }

    [Fact]
    public async Task Seeds_all_built_in_preset_entries_when_table_is_empty()
    {
        var (service, _) = Build(new NotFoundTrackerOptions { SeedAutoPreset = true });

        await service.SeedAndReconcileAsync(CancellationToken.None);

        using var verify = Ctx();
        var rows = await verify.NotFoundIgnoreRules.ToListAsync();
        Assert.Equal(DefaultIgnoreRules.All.Count, rows.Count);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(IgnoreRuleSource.AutoPreset, r.Source));
        Assert.Contains(rows, r => r.Path == "/wp-admin" && r.MatchType == IgnoreMatchType.PathPrefix);
    }

    [Fact]
    public async Task Does_not_re_insert_already_present_preset_entries()
    {
        // Seed once.
        var (service1, _) = Build(new NotFoundTrackerOptions { SeedAutoPreset = true });
        await service1.SeedAndReconcileAsync(CancellationToken.None);

        var initialCount = await Ctx().NotFoundIgnoreRules.CountAsync();

        // Seed again — same defaults, should be no-ops.
        var (service2, _) = Build(new NotFoundTrackerOptions { SeedAutoPreset = true });
        await service2.SeedAndReconcileAsync(CancellationToken.None);

        Assert.Equal(initialCount, (await Ctx().NotFoundIgnoreRules.CountAsync()));
    }

    [Fact]
    public async Task Editor_deleted_AutoPreset_entries_are_not_re_inserted()
    {
        // Seed first run.
        var (service1, _) = Build(new NotFoundTrackerOptions { SeedAutoPreset = true });
        await service1.SeedAndReconcileAsync(CancellationToken.None);

        // Editor deletes /wp-admin from the dashboard.
        using (var ctx = Ctx())
        {
            var wpAdmin = await ctx.NotFoundIgnoreRules.FirstAsync(r => r.Path == "/wp-admin");
            ctx.NotFoundIgnoreRules.Remove(wpAdmin);
            await ctx.SaveChangesAsync();
        }

        // Restart: seeding runs again. /wp-admin must stay deleted.
        var (service2, _) = Build(new NotFoundTrackerOptions { SeedAutoPreset = true });
        await service2.SeedAndReconcileAsync(CancellationToken.None);

        using var verify = Ctx();
        Assert.False((await verify.NotFoundIgnoreRules.AnyAsync(r => r.Path == "/wp-admin")));
    }

    [Fact]
    public async Task SeedAutoPreset_false_skips_built_in_preset()
    {
        var (service, _) = Build(new NotFoundTrackerOptions { SeedAutoPreset = false });

        await service.SeedAndReconcileAsync(CancellationToken.None);

        Assert.Equal(0, (await Ctx().NotFoundIgnoreRules.CountAsync()));
    }

    [Fact]
    public async Task Refreshes_matcher_after_seeding()
    {
        var (service, matcher) = Build(new NotFoundTrackerOptions { SeedAutoPreset = true });

        await service.SeedAndReconcileAsync(CancellationToken.None);

        // Built-in preset includes /wp-admin as a PathPrefix rule.
        Assert.True(matcher.IsIgnored("any-host", "/wp-admin"));
        Assert.True(matcher.IsIgnored("any-host", "/wp-admin/login"));
        Assert.False(matcher.IsIgnored("any-host", "/legit"));
    }

    [Fact]
    public async Task Config_rules_are_inserted_with_ConfigSeeded_source()
    {
        var opts = new NotFoundTrackerOptions
        {
            SeedAutoPreset = false,  // isolate: only test config branch
            AdditionalAutoPresetRules =
            {
                new AutoPresetRuleConfig { Path = "/legacy", MatchType = "PathPrefix" },
                new AutoPresetRuleConfig { Path = "/secret.html", MatchType = "Exact", Hostname = "site-a.example" },
            }
        };
        var (service, _) = Build(opts);

        await service.SeedAndReconcileAsync(CancellationToken.None);

        using var verify = Ctx();
        var rows = await verify.NotFoundIgnoreRules.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(IgnoreRuleSource.ConfigSeeded, r.Source));

        Assert.Contains(rows, r => r.Path == "/legacy" && r.MatchType == IgnoreMatchType.PathPrefix && r.Hostname == null);
        Assert.Contains(rows, r => r.Path == "/secret.html" && r.MatchType == IgnoreMatchType.Exact && r.Hostname == "site-a.example");
    }

    [Fact]
    public async Task Config_rule_removed_from_config_is_deleted_on_next_boot()
    {
        // First boot: config has /legacy.
        var (service1, _) = Build(new NotFoundTrackerOptions
        {
            SeedAutoPreset = false,
            AdditionalAutoPresetRules = { new AutoPresetRuleConfig { Path = "/legacy", MatchType = "PathPrefix" } }
        });
        await service1.SeedAndReconcileAsync(CancellationToken.None);

        Assert.True((await Ctx().NotFoundIgnoreRules.AnyAsync(r => r.Path == "/legacy")));

        // Second boot: /legacy removed from config.
        var (service2, _) = Build(new NotFoundTrackerOptions
        {
            SeedAutoPreset = false,
            AdditionalAutoPresetRules = { }  // empty
        });
        await service2.SeedAndReconcileAsync(CancellationToken.None);

        Assert.False((await Ctx().NotFoundIgnoreRules.AnyAsync(r => r.Path == "/legacy")));
    }

    [Fact]
    public async Task UserDefined_rule_with_same_path_as_config_is_not_clobbered()
    {
        // Editor manually added /shared with Source=UserDefined.
        using (var ctx = Ctx())
        {
            ctx.NotFoundIgnoreRules.Add(new NotFoundIgnoreRuleEntity
            {
                Hostname = null,
                MatchType = IgnoreMatchType.PathPrefix,
                Path = "/shared",
                Source = IgnoreRuleSource.UserDefined,
                CreatedUtc = DateTime.UtcNow,
            });
            await ctx.SaveChangesAsync();
        }

        // Config also declares /shared.
        var (service, _) = Build(new NotFoundTrackerOptions
        {
            SeedAutoPreset = false,
            AdditionalAutoPresetRules =
            {
                new AutoPresetRuleConfig { Path = "/shared", MatchType = "PathPrefix" }
            }
        });
        await service.SeedAndReconcileAsync(CancellationToken.None);

        using var verify = Ctx();
        var rows = await verify.NotFoundIgnoreRules.Where(r => r.Path == "/shared").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, r => r.Source == IgnoreRuleSource.UserDefined);
        Assert.Single(rows, r => r.Source == IgnoreRuleSource.ConfigSeeded);
    }

    [Fact]
    public async Task AutoPreset_rule_with_same_path_as_config_remains_separate()
    {
        // First boot: built-in preset seeded /wp-admin. Then config adds /wp-admin too.
        var (service, _) = Build(new NotFoundTrackerOptions
        {
            SeedAutoPreset = true,
            AdditionalAutoPresetRules =
            {
                new AutoPresetRuleConfig { Path = "/wp-admin", MatchType = "PathPrefix" }
            }
        });
        await service.SeedAndReconcileAsync(CancellationToken.None);

        using var verify = Ctx();
        var rows = await verify.NotFoundIgnoreRules.Where(r => r.Path == "/wp-admin").ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, r => r.Source == IgnoreRuleSource.AutoPreset);
        Assert.Single(rows, r => r.Source == IgnoreRuleSource.ConfigSeeded);
    }

    [Fact]
    public async Task Invalid_match_type_in_config_throws_at_startup()
    {
        var (service, _) = Build(new NotFoundTrackerOptions
        {
            SeedAutoPreset = false,
            AdditionalAutoPresetRules =
            {
                new AutoPresetRuleConfig { Path = "/foo", MatchType = "Regex" }
            }
        });

        var act = async () => await service.SeedAndReconcileAsync(CancellationToken.None);

        var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(act);
        Assert.Matches("Regex.*Exact.*PathPrefix", ex.Message);
    }

    private sealed class TestFactory : IDbContextFactory<NotFoundTrackerDbContext>
    {
        private readonly DbContextOptions<NotFoundTrackerDbContext> _options;
        public TestFactory(DbContextOptions<NotFoundTrackerDbContext> options) => _options = options;
        public NotFoundTrackerDbContext CreateDbContext() => new(_options);
    }
}
