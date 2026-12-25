using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data.Config;

public sealed class TrackedTaskConfiguration : IEntityTypeConfiguration<TrackedTask>
{
    public void Configure(EntityTypeBuilder<TrackedTask> task)
    {
        task.ToTable("tracked_tasks");
        task.Property(t => t.Module).HasMaxLength(TrackedTask.NameLength);
        task.Property(t => t.Type).HasMaxLength(TrackedTask.NameLength);
        task.Property(t => t.ItemId).HasMaxLength(TrackedTask.ItemIdLength);
        task.Property(t => t.Title).HasMaxLength(TrackedTask.TitleLength);
        task.Property(t => t.Titles).HasMaxLength(TrackedTask.TitlesLength);
        task.Property(t => t.Revision).IsConcurrencyToken();
        task.Ignore(t => t.InOrder);
        task.HasIndex(t => new { t.TenantId, t.Module, t.Type, t.ItemId }).IsUnique();
        task.HasMany(t => t.Steps).WithOne().HasForeignKey("TaskId").OnDelete(DeleteBehavior.Cascade);
        task.Navigation(t => t.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class TaskStepConfiguration : IEntityTypeConfiguration<TaskStep>
{
    public void Configure(EntityTypeBuilder<TaskStep> step)
    {
        step.ToTable("tracked_task_steps");
        step.Property(s => s.StateKey).HasMaxLength(TaskStep.StateKeyLength);
        step.Property(s => s.State).HasMaxLength(TaskStep.StateLength);
        step.Property(s => s.AssigneeKind).HasMaxLength(TaskStep.AssigneeKindLength);
        step.Property(s => s.AssigneeId).HasMaxLength(TaskStep.AssigneeIdLength);
        // Column names that are words of SQL on some engines.
        step.Property(s => s.From).HasColumnName("StartedAt");
        step.Property(s => s.To).HasColumnName("EndedAt");
        step.Ignore(s => s.UserId);
        step.HasIndex(s => new { s.AssigneeId, s.From });
        step.HasIndex(s => s.From);
    }
}
