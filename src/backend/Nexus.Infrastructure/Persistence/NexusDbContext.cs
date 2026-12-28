using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Nexus.Application.Ownership;
using Nexus.Domain.Calendars;
using Nexus.Domain.Notes;
using Nexus.Domain.Ownership;
using Nexus.Domain.Preferences;
using Nexus.Domain.Projects;
using Nexus.Domain.Tasks;
using Nexus.Domain.Time;
using Nexus.Infrastructure.Identity;

namespace Nexus.Infrastructure.Persistence;

/// <summary>
/// The application's database. It uses Identity's full store schema. Every entity that implements
/// <see cref="IOwnedByUser"/> gets the ownership conventions applied in <see cref="OnModelCreating"/>, and
/// <see cref="EnforceOwnership"/> checks the changes before they are saved. The query filter shapes queries only,
/// so it is one layer of several: see <c>docs/architecture/TECHNICAL-ARCHITECTURE.md</c>.
/// </summary>
public sealed class NexusDbContext(DbContextOptions<NexusDbContext> options, ICurrentUser currentUser)
    : IdentityDbContext<NexusUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<UserPreferences> UserPreferences => Set<UserPreferences>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<TaskItem> Tasks => Set<TaskItem>();

    public DbSet<TaskKeySpace> TaskKeySpaces => Set<TaskKeySpace>();

    public DbSet<TaskHistoryEntry> TaskHistory => Set<TaskHistoryEntry>();

    public DbSet<TaskComment> TaskComments => Set<TaskComment>();

    public DbSet<NoteFolder> NoteFolders => Set<NoteFolder>();

    public DbSet<Note> Notes => Set<Note>();

    public DbSet<NoteAttachment> NoteAttachments => Set<NoteAttachment>();

    public DbSet<NoteAttachmentContent> NoteAttachmentContents => Set<NoteAttachmentContent>();

    public DbSet<NexusCalendar> Calendars => Set<NexusCalendar>();

    public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();

    public DbSet<CalendarAccount> CalendarAccounts => Set<CalendarAccount>();

    public DbSet<CalendarAuthorisation> CalendarAuthorisations => Set<CalendarAuthorisation>();

    public DbSet<ExternalCalendarSyncState> ExternalCalendarSyncStates => Set<ExternalCalendarSyncState>();

    public DbSet<CalendarSyncOperation> CalendarSyncOperations => Set<CalendarSyncOperation>();

    public DbSet<CalendarSyncNotice> CalendarSyncNotices => Set<CalendarSyncNotice>();

    // Read by the query filter for every query this context instance runs. It is null when there is no
    // authenticated user, and then no owned row matches, so anonymous and background contexts see nothing.
    private Guid? CurrentUserId => currentUser.UserId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<UserPreferences>(entity =>
        {
            entity.HasKey(p => p.OwnerId);
            entity.Property(p => p.Theme).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(p => p.Accent).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(p => p.UpdatedUtc).IsRequired();
            entity.Property(p => p.TimeZoneId).HasMaxLength(TimeZones.IdentifierMaxLength);
        });

        // Each module maps its own entities. They must be in the model before the ownership convention below runs.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NexusDbContext).Assembly);

        // The convention is generic. It applies to every owned entity in the model, product or test-only.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes().ToList())
        {
            if (typeof(IOwnedByUser).IsAssignableFrom(entityType.ClrType) && !entityType.IsOwned())
            {
                var apply = typeof(NexusDbContext)
                    .GetMethod(nameof(ApplyOwnedByUserConvention), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .MakeGenericMethod(entityType.ClrType);
                apply.Invoke(this, [modelBuilder]);
            }
        }
    }

    private void ApplyOwnedByUserConvention<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, IOwnedByUser
    {
        var entity = modelBuilder.Entity<TEntity>();

        entity.Property(e => e.OwnerId).IsRequired();

        // EF refuses to save a change to OwnerId, which turns an ownership change into an error and not a quiet no-op.
        entity.Property(e => e.OwnerId).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

        // Every owned table has a foreign key to the user, so that removing a user can remove their data.
        entity.HasOne<NexusUser>().WithMany().HasForeignKey(e => e.OwnerId).OnDelete(DeleteBehavior.Cascade);

        Expression<Func<TEntity, bool>> filter = e => e.OwnerId == CurrentUserId;
        entity.HasQueryFilter(filter);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceOwnership();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceOwnership();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Runs before every save, whatever the code path. For every owned entity being saved:
    /// <list type="bullet">
    /// <item>Added: there must be an authenticated user. An empty owner is set to that user, and any other owner is an error.</item>
    /// <item>Modified or deleted: the stored owner must be the authenticated user, and the owner must not have been changed.</item>
    /// </list>
    /// A background or anonymous context has no user, so it cannot write owned data at all.
    /// </summary>
    private void EnforceOwnership()
    {
        ChangeTracker.DetectChanges();

        foreach (var entry in ChangeTracker.Entries<IOwnedByUser>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (entry.Entity is IAppendOnly && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("A record that is only ever added cannot be changed or deleted.");
            }

            var userId = currentUser.GetRequiredUserId();
            var owner = entry.Property(nameof(IOwnedByUser.OwnerId));

            if (entry.State == EntityState.Added)
            {
                var proposed = (Guid)owner.CurrentValue!;
                if (proposed == Guid.Empty)
                {
                    owner.CurrentValue = userId;
                }
                else if (proposed != userId)
                {
                    throw new OwnershipViolationException("A record cannot be added for another user.");
                }

                continue;
            }

            if (owner.IsModified && (Guid)owner.CurrentValue! != (Guid)owner.OriginalValue!)
            {
                throw new OwnershipViolationException("The owner of a record cannot be changed.");
            }

            if ((Guid)owner.OriginalValue! != userId)
            {
                throw new OwnershipViolationException("A record that belongs to another user cannot be changed or deleted.");
            }
        }
    }
}
