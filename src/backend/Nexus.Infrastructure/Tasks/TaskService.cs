using Microsoft.EntityFrameworkCore;
using Nexus.Application.Common;
using Nexus.Application.Ownership;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tasks;

/// <summary>
/// The current user's tasks. Every query names the owner as well as relying on the query filter. Projects are only
/// read here: to check that a named project is the caller's, and for its name and key prefix.
/// </summary>
public sealed class TaskService(NexusDbContext db, ICurrentUser currentUser, TimeProvider time, ITaskKeys keys) : ITaskService
{
    public const string MoveNotAllowedCode = "move_not_allowed";

    private const int Attempts = 3;

    public async Task<ServiceResult<PagedResult<TaskModel>>> ListAsync(
        TaskListQuery query, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var search = TaskRules.ValidateList(errors, query, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime));
        if (errors.HasErrors)
        {
            return new ServiceResult<PagedResult<TaskModel>>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        var tasks = Filter(db.Tasks.AsNoTracking().Where(t => t.OwnerId == ownerId), query, search);

        var totalCount = await tasks.CountAsync(cancellationToken);
        var rows = await WithDetails(Order(tasks, query.Sort, query.Direction).Skip(query.Page.Skip).Take(query.Page.PageSize))
            .ToListAsync(cancellationToken);

        return new ServiceResult<PagedResult<TaskModel>>.Ok(
            new PagedResult<TaskModel>([.. rows.Select(ToModel)], query.Page.Page, query.Page.PageSize, totalCount));
    }

