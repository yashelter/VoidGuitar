using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Storage;

/// <summary>
/// Offline-first SQLite EF Core database context mapping all 18 domain entities from VoidGuitar.Core.
/// </summary>
public sealed class VoidGuitarDbContext : DbContext
{
    internal DbSet<DeletedSong> DeletedSongs => Set<DeletedSong>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<DeviceSettings> DeviceSettings => Set<DeviceSettings>();
    public DbSet<Chord> Chords => Set<Chord>();
    public DbSet<ChordShape> ChordShapes => Set<ChordShape>();
    public DbSet<ChordSkill> ChordSkills => Set<ChordSkill>();
    public DbSet<ChordTransitionSkill> ChordTransitionSkills => Set<ChordTransitionSkill>();
    public DbSet<TheoryTopic> TheoryTopics => Set<TheoryTopic>();
    public DbSet<TheorySkill> TheorySkills => Set<TheorySkill>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<ExerciseProgress> ExerciseProgresses => Set<ExerciseProgress>();
    public DbSet<Song> Songs => Set<Song>();
    public DbSet<SongFile> SongFiles => Set<SongFile>();
    public DbSet<SongSection> SongSections => Set<SongSection>();
    public DbSet<SongProgress> SongProgresses => Set<SongProgress>();
    public DbSet<PracticeSession> PracticeSessions => Set<PracticeSession>();
    public DbSet<PracticeAttempt> PracticeAttempts => Set<PracticeAttempt>();
    public DbSet<PracticePlan> PracticePlans => Set<PracticePlan>();

