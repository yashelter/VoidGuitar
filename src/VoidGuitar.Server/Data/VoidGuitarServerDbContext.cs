using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Serialization;

namespace VoidGuitar.Server.Data;

/// <summary>
/// Cloud sync database context supporting PostgreSQL (production) and SQLite (local/test fallback).
/// Never persists device-local hardware calibration (<see cref="DeviceSettings"/>).
/// </summary>
public sealed class VoidGuitarServerDbContext : DbContext
{
    public const string ServerSyncTicksShadow = "ServerSyncTicks";

    public DbSet<ServerUserAccount> Accounts => Set<ServerUserAccount>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<Song> Songs => Set<Song>();
    public DbSet<SongFile> SongFiles => Set<SongFile>();
    public DbSet<SongSection> SongSections => Set<SongSection>();
    public DbSet<ServerDeletedSong> DeletedSongs => Set<ServerDeletedSong>();
    public DbSet<ServerCustomChord> CustomChords => Set<ServerCustomChord>();
    public DbSet<PracticeRecord> PracticeRecords => Set<PracticeRecord>();
    public DbSet<PracticeAttempt> PracticeAttempts => Set<PracticeAttempt>();
    public DbSet<ChordSkill> ChordSkills => Set<ChordSkill>();
    public DbSet<ChordTransitionSkill> ChordTransitionSkills => Set<ChordTransitionSkill>();
    public DbSet<TheorySkill> TheorySkills => Set<TheorySkill>();
    public DbSet<ExerciseProgress> ExerciseProgresses => Set<ExerciseProgress>();
    public DbSet<SongProgress> SongProgresses => Set<SongProgress>();

    public VoidGuitarServerDbContext(DbContextOptions<VoidGuitarServerDbContext> options)
        : base(options)
    {
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.IgnoreAny<RepertoireEntry>();
        if (Database.IsNpgsql())
        {
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcOffsetConverter>();
            return;
        }
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
        configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<NullableUtcDateTimeOffsetConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Ignore<StringFretFinger>();
        modelBuilder.Ignore<BarreDefinition>();
        modelBuilder.Ignore<ExerciseStep>();
        modelBuilder.Ignore<PracticePlanBlock>();
        modelBuilder.Ignore<Tuning>();
        modelBuilder.Ignore<DeviceSettings>();
        modelBuilder.Entity<PracticeRecord>().HasKey(record => new { record.UserId, record.Id, record.Kind });

        modelBuilder.Entity<ServerUserAccount>(entity =>
        {
            entity.ToTable("Accounts");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).ValueGeneratedNever();
            entity.Property(a => a.Email).IsRequired().HasMaxLength(320);
            entity.Property(a => a.NormalizedEmail).IsRequired().HasMaxLength(320);
            entity.Property(a => a.DisplayName).IsRequired().HasMaxLength(200);
            entity.Property(a => a.PasswordHash).IsRequired();
            entity.HasIndex(a => a.NormalizedEmail).IsUnique();
        });

        modelBuilder.Entity<UserSettings>(entity =>
        {
            entity.ToTable("UserSettings");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.ActiveTuningId).IsRequired().HasMaxLength(64);
            ConfigureJsonProperty(entity.Property(s => s.ExcludedChordIds));
            ConfigureJsonProperty(entity.Property(s => s.PrioritizedChordIds));
            entity.Property<string?>(StorageShadowProperties.CustomTuningsJson);
            entity.Property<long>(ServerSyncTicksShadow).HasDefaultValue(0L);
            entity.HasIndex(s => s.UserId).IsUnique();
            entity.HasIndex(nameof(Core.Entities.UserSettings.UserId), ServerSyncTicksShadow);
        });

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
            entity.Property<long>(ServerSyncTicksShadow).HasDefaultValue(0L);

            entity.HasMany(s => s.Files)
                .WithOne()
                .HasForeignKey(f => f.SongId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(s => s.Sections)
                .WithOne()
                .HasForeignKey(sec => sec.SongId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(nameof(Song.UserId), ServerSyncTicksShadow);
        });

        modelBuilder.Entity<SongFile>(entity =>
        {
            entity.ToTable("SongFiles");
            entity.HasKey(f => f.Id);
            entity.Property(f => f.Id).ValueGeneratedNever();
            entity.HasIndex(f => f.SongId);
        });

        modelBuilder.Entity<SongSection>(entity =>
        {
            entity.ToTable("SongSections");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            ConfigureJsonProperty(entity.Property(s => s.ChordSymbols));
            entity.HasIndex(s => s.SongId);
        });

        modelBuilder.Entity<ServerDeletedSong>(entity =>
        {
            entity.ToTable("DeletedSongs");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Id).ValueGeneratedNever();
            entity.HasIndex(d => new { d.UserId, d.ServerSyncTicks });
        });

        modelBuilder.Entity<ServerCustomChord>(entity =>
        {
            entity.ToTable("CustomChords");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).ValueGeneratedNever();
            entity.Property(c => c.ChordId).IsRequired().HasMaxLength(64);
            entity.Property(c => c.ChordJson).IsRequired();
            entity.HasIndex(c => new { c.UserId, c.ChordId }).IsUnique();
            entity.HasIndex(c => new { c.UserId, c.ServerSyncTicks });
        });

        modelBuilder.Entity<PracticeAttempt>(entity =>
        {
            entity.ToTable("PracticeAttempts");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).ValueGeneratedNever();
            entity.Property<long>(ServerSyncTicksShadow).HasDefaultValue(0L);
            entity.HasIndex(a => a.Id).IsUnique();
            entity.HasIndex(nameof(PracticeAttempt.UserId), ServerSyncTicksShadow);
            entity.HasIndex(a => new { a.UserId, a.CreatedAtUtc });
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

        modelBuilder.Entity<TheorySkill>(entity =>
        {
            entity.ToTable("TheorySkills");
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Id).ValueGeneratedNever();
            entity.Property(s => s.TheoryTopicId).IsRequired().HasMaxLength(64);
            entity.Ignore(s => s.AccuracyRate);
            entity.HasIndex(s => new { s.UserId, s.TheoryTopicId }).IsUnique();
        });

        modelBuilder.Entity<ExerciseProgress>(entity =>
        {
            entity.ToTable("ExerciseProgresses");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.Property(p => p.ExerciseId).IsRequired().HasMaxLength(64);
            entity.HasIndex(p => new { p.UserId, p.ExerciseId }).IsUnique();
        });

        modelBuilder.Entity<SongProgress>(entity =>
        {
            entity.ToTable("SongProgresses");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedNever();
            entity.HasIndex(p => new { p.UserId, p.SongId }).IsUnique();
        });
    }

    private sealed class UtcOffsetConverter : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset, DateTimeOffset>
    {
        public UtcOffsetConverter() : base(value => value.ToUniversalTime(), value => value)
        {
        }
    }

    private static PropertyBuilder<T> ConfigureJsonProperty<T>(PropertyBuilder<T> propertyBuilder)
        where T : class, new()
    {
        propertyBuilder.HasConversion(new JsonValueConverter<T>(), new JsonValueComparer<T>());
        return propertyBuilder;
    }
}
