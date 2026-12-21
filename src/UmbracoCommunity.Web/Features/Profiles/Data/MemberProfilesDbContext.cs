using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Slugs;
using UmbracoCommunity.Web.Features.SeasonCards.Data;

namespace UmbracoCommunity.Web.Features.Profiles.Data;

public class MemberProfilesDbContext : DbContext
{
    public MemberProfilesDbContext(DbContextOptions<MemberProfilesDbContext> options)
        : base(options)
    {
    }

    public DbSet<MemberProfileEntity> MemberProfiles { get; set; } = null!;
    public DbSet<MemberFeedEntity> MemberFeeds { get; set; } = null!;
    public DbSet<ProfileMatchEntity> ProfileMatches { get; set; } = null!;
    public DbSet<MemberPinnedItemEntity> MemberPinnedItems { get; set; } = null!;
    public DbSet<MemberActivityEntryEntity> MemberActivityEntries { get; set; } = null!;
    public DbSet<ProfileTimelinePreviewEntity> ProfileTimelinePreviews { get; set; } = null!;
    public DbSet<SocialPostJudgmentEntity> SocialPostJudgments { get; set; } = null!;
    public DbSet<DeletedAccountEntity> DeletedAccounts { get; set; } = null!;
    public DbSet<BlockedAccountEntity> BlockedAccounts { get; set; } = null!;
    public DbSet<ProfileFeedItemEntity> ProfileFeedItems { get; set; } = null!;
    public DbSet<SeasonCardEntity> SeasonCards { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MemberProfileEntity>(entity =>
        {
            entity.ToTable("MemberProfiles");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.GitHubHandle).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Slug).IsRequired().HasMaxLength(ProfileSlug.ColumnLength);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.DisplayNameOverride).HasMaxLength(200);
            entity.Property(e => e.Headline).HasMaxLength(200);
            entity.Property(e => e.Bio).HasMaxLength(1000);
            entity.Property(e => e.GitHubBio).HasMaxLength(1000);
            entity.Property(e => e.GitHubCompany).HasMaxLength(200);
            entity.Property(e => e.PlatformProfileId).HasMaxLength(100);
            entity.Property(e => e.PrivacyPolicyVersion).HasMaxLength(50);

            entity.HasIndex(e => e.MemberKey).IsUnique();
            entity.HasIndex(e => e.GitHubHandle);
            entity.HasIndex(e => e.Slug);