    public async Task<ServiceResult<TaskModel>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        var row = await WithDetails(db.Tasks.AsNoTracking().Where(t => t.OwnerId == ownerId && t.Id == id))
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? new ServiceResult<TaskModel>.NotFound()
            : new ServiceResult<TaskModel>.Ok(ToModel(row));
    }

    public async Task<ServiceResult<TaskModel>> CreateAsync(CreateTaskCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description) = TaskRules.Validate(
            errors, command.Title, command.Description, command.Priority, command.StartDate, command.DueDate);
        if (errors.HasErrors)
        {
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        var ownerId = currentUser.GetRequiredUserId();
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            Guid created;
            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                var project = command.ProjectId is null ? null : await ProjectAsync(ownerId, command.ProjectId, cancellationToken);
                if (command.ProjectId is not null && project is null)
                {
                    return InvalidProject();
                }

                try
                {
                    var prefix = project?.KeyPrefix ?? TaskKeySpace.UnfiledPrefix;
                    var number = await keys.NextNumberAsync(prefix, cancellationToken);
                    var now = time.GetStorableUtcNow();
                    var task = TaskItem.Create(
                        ownerId, command.ProjectId, prefix, number, title, description,
                        command.Priority ?? TaskPriorities.Default, command.DueDate, now, command.StartDate);
                    db.Tasks.Add(task);
                    db.TaskHistory.Add(TaskHistoryEntry.Created(task, project?.Name, now));
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    created = task.Id;
                }
                catch (DbUpdateException exception) when (DatabaseErrors.IsUniqueViolation(exception))
                {
                    // Two first tasks outside any project raced to create the space. Try again: it exists now.
                    db.ChangeTracker.Clear();
                    continue;
                }
                catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
                {
                    // The project was deleted after the check.
                    return InvalidProject();
                }
            }

            return await GetAsync(created, cancellationToken);
        }

        return new ServiceResult<TaskModel>.Conflict();
    }

    public async Task<ServiceResult<TaskModel>> UpdateAsync(
        Guid id, UpdateTaskCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var (title, description) = TaskRules.Validate(
            errors, command.Title, command.Description, command.Priority, command.StartDate, command.DueDate);
        var version = TextRules.RequireVersion(errors, command.Version);
        if (errors.HasErrors)
        {
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        var task = await LoadAsync(id, cancellationToken);
        if (task is null)
        {
            return new ServiceResult<TaskModel>.NotFound();
        }

        var entry = db.Entry(task);
        if (ConcurrencyToken.Read(entry) != version)
        {
            return new ServiceResult<TaskModel>.Conflict();
        }

        var ownerId = currentUser.GetRequiredUserId();
        var target = await ProjectAsync(ownerId, command.ProjectId, cancellationToken);
        if (command.ProjectId is not null && target is null)
        {
            return InvalidProject();
        }

        var previous = await ProjectAsync(ownerId, task.ProjectId, cancellationToken);
        ConcurrencyToken.SetExpected(entry, version);
        var now = time.GetStorableUtcNow();
        var changes = task.Update(
            title, description, command.ProjectId, command.Priority ?? TaskPriorities.Default, command.DueDate, now,
            command.StartDate);
        foreach (var change in changes)
        {
            // The history records the projects by the names they had.
            var recorded = change.Field == TaskField.Project
                ? change with { OldValue = previous?.Name, NewValue = target?.Name }
                : change;
            db.TaskHistory.Add(TaskHistoryEntry.Edited(task, recorded, now));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<TaskModel>.Conflict();
        }
        catch (DbUpdateException exception) when (DatabaseErrors.IsForeignKeyViolation(exception))
        {
            return InvalidProject();
        }

        return await GetAsync(id, cancellationToken);
    }

    public async Task<ServiceResult<TaskModel>> SetDueDateAsync(
        Guid id, DateOnly? dueDate, string? version, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        TaskRules.ValidateDueDate(errors, dueDate);
        var expected = TextRules.RequireVersion(errors, version);
        if (errors.HasErrors)
        {
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        var task = await LoadAsync(id, cancellationToken);
        if (task is null)
        {
            return new ServiceResult<TaskModel>.NotFound();
        }

        var entry = db.Entry(task);
        if (ConcurrencyToken.Read(entry) != expected)
        {
            return new ServiceResult<TaskModel>.Conflict();
        }

        if (dueDate < task.StartDate)
        {
            errors.Add("dueDate", TaskRules.DueBeforeStartMessage);
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        ConcurrencyToken.SetExpected(entry, expected);
        var now = time.GetStorableUtcNow();
        var changes = task.Update(
            task.Title, task.Description, task.ProjectId, task.Priority, dueDate, now, task.StartDate);
        db.TaskHistory.AddRange(changes.Select(change => TaskHistoryEntry.Edited(task, change, now)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ServiceResult<TaskModel>.Conflict();
        }

        return await GetAsync(id, cancellationToken);
    }

    public async Task<ServiceResult<TaskModel>> MoveAsync(
        Guid id, MoveTaskCommand command, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var reason = TaskRules.ValidateMove(errors, command.Move, command.Reason);
        if (errors.HasErrors)
        {
            return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
        }

        // If another request saves the task first, the move is judged again against the new status.
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var task = await LoadAsync(id, cancellationToken);
            if (task is null)
            {
                return new ServiceResult<TaskModel>.NotFound();
            }

            var now = time.GetStorableUtcNow();
            var change = task.Move(command.Move, reason, now);
            if (change is null)
            {
                return new ServiceResult<TaskModel>.Conflict(
                    MoveNotAllowedCode, "That move is not possible from the task's current status. Reload it and try again.");
            }

            db.TaskHistory.Add(TaskHistoryEntry.Moved(task, change, now));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return await GetAsync(id, cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
            }
        }

        return new ServiceResult<TaskModel>.Conflict();
    }

    public async Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        // The database removes the task's history and comments with it.
        var ownerId = currentUser.GetRequiredUserId();
        var deleted = await db.Tasks
            .Where(t => t.OwnerId == ownerId && t.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted == 0 ? new ServiceResult.NotFound() : new ServiceResult.Ok();
    }

    public async Task<int> UnlinkFromProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Tasks are unlinked from a project only inside the caller's transaction.");
        }

        var ownerId = currentUser.GetRequiredUserId();
        var tasks = await db.Tasks.Where(t => t.OwnerId == ownerId && t.ProjectId == projectId).ToListAsync(cancellationToken);
        if (tasks.Count == 0)
        {
            return 0;
        }

        var project = await ProjectAsync(ownerId, projectId, cancellationToken);
        var now = time.GetStorableUtcNow();
        foreach (var task in tasks)
        {
            if (task.Unlink(now) is { } change)
            {
                db.TaskHistory.Add(TaskHistoryEntry.Edited(task, change with { OldValue = project?.Name }, now));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return tasks.Count;
    }

    private IQueryable<TaskItem> Filter(IQueryable<TaskItem> tasks, TaskListQuery query, string? search)
    {
        if (query.Statuses.Count > 0)
        {
            var statuses = query.Statuses.ToList();
            tasks = tasks.Where(t => statuses.Contains(t.Status));
        }

        switch (query.Project)
        {
            case TaskProjectFilter.None:
                tasks = tasks.Where(t => t.ProjectId == null);
                break;
            case TaskProjectFilter.Specific specific:
                tasks = tasks.Where(t => t.ProjectId == specific.ProjectId);
                break;
        }

        if (query.Priority is { } priority)
        {
            tasks = tasks.Where(t => t.Priority == priority);
        }

        // Today is present for every window that needs it: the rules refuse the request otherwise.
        var today = query.Today.GetValueOrDefault();
        var week = today.AddDays(query.Today is null ? 0 : 6);
        tasks = query.Due switch
        {
            TaskDueWindow.Overdue => Open(tasks).Where(t => t.DueDate != null && t.DueDate < today),
            TaskDueWindow.Today => tasks.Where(t => t.DueDate == today),
            TaskDueWindow.Upcoming => tasks.Where(t => t.DueDate > today),
            TaskDueWindow.None => tasks.Where(t => t.DueDate == null),
            TaskDueWindow.Attention => Open(tasks).Where(t => t.DueDate != null && t.DueDate <= week),
            _ => tasks,
        };

        if (search is not null)
        {
            var pattern = LikePattern.Contains(search);
            tasks = tasks.Where(t => EF.Functions.ILike(t.Title, pattern, LikePattern.Escape)
                || EF.Functions.ILike(t.KeyPrefix + "-" + t.KeyNumber.ToString(), pattern, LikePattern.Escape));
        }

        return tasks;
    }

    private static IQueryable<TaskItem> Open(IQueryable<TaskItem> tasks) =>
        tasks.Where(t => t.Status == TaskItemStatus.ToDo
            || t.Status == TaskItemStatus.InProgress
            || t.Status == TaskItemStatus.Blocked);

    // Every order ends with the key, in natural order (the prefix, then the number), so that it is stable and pages
    // neither repeat nor skip rows.
    private IQueryable<TaskItem> Order(IQueryable<TaskItem> tasks, TaskSortField sort, SortDirection direction)
    {
        var up = direction == SortDirection.Ascending;
        if (sort == TaskSortField.Key)
        {
            return up
                ? tasks.OrderBy(t => t.KeyPrefix).ThenBy(t => t.KeyNumber)
                : tasks.OrderByDescending(t => t.KeyPrefix).ThenByDescending(t => t.KeyNumber);
        }

        var ordered = sort switch
        {
            TaskSortField.Title => up ? tasks.OrderBy(t => t.Title) : tasks.OrderByDescending(t => t.Title),
            TaskSortField.Status => up ? tasks.OrderBy(t => t.Status) : tasks.OrderByDescending(t => t.Status),

            // Priority 1 is the highest, so ascending puts the most important first.
            TaskSortField.Priority => up ? tasks.OrderBy(t => t.Priority) : tasks.OrderByDescending(t => t.Priority),

            // Tasks without a due date, or without a project, come last in both directions.
            TaskSortField.DueDate => up
                ? tasks.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate)
                : tasks.OrderBy(t => t.DueDate == null).ThenByDescending(t => t.DueDate),
            TaskSortField.Project => up
                ? tasks.OrderBy(t => t.ProjectId == null).ThenBy(t => db.Projects.AsNoTracking()
                    .Where(p => p.Id == t.ProjectId && p.OwnerId == t.OwnerId).Select(p => p.Name).FirstOrDefault())
                : tasks.OrderBy(t => t.ProjectId == null).ThenByDescending(t => db.Projects.AsNoTracking()
                    .Where(p => p.Id == t.ProjectId && p.OwnerId == t.OwnerId).Select(p => p.Name).FirstOrDefault()),
            TaskSortField.Created => up ? tasks.OrderBy(t => t.CreatedUtc) : tasks.OrderByDescending(t => t.CreatedUtc),
            _ => tasks.OrderBy(t => t.Priority).ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate),
        };

        return ordered.ThenBy(t => t.KeyPrefix).ThenBy(t => t.KeyNumber);
    }

    // The project's name comes in the same query, so a page of tasks costs one query however long it is.
    private IQueryable<TaskRow> WithDetails(IQueryable<TaskItem> tasks) =>
        tasks.Select(t => new TaskRow(
            t,
            EF.Property<uint>(t, ConcurrencyToken.ColumnName),
            db.Projects.AsNoTracking()
                .Where(p => p.Id == t.ProjectId && p.OwnerId == t.OwnerId)
                .Select(p => p.Name)
                .FirstOrDefault()));

    private Task<TaskItem?> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.Tasks.SingleOrDefaultAsync(t => t.OwnerId == ownerId && t.Id == id, cancellationToken);
    }

    private Task<ProjectReference?> ProjectAsync(Guid ownerId, Guid? projectId, CancellationToken cancellationToken) =>
        projectId is null
            ? Task.FromResult<ProjectReference?>(null)
            : db.Projects.AsNoTracking()
                .Where(p => p.Id == projectId && p.OwnerId == ownerId)
                .Select(p => new ProjectReference(p.Name, p.KeyPrefix))
                .SingleOrDefaultAsync(cancellationToken);

    // One message whether the project does not exist or is someone else's, so that nothing is revealed.
    private static ServiceResult<TaskModel> InvalidProject()
    {
        var errors = new ValidationErrors();
        errors.Add("projectId", TaskRules.InvalidProjectMessage);
        return new ServiceResult<TaskModel>.Invalid(errors.ToDictionary());
    }

    private static TaskModel ToModel(TaskRow row) =>
        new(
            row.Task.Id,
            row.Task.Key,
            row.Task.Title,
            row.Task.Description,
            row.Task.Status,
            row.Task.StatusReason,
            row.Task.Priority,
            row.Task.StartDate,
            row.Task.DueDate,
            row.Task.ProjectId,
            row.ProjectName,
            row.Task.CompletedUtc,
            row.Task.CreatedUtc,
            row.Task.UpdatedUtc,
            ConcurrencyToken.Format(row.Version),
            row.Task.AllowedMoves());

    private sealed record TaskRow(TaskItem Task, uint Version, string? ProjectName);

    private sealed record ProjectReference(string Name, string KeyPrefix);
}