    public VoidGuitarDbContext(DbContextOptions<VoidGuitarDbContext> options)
        : base(options)
    {
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.IgnoreAny<RepertoireEntry>();
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
        configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<NullableUtcDateTimeOffsetConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Value objects / nested DTOs serialized as JSON columns, never standalone tables
        modelBuilder.Ignore<StringFretFinger>();
        modelBuilder.Ignore<BarreDefinition>();
        modelBuilder.Ignore<ExerciseStep>();
        modelBuilder.Ignore<PracticePlanBlock>();
        modelBuilder.Entity<SongFile>().Ignore(file => file.Content);
        modelBuilder.Ignore<Tuning>();

        ConfigureUsers(modelBuilder);
        ConfigureSettings(modelBuilder);
        ConfigureChords(modelBuilder);
        ConfigureTheory(modelBuilder);
        ConfigureExercises(modelBuilder);
        ConfigureSongs(modelBuilder);
        ConfigurePractice(modelBuilder);
        ConfigureSyncTrackingShadowProperties(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplySyncAndTimestampMetadata();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplySyncAndTimestampMetadata();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static void ConfigureUsers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Id).ValueGeneratedNever();
            entity.Property(u => u.DisplayName).IsRequired().HasMaxLength(200);
            entity.Property(u => u.Email).HasMaxLength(320);
            entity.Property(u => u.ExternalAuthId).HasMaxLength(256);
            entity.HasIndex(u => u.Email);
        });
    }

    private static void ConfigureSettings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserSettings>(entity =>
        {
            entity.ToTable("UserSettings");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.ActiveTuningId).IsRequired().HasMaxLength(64);
            ConfigureJsonProperty(entity.Property(s => s.ExcludedChordIds));
            ConfigureJsonProperty(entity.Property(s => s.PrioritizedChordIds));
            entity.Property<string?>(StorageShadowProperties.CustomTuningsJson);
            entity.HasIndex(s => s.UserId).IsUnique();
        });

        modelBuilder.Entity<DeviceSettings>(entity =>
        {
            entity.ToTable("DeviceSettings");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Id).ValueGeneratedNever();
            entity.Property(d => d.DeviceId).IsRequired().HasMaxLength(128);
            entity.Property(d => d.DeviceName).IsRequired().HasMaxLength(200);
            entity.Property<long>(StorageShadowProperties.LastPullCursorTicks).HasDefaultValue(0L);
            entity.HasIndex(d => new { d.UserId, d.DeviceId }).IsUnique();
        });
    }

    private static void ConfigureChords(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Chord>(entity =>
        {
            entity.ToTable("Chords");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).ValueGeneratedNever().HasMaxLength(64);
            entity.Property(c => c.Symbol).IsRequired().HasMaxLength(64);
            entity.Property(c => c.RussianName).IsRequired().HasMaxLength(128);
            entity.Property(c => c.EnglishName).IsRequired().HasMaxLength(128);
            ConfigureJsonProperty(entity.Property(c => c.Notes));
            ConfigureJsonProperty(entity.Property(c => c.IntervalFormula));
            entity.Ignore(c => c.PrimaryShape);

            entity.HasMany(c => c.Shapes)
                .WithOne()
                .HasForeignKey(s => s.ChordId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(c => c.Symbol);
            entity.HasIndex(c => c.SortOrder);
        });

        modelBuilder.Entity<ChordShape>(entity =>
        {
            entity.ToTable("ChordShapes");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever().HasMaxLength(64);
            entity.Property(s => s.ChordId).IsRequired().HasMaxLength(64);
            entity.Property(s => s.Name).IsRequired().HasMaxLength(200);
            ConfigureJsonProperty(entity.Property(s => s.Positions));
            ConfigureJsonProperty(entity.Property(s => s.Barres));
            entity.Ignore(s => s.MutedStrings);
            entity.Ignore(s => s.OpenStrings);
            entity.Ignore(s => s.SoundingStrings);
            entity.Ignore(s => s.BassString);

            entity.HasIndex(s => new { s.ChordId, s.VariantIndex });
        });

        modelBuilder.Entity<ChordSkill>(entity =>
        {
            entity.ToTable("ChordSkills");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.ChordId).IsRequired().HasMaxLength(64);
            entity.Ignore(s => s.OverallMastery);

            entity.HasIndex(s => new { s.UserId, s.ChordId }).IsUnique();
        });

        modelBuilder.Entity<ChordTransitionSkill>(entity =>
        {
            entity.ToTable("ChordTransitionSkills");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Id).ValueGeneratedNever();
            entity.Property(t => t.FromChordId).IsRequired().HasMaxLength(64);
            entity.Property(t => t.ToChordId).IsRequired().HasMaxLength(64);
            entity.Ignore(t => t.SuccessRate);

            entity.HasIndex(t => new { t.UserId, t.FromChordId, t.ToChordId }).IsUnique();
            entity.HasIndex(t => new { t.FromChordId, t.ToChordId });
        });
    }

    private static void ConfigureTheory(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TheoryTopic>(entity =>
        {
            entity.ToTable("TheoryTopics");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Id).ValueGeneratedNever().HasMaxLength(64);
            entity.Property(t => t.Title).IsRequired().HasMaxLength(200);
            entity.Property(t => t.Description).IsRequired().HasMaxLength(1000);
            entity.Property(t => t.PrerequisiteTopicId).HasMaxLength(64);
            ConfigureJsonProperty(entity.Property(t => t.SupportedExerciseTypes));

            entity.HasIndex(t => t.StageOrder).IsUnique();
        });

        modelBuilder.Entity<TheorySkill>(entity =>
        {
            entity.ToTable("TheorySkills");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.TheoryTopicId).IsRequired().HasMaxLength(64);
            entity.Ignore(s => s.AccuracyRate);

            entity.HasIndex(s => new { s.UserId, s.TheoryTopicId }).IsUnique();
        });
    }

    private static void ConfigureExercises(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Exercise>(entity =>
        {
            entity.ToTable("Exercises");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever().HasMaxLength(64);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.TimeSignature).IsRequired().HasMaxLength(16);
            entity.Property(e => e.PatternNotation).IsRequired().HasMaxLength(500);
            entity.Property(e => e.VerificationCriteria).IsRequired().HasMaxLength(500);
            ConfigureJsonProperty(entity.Property(e => e.Steps));

            entity.HasIndex(e => new { e.Category, e.SortOrder });
        });

        modelBuilder.Entity<ExerciseProgress>(entity =>
        {
            entity.ToTable("ExerciseProgresses");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.Property(p => p.ExerciseId).IsRequired().HasMaxLength(64);

            entity.HasIndex(p => new { p.UserId, p.ExerciseId }).IsUnique();
        });
    }

    private static void ConfigureSongs(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Song>(entity =>
        {
            entity.ToTable("Songs");
            entity.Property(song => song.Repertoire).HasConversion(
                value => System.Text.Json.JsonSerializer.Serialize(value, System.Text.Json.JsonSerializerOptions.Default),
                json => System.Text.Json.JsonSerializer.Deserialize<RepertoireEntry>(json, System.Text.Json.JsonSerializerOptions.Default));
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.Title).IsRequired().HasMaxLength(256);
            entity.Property(s => s.Artist).IsRequired().HasMaxLength(256);
            entity.Property(s => s.TuningId).IsRequired().HasMaxLength(64);
            ConfigureJsonProperty(entity.Property(s => s.ChordSymbols));

            entity.HasMany(s => s.Files)
                .WithOne()
                .HasForeignKey(f => f.SongId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(s => s.Sections)
                .WithOne()
                .HasForeignKey(sec => sec.SongId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(s => new { s.UserId, s.Status });
            entity.HasIndex(s => new { s.UserId, s.UpdatedAtUtc });
        });

        modelBuilder.Entity<SongFile>(entity =>
        {
            entity.ToTable("SongFiles");
            entity.HasKey(f => f.Id);
            entity.Property(f => f.Id).ValueGeneratedNever();
            entity.Property(f => f.FileName).IsRequired().HasMaxLength(260);
            entity.Property(f => f.FileExtension).IsRequired().HasMaxLength(32);
            entity.Property(f => f.StoragePath).IsRequired().HasMaxLength(1024);

            entity.HasIndex(f => f.SongId);
        });

        modelBuilder.Entity<SongSection>(entity =>
        {
            entity.ToTable("SongSections");
            entity.HasKey(sec => sec.Id);
            entity.Property(sec => sec.Id).ValueGeneratedNever();
            entity.Property(sec => sec.Name).IsRequired().HasMaxLength(200);
            ConfigureJsonProperty(entity.Property(sec => sec.ChordSymbols));

            entity.HasIndex(sec => sec.SongId);
        });

        modelBuilder.Entity<SongProgress>(entity =>
        {
            entity.ToTable("SongProgresses");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();

            entity.HasIndex(p => new { p.UserId, p.SongId }).IsUnique();
        });
    }

    private static void ConfigurePractice(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PracticeSession>(entity =>
        {
            entity.ToTable("PracticeSessions");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.ModeName).HasMaxLength(128);

            entity.HasIndex(s => new { s.UserId, s.StartedAtUtc });
        });

        modelBuilder.Entity<PracticeAttempt>(entity =>
        {
            entity.ToTable("PracticeAttempts");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).ValueGeneratedNever();
            entity.Property(a => a.SubMode).HasMaxLength(128);
            entity.Property(a => a.TargetChordId).HasMaxLength(64);
            entity.Property(a => a.FromChordId).HasMaxLength(64);
            entity.Property(a => a.ToChordId).HasMaxLength(64);
            entity.Property(a => a.TheoryTopicId).HasMaxLength(64);
            entity.Property(a => a.ExerciseId).HasMaxLength(64);

            entity.HasIndex(a => a.Id).IsUnique();
            entity.HasIndex(a => new { a.UserId, a.CreatedAtUtc });
            entity.HasIndex(a => new { a.UserId, a.ModuleType });
            entity.HasIndex(a => new { a.UserId, a.FromChordId, a.ToChordId });
            entity.HasIndex(a => new { a.UserId, a.IsSynced });
        });

        modelBuilder.Entity<PracticePlan>(entity =>
        {
            entity.ToTable("PracticePlans");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            ConfigureJsonProperty(entity.Property(p => p.Blocks));

            entity.HasIndex(p => new { p.UserId, p.PlanDate });
        });
    }

    private static void ConfigureSyncTrackingShadowProperties(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var builder = modelBuilder.Entity(entityType.ClrType);

            if (entityType.FindProperty(StorageShadowProperties.UpdatedAtUtc) is null)
            {
                builder.Property<DateTimeOffset>(StorageShadowProperties.UpdatedAtUtc);
            }

            if (entityType.FindProperty(StorageShadowProperties.IsSynced) is null)
            {
                builder.Property<bool>(StorageShadowProperties.IsSynced).HasDefaultValue(false);
            }

            var defaultSyncState = entityType.ClrType == typeof(DeviceSettings)
                ? SyncState.LocalOnly
                : SyncState.Pending;

            builder.Property<SyncState>(StorageShadowProperties.SyncState)
                .HasDefaultValue(defaultSyncState);
        }
    }

    private static PropertyBuilder<T> ConfigureJsonProperty<T>(PropertyBuilder<T> propertyBuilder)
        where T : class, new()
    {
        propertyBuilder.HasConversion(new JsonValueConverter<T>(), new JsonValueComparer<T>());
        return propertyBuilder;
    }

    private void ApplySyncAndTimestampMetadata()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            if (entry.State == EntityState.Added &&
                entry.Metadata.FindPrimaryKey() is { Properties.Count: 1 } pk &&
                pk.Properties[0].ClrType == typeof(Guid))
            {
                var pkProp = entry.Property(pk.Properties[0].Name);
                if (pkProp.CurrentValue is Guid guid && guid == Guid.Empty)
                {
                    pkProp.CurrentValue = Guid.NewGuid();
                }
            }

            var updatedProp = entry.Property(StorageShadowProperties.UpdatedAtUtc);
            var hasDomainMutation = entry.State == EntityState.Added || HasNonSyncPropertyModifications(entry);
            if (updatedProp.Metadata.IsShadowProperty())
            {
                if ((entry.State == EntityState.Modified && hasDomainMutation && !updatedProp.IsModified) ||
                    (updatedProp.CurrentValue is DateTimeOffset dto && dto == default))
                {
                    updatedProp.CurrentValue = now;
                }
            }
            else if ((entry.State == EntityState.Modified && hasDomainMutation && !updatedProp.IsModified) ||
                     (updatedProp.CurrentValue is DateTimeOffset clrDto && clrDto == default))
            {
                updatedProp.CurrentValue = now;
            }

            var syncStateProp = entry.Property(StorageShadowProperties.SyncState);
            var isSyncedProp = entry.Property(StorageShadowProperties.IsSynced);

            if (entry.Entity is DeviceSettings)
            {
                isSyncedProp.CurrentValue = false;
                syncStateProp.CurrentValue = SyncState.LocalOnly;
                continue;
            }

            if (syncStateProp.IsModified)
            {
                // Preserve explicit SyncState assignment by caller (e.g., SyncAgentService)
                continue;
            }

            if (entry.State == EntityState.Added &&
                syncStateProp.CurrentValue is SyncState explicitAddState &&
                explicitAddState != SyncState.Pending)
            {
                // Preserve explicit SyncState (such as LocalOnly for seeded catalogs) on newly added entries
                continue;
            }

            var isSynced = isSyncedProp.CurrentValue is true;
            if (entry.State == EntityState.Modified && !isSyncedProp.IsModified)
            {
                // Any local mutation marks non-explicitly-synced records as pending re-sync
                isSynced = false;
                isSyncedProp.CurrentValue = false;
            }

            syncStateProp.CurrentValue = isSynced ? SyncState.Synced : SyncState.Pending;
        }
    }

    private static bool HasNonSyncPropertyModifications(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry) =>
        entry.Properties.Any(p =>
            p.IsModified &&
            p.Metadata.Name is not StorageShadowProperties.IsSynced
                and not StorageShadowProperties.SyncState
                and not StorageShadowProperties.LastPullCursorTicks);
}