            entity.HasMany(e => e.Feeds)
                .WithOne(f => f.MemberProfile!)
                .HasForeignKey(f => f.MemberProfileId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.PinnedItems)
                .WithOne(p => p.MemberProfile!)
                .HasForeignKey(p => p.MemberProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        });


        modelBuilder.Entity<MemberPinnedItemEntity>(entity =>
        {
            entity.ToTable("MemberPinnedItems");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ActivityId).IsRequired().HasMaxLength(ProfileDisplay.MaxActivityIdLength);
            entity.Property(e => e.Reason).HasMaxLength(ProfileDisplay.MaxPinReasonLength);
            entity.Property(e => e.Group).HasMaxLength(MemberPinnedItemEntity.MaxGroupLength);
            entity.Property(e => e.Title).HasMaxLength(MemberPinnedItemEntity.MaxTitleLength);
            entity.Property(e => e.Url).HasMaxLength(MemberPinnedItemEntity.MaxUrlLength);
            entity.Property(e => e.Description).HasMaxLength(MemberPinnedItemEntity.MaxDescriptionLength);
            entity.Property(e => e.Source).HasMaxLength(MemberPinnedItemEntity.MaxSourceLength);

            entity.HasIndex(e => e.MemberProfileId);
        });

        modelBuilder.Entity<MemberActivityEntryEntity>(entity =>
        {
            entity.ToTable("MemberActivityEntries");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Kind).IsRequired().HasMaxLength(MemberActivityEntryEntity.MaxKindLength);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(MemberActivityEntryEntity.MaxTitleLength);
            entity.Property(e => e.Url).IsRequired().HasMaxLength(MemberActivityEntryEntity.MaxUrlLength);
            entity.Property(e => e.Description).HasMaxLength(MemberActivityEntryEntity.MaxDescriptionLength);
            entity.Property(e => e.RejectionReason).HasMaxLength(MemberActivityEntryEntity.MaxReasonLength);
            entity.Property(e => e.ImagePath).HasMaxLength(MemberActivityEntryEntity.MaxImagePathLength);
            entity.Property(e => e.DecidedByUserName).HasMaxLength(200);

            entity.HasOne(e => e.MemberProfile)
                .WithMany()
                .HasForeignKey(e => e.MemberProfileId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => e.MemberProfileId);
            entity.HasIndex(e => e.State);
        });

        modelBuilder.Entity<ProfileTimelinePreviewEntity>(entity =>
        {
            entity.ToTable("ProfileTimelinePreviews");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.PageUrlHash).IsRequired().HasMaxLength(ProfileTimelinePreviewEntity.UrlHashLength);
            entity.Property(e => e.PageUrl).IsRequired().HasMaxLength(ProfileTimelinePreviewEntity.MaxUrlLength);
            entity.Property(e => e.ImageUrl).IsRequired().HasMaxLength(ProfileTimelinePreviewEntity.MaxUrlLength);
            entity.Property(e => e.Description).HasMaxLength(ProfileTimelinePreviewEntity.MaxDescriptionLength);

            entity.HasIndex(e => e.PageUrlHash).IsUnique();
        });

        modelBuilder.Entity<SocialPostJudgmentEntity>(entity =>
        {
            entity.ToTable("SocialPostJudgments");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.PairKey).IsRequired().HasMaxLength(SocialPostJudgmentEntity.MaxPairKeyLength);

            entity.HasIndex(e => e.PairKey).IsUnique();
        });

        modelBuilder.Entity<DeletedAccountEntity>(entity =>
        {
            entity.ToTable("DeletedAccounts");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.GitHubHandle).IsRequired().HasMaxLength(DeletedAccountEntity.MaxGitHubHandleLength);
            entity.Property(e => e.PlatformProfileId).HasMaxLength(DeletedAccountEntity.MaxPlatformProfileIdLength);

            entity.HasIndex(e => e.GitHubHandle);
        });

        modelBuilder.Entity<BlockedAccountEntity>(entity =>
        {
            entity.ToTable("BlockedAccounts");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.GitHubUserId).HasMaxLength(BlockedAccountEntity.MaxGitHubUserIdLength);
            entity.Property(e => e.GitHubHandle).IsRequired().HasMaxLength(BlockedAccountEntity.MaxGitHubHandleLength);
            entity.Property(e => e.Reason).HasMaxLength(BlockedAccountEntity.MaxReasonLength);
            entity.Property(e => e.BlockedBy).HasMaxLength(BlockedAccountEntity.MaxBlockedByLength);

            // One block per GitHub account; handle-only blocks (no id) don't take part. Bracket quoting works on both
            // SQL Server and SQLite.
            entity.HasIndex(e => e.GitHubUserId).IsUnique().HasFilter("[GitHubUserId] IS NOT NULL");
            entity.HasIndex(e => e.GitHubHandle);
        });

        modelBuilder.Entity<ProfileFeedItemEntity>(entity =>
        {
            entity.ToTable("ProfileFeedItems");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.ActivityId).IsRequired().HasMaxLength(ProfileFeedItemEntity.MaxActivityIdLength);
            entity.Property(e => e.Group).IsRequired().HasMaxLength(ProfileFeedItemEntity.MaxGroupLength);
            entity.Property(e => e.IconKey).IsRequired().HasMaxLength(ProfileFeedItemEntity.MaxIconKeyLength);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(ProfileFeedItemEntity.MaxTitleLength);
            entity.Property(e => e.Url).HasMaxLength(ProfileFeedItemEntity.MaxUrlLength);
            entity.Property(e => e.Meta).HasMaxLength(ProfileFeedItemEntity.MaxMetaLength);
            entity.Property(e => e.ImageUrl).HasMaxLength(ProfileFeedItemEntity.MaxUrlLength);
            entity.Property(e => e.PreviewSourceUrl).HasMaxLength(ProfileFeedItemEntity.MaxUrlLength);

            entity.HasIndex(e => new { e.MemberKey, e.ActivityId }).IsUnique();
            entity.HasIndex(e => new { e.DateUtc, e.Id });
            entity.HasIndex(e => new { e.MemberKey, e.Group, e.DateUtc });

            // The Community activity block reads the newest feed items: without this, every read sorted the whole table.
            entity.HasIndex(e => new { e.InFeed, e.DateUtc, e.Id });
        });

        modelBuilder.Entity<SeasonCardEntity>(entity =>
        {
            entity.ToTable("SeasonCards");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.AnimalName).IsRequired().HasMaxLength(SeasonCardEntity.MaxAnimalNameLength);
            entity.Property(e => e.AnimalKind).HasMaxLength(SeasonCardEntity.MaxAnimalKindLength);
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(SeasonCardEntity.MaxReasonLength);
            entity.Property(e => e.Svg).IsRequired();
            entity.Property(e => e.Story).HasMaxLength(SeasonCardEntity.MaxStoryLength);
            entity.Property(e => e.ShareId).IsRequired().HasMaxLength(SeasonCardEntity.MaxShareIdLength);

            // Each place (1, 2, 3) once per member and season, also when two requests save at the same moment.
            entity.HasIndex(e => new { e.MemberKey, e.SeasonYear, e.Number }).IsUnique();
            entity.HasIndex(e => e.ShareId).IsUnique();
        });

        modelBuilder.Entity<MemberFeedEntity>(entity =>
        {
            entity.ToTable("MemberFeeds");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.Platform).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Url).IsRequired().HasMaxLength(2048);
            entity.Property(e => e.RemovedReason).HasMaxLength(500);
            entity.Property(e => e.LastPlatformSyncError).HasMaxLength(1000);
            entity.Property(e => e.PreviewTitle).HasMaxLength(200);
            entity.Property(e => e.PreviewImageUrl).HasMaxLength(2048);
            entity.Property(e => e.FaviconUrl).HasMaxLength(2048);

            entity.HasIndex(e => e.MemberProfileId);
        });

        modelBuilder.Entity<ProfileMatchEntity>(entity =>
        {
            entity.ToTable("ProfileMatches");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.SourceUrl).IsRequired().HasMaxLength(ProfileMatchEntity.MaxSourceUrlLength);
            entity.Property(e => e.SignalsJson).IsRequired().HasMaxLength(4000);
            entity.Property(e => e.DecidedByUserName).HasMaxLength(200);

            entity.HasOne(e => e.MemberProfile)
                .WithMany()
                .HasForeignKey(e => e.MemberProfileId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(e => new { e.MemberProfileId, e.SourceUrl }).IsUnique();
            entity.HasIndex(e => e.State);
        });
    }
}
