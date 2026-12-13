using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using SoloScrum.Data.Entities;

namespace SoloScrum.Data;

public partial class SoloScrumDbContext : DbContext
{
    public SoloScrumDbContext(DbContextOptions<SoloScrumDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AuditLog> AuditLog { get; set; }

    public virtual DbSet<Holiday> Holiday { get; set; }

    public virtual DbSet<Leave> Leave { get; set; }

    public virtual DbSet<LineOfBusiness> LineOfBusiness { get; set; }

    public virtual DbSet<Member> Member { get; set; }

    public virtual DbSet<MemberLobAllocation> MemberLobAllocation { get; set; }

    public virtual DbSet<Product> Product { get; set; }

    public virtual DbSet<Release> Release { get; set; }

    public virtual DbSet<ReleaseDateChange> ReleaseDateChange { get; set; }

    public virtual DbSet<Role> Role { get; set; }

    public virtual DbSet<RolePermission> RolePermission { get; set; }

    public virtual DbSet<Setting> Setting { get; set; }

    public virtual DbSet<Sprint> Sprint { get; set; }

    public virtual DbSet<SprintCommitment> SprintCommitment { get; set; }

    public virtual DbSet<SprintMemberPlan> SprintMemberPlan { get; set; }

    public virtual DbSet<SprintMemberShare> SprintMemberShare { get; set; }

    public virtual DbSet<SprintPause> SprintPause { get; set; }

    public virtual DbSet<Squad> Squad { get; set; }

    public virtual DbSet<SquadMembership> SquadMembership { get; set; }

    public virtual DbSet<StandupEntry> StandupEntry { get; set; }

    public virtual DbSet<TaskBaseline> TaskBaseline { get; set; }

    public virtual DbSet<User> User { get; set; }

    public virtual DbSet<UtilizationEntry> UtilizationEntry { get; set; }

    public virtual DbSet<WorkItem> WorkItem { get; set; }

    public virtual DbSet<WorkItemHistory> WorkItemHistory { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("AuditLog_pkey");

            entity.HasIndex(e => new { e.Action, e.At }, "AuditLog_action_at_idx");

            entity.HasIndex(e => e.At, "AuditLog_at_idx");

            entity.HasIndex(e => new { e.UserId, e.At }, "AuditLog_userId_at_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Action)
                .HasMaxLength(50)
                .HasColumnName("action");
            entity.Property(e => e.At)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("at");
            entity.Property(e => e.Details).HasColumnName("details");
            entity.Property(e => e.Ip)
                .HasMaxLength(100)
                .HasColumnName("ip");
            entity.Property(e => e.RecordId)
                .HasMaxLength(100)
                .HasColumnName("recordId");
            entity.Property(e => e.RecordName)
                .HasMaxLength(300)
                .HasColumnName("recordName");
            entity.Property(e => e.RecordType)
                .HasMaxLength(50)
                .HasColumnName("recordType");
            entity.Property(e => e.TypedUsername)
                .HasMaxLength(100)
                .HasColumnName("typedUsername");
            entity.Property(e => e.UserId)
                .HasMaxLength(36)
                .HasColumnName("userId");
            entity.Property(e => e.UserName)
                .HasMaxLength(200)
                .HasColumnName("userName");
        });

        modelBuilder.Entity<Holiday>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Holiday_pkey");

            entity.HasIndex(e => e.Date, "Holiday_date_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.Date).HasColumnName("date");
            entity.Property(e => e.Name)
                .HasMaxLength(1000)
                .HasColumnName("name");
        });

        modelBuilder.Entity<Leave>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Leave_pkey");

            entity.HasIndex(e => e.MemberId, "Leave_memberId_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.EndDate).HasColumnName("endDate");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.Note)
                .HasDefaultValue("")
                .HasColumnName("note");
            entity.Property(e => e.StartDate).HasColumnName("startDate");

            entity.HasOne(d => d.Member).WithMany(p => p.Leave)
                .HasForeignKey(d => d.MemberId)
                .HasConstraintName("Leave_memberId_fkey");
        });

        modelBuilder.Entity<LineOfBusiness>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("LineOfBusiness_pkey");

            entity.HasIndex(e => e.Code, "LineOfBusiness_code_key").IsUnique();

            entity.HasIndex(e => e.Name, "LineOfBusiness_name_key").IsUnique();

            entity.HasIndex(e => e.SquadId, "LineOfBusiness_squadId_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.AdoLastResult).HasColumnName("adoLastResult");
            entity.Property(e => e.AdoLastSyncAt).HasColumnName("adoLastSyncAt");
            entity.Property(e => e.AdoProject)
                .HasMaxLength(200)
                .HasColumnName("adoProject");
            entity.Property(e => e.Code)
                .HasMaxLength(20)
                .HasColumnName("code");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.Description)
                .HasDefaultValue("")
                .HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.NextItemNumber)
                .HasDefaultValue(1)
                .HasColumnName("nextItemNumber");
            entity.Property(e => e.SprintLengthDays).HasColumnName("sprintLengthDays");
            entity.Property(e => e.SquadId)
                .HasMaxLength(36)
                .HasColumnName("squadId");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");

            entity.HasOne(d => d.Squad).WithMany(p => p.LineOfBusiness)
                .HasForeignKey(d => d.SquadId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("LineOfBusiness_squadId_fkey");
        });

        modelBuilder.Entity<Member>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Member_pkey");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Active)
                .HasDefaultValue(true)
                .HasColumnName("active");
            entity.Property(e => e.Company)
                .HasMaxLength(100)
                .HasDefaultValue("")
                .HasColumnName("company");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.EmployeeCode)
                .HasMaxLength(30)
                .HasDefaultValue("")
                .HasColumnName("employeeCode");
            entity.Property(e => e.HiringDate).HasColumnName("hiringDate");
            entity.Property(e => e.Name)
                .HasMaxLength(1000)
                .HasColumnName("name");
            entity.Property(e => e.Role)
                .HasMaxLength(1000)
                .HasDefaultValue("")
                .HasColumnName("role");
            entity.Property(e => e.Team)
                .HasMaxLength(100)
                .HasDefaultValue("")
                .HasColumnName("team");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
        });

        modelBuilder.Entity<MemberLobAllocation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("MemberLobAllocation_pkey");

            entity.HasIndex(e => e.LobId, "MemberLobAllocation_lobId_idx");

            entity.HasIndex(e => new { e.MembershipId, e.LobId }, "MemberLobAllocation_membershipId_lobId_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.LobId)
                .HasMaxLength(36)
                .HasColumnName("lobId");
            entity.Property(e => e.MembershipId)
                .HasMaxLength(36)
                .HasColumnName("membershipId");
            entity.Property(e => e.WeeklyHours).HasColumnName("weeklyHours");

            entity.HasOne(d => d.Lob).WithMany(p => p.MemberLobAllocation)
                .HasForeignKey(d => d.LobId)
                .HasConstraintName("MemberLobAllocation_lobId_fkey");

            entity.HasOne(d => d.Membership).WithMany(p => p.MemberLobAllocation)
                .HasForeignKey(d => d.MembershipId)
                .HasConstraintName("MemberLobAllocation_membershipId_fkey");
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Product_pkey");

            entity.HasIndex(e => e.Name, "Product_name_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Active)
                .HasDefaultValue(true)
                .HasColumnName("active");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.Name)
                .HasMaxLength(100)
                .HasColumnName("name");
            entity.Property(e => e.SortOrder).HasColumnName("sortOrder");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
        });

        modelBuilder.Entity<Release>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Release_pkey");

            entity.HasIndex(e => new { e.LobId, e.TargetDate }, "Release_lobId_targetDate_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.DeployedDate).HasColumnName("deployedDate");
            entity.Property(e => e.LobId)
                .HasMaxLength(36)
                .HasColumnName("lobId");
            entity.Property(e => e.Name)
                .HasMaxLength(1000)
                .HasColumnName("name");
            entity.Property(e => e.Notes)
                .HasDefaultValue("")
                .HasColumnName("notes");
            entity.Property(e => e.TargetDate).HasColumnName("targetDate");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
            entity.Property(e => e.Version)
                .HasMaxLength(1000)
                .HasDefaultValue("")
                .HasColumnName("version");

            entity.HasOne(d => d.Lob).WithMany(p => p.Release)
                .HasForeignKey(d => d.LobId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("Release_lobId_fkey");
        });

        modelBuilder.Entity<ReleaseDateChange>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ReleaseDateChange_pkey");

            entity.HasIndex(e => new { e.ReleaseId, e.ChangedAt }, "ReleaseDateChange_releaseId_changedAt_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.ChangedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("changedAt");
            entity.Property(e => e.NewDate).HasColumnName("newDate");
            entity.Property(e => e.OldDate).HasColumnName("oldDate");
            entity.Property(e => e.Reason)
                .HasDefaultValue("")
                .HasColumnName("reason");
            entity.Property(e => e.ReleaseId)
                .HasMaxLength(36)
                .HasColumnName("releaseId");

            entity.HasOne(d => d.Release).WithMany(p => p.ReleaseDateChange)
                .HasForeignKey(d => d.ReleaseId)
                .HasConstraintName("ReleaseDateChange_releaseId_fkey");
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Role_pkey");

            entity.HasIndex(e => e.Name, "Role_name_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.BuiltIn).HasColumnName("builtIn");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.Description)
                .HasMaxLength(300)
                .HasDefaultValue("")
                .HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(60)
                .HasColumnName("name");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("RolePermission_pkey");

            entity.HasIndex(e => new { e.RoleId, e.Permission }, "RolePermission_roleId_permission_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Permission)
                .HasMaxLength(50)
                .HasColumnName("permission");
            entity.Property(e => e.RoleId)
                .HasMaxLength(36)
                .HasColumnName("roleId");

            entity.HasOne(d => d.Role).WithMany(p => p.RolePermission)
                .HasForeignKey(d => d.RoleId)
                .HasConstraintName("RolePermission_roleId_fkey");
        });

        modelBuilder.Entity<Setting>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Setting_pkey");

            entity.Property(e => e.Id)
                .HasDefaultValue(1)
                .HasColumnName("id");
            entity.Property(e => e.DefaultDailyHours)
                .HasDefaultValue(8.0)
                .HasColumnName("defaultDailyHours");
            entity.Property(e => e.DefaultSprintLengthDays)
                .HasDefaultValue(14)
                .HasColumnName("defaultSprintLengthDays");
            entity.Property(e => e.IdleMinutes)
                .HasDefaultValue(120)
                .HasColumnName("idleMinutes");
            entity.Property(e => e.LockMinutes)
                .HasDefaultValue(15)
                .HasColumnName("lockMinutes");
            entity.Property(e => e.MaxFailedSignIns)
                .HasDefaultValue(5)
                .HasColumnName("maxFailedSignIns");
            entity.Property(e => e.MinPasswordLength)
                .HasDefaultValue(8)
                .HasColumnName("minPasswordLength");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
            entity.Property(e => e.WorkingDays)
                .HasMaxLength(20)
                .HasDefaultValue("1,2,3,4,5")
                .HasColumnName("workingDays");
        });

        modelBuilder.Entity<Sprint>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Sprint_pkey");

            entity.HasIndex(e => new { e.LobId, e.StartDate }, "Sprint_lobId_startDate_idx");

            entity.HasIndex(e => e.ReleaseId, "Sprint_releaseId_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.AdoPath)
                .HasMaxLength(400)
                .HasColumnName("adoPath");
            entity.Property(e => e.ClosedAt).HasColumnName("closedAt");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.EndDate).HasColumnName("endDate");
            entity.Property(e => e.Goal)
                .HasDefaultValue("")
                .HasColumnName("goal");
            entity.Property(e => e.LobId)
                .HasMaxLength(36)
                .HasColumnName("lobId");
            entity.Property(e => e.Name)
                .HasMaxLength(1000)
                .HasColumnName("name");
            entity.Property(e => e.ReleaseId)
                .HasMaxLength(36)
                .HasColumnName("releaseId");
            entity.Property(e => e.Result).HasColumnName("result");
            entity.Property(e => e.StartDate).HasColumnName("startDate");
            entity.Property(e => e.StartedAt).HasColumnName("startedAt");
            entity.Property(e => e.State)
                .HasMaxLength(10)
                .HasDefaultValue("PLANNED")
                .HasColumnName("state");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");

            entity.HasOne(d => d.Lob).WithMany(p => p.Sprint)
                .HasForeignKey(d => d.LobId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("Sprint_lobId_fkey");

            entity.HasOne(d => d.Release).WithMany(p => p.Sprint)
                .HasForeignKey(d => d.ReleaseId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("Sprint_releaseId_fkey");
        });

        modelBuilder.Entity<SprintCommitment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("SprintCommitment_pkey");

            entity.HasIndex(e => new { e.SprintId, e.WorkItemId }, "SprintCommitment_sprintId_workItemId_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.CarriedOver).HasColumnName("carriedOver");
            entity.Property(e => e.Hours).HasColumnName("hours");
            entity.Property(e => e.SprintId)
                .HasMaxLength(36)
                .HasColumnName("sprintId");
            entity.Property(e => e.WorkItemId)
                .HasMaxLength(36)
                .HasColumnName("workItemId");

            entity.HasOne(d => d.Sprint).WithMany(p => p.SprintCommitment)
                .HasForeignKey(d => d.SprintId)
                .HasConstraintName("SprintCommitment_sprintId_fkey");

            entity.HasOne(d => d.WorkItem).WithMany(p => p.SprintCommitment)
                .HasForeignKey(d => d.WorkItemId)
                .HasConstraintName("SprintCommitment_workItemId_fkey");
        });

        modelBuilder.Entity<SprintMemberPlan>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("SprintMemberPlan_pkey");

            entity.HasIndex(e => e.MemberId, "SprintMemberPlan_memberId_idx");

            entity.HasIndex(e => new { e.SprintId, e.MemberId }, "SprintMemberPlan_sprintId_memberId_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.AvailabilityPct)
                .HasDefaultValue(100.0)
                .HasColumnName("availabilityPct");
            entity.Property(e => e.CapacityHours).HasColumnName("capacityHours");
            entity.Property(e => e.ExcuseHours).HasColumnName("excuseHours");
            entity.Property(e => e.InitialHours).HasColumnName("initialHours");
            entity.Property(e => e.MeetingsHours).HasColumnName("meetingsHours");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.OtherHours).HasColumnName("otherHours");
            entity.Property(e => e.SprintId)
                .HasMaxLength(36)
                .HasColumnName("sprintId");
            entity.Property(e => e.VacationHours).HasColumnName("vacationHours");

            entity.HasOne(d => d.Member).WithMany(p => p.SprintMemberPlan)
                .HasForeignKey(d => d.MemberId)
                .HasConstraintName("SprintMemberPlan_memberId_fkey");

            entity.HasOne(d => d.Sprint).WithMany(p => p.SprintMemberPlan)
                .HasForeignKey(d => d.SprintId)
                .HasConstraintName("SprintMemberPlan_sprintId_fkey");
        });

        modelBuilder.Entity<SprintMemberShare>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("SprintMemberShare_pkey");

            entity.HasIndex(e => new { e.SprintId, e.MemberId }, "SprintMemberShare_sprintId_memberId_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.SharePercent).HasColumnName("sharePercent");
            entity.Property(e => e.SprintId)
                .HasMaxLength(36)
                .HasColumnName("sprintId");

            entity.HasOne(d => d.Member).WithMany(p => p.SprintMemberShare)
                .HasForeignKey(d => d.MemberId)
                .HasConstraintName("SprintMemberShare_memberId_fkey");

            entity.HasOne(d => d.Sprint).WithMany(p => p.SprintMemberShare)
                .HasForeignKey(d => d.SprintId)
                .HasConstraintName("SprintMemberShare_sprintId_fkey");
        });

        modelBuilder.Entity<SprintPause>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("SprintPause_pkey");

            entity.HasIndex(e => new { e.SprintId, e.StartDate }, "SprintPause_sprintId_startDate_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.ExtendedByDays).HasColumnName("extendedByDays");
            entity.Property(e => e.Reason)
                .HasDefaultValue("")
                .HasColumnName("reason");
            entity.Property(e => e.ResumedOn).HasColumnName("resumedOn");
            entity.Property(e => e.SprintId)
                .HasMaxLength(36)
                .HasColumnName("sprintId");
            entity.Property(e => e.StartDate).HasColumnName("startDate");

            entity.HasOne(d => d.Sprint).WithMany(p => p.SprintPause)
                .HasForeignKey(d => d.SprintId)
                .HasConstraintName("SprintPause_sprintId_fkey");
        });

        modelBuilder.Entity<Squad>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Squad_pkey");

            entity.HasIndex(e => e.Name, "Squad_name_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.Description)
                .HasDefaultValue("")
                .HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.SprintLengthDays).HasColumnName("sprintLengthDays");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
        });

        modelBuilder.Entity<SquadMembership>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("SquadMembership_pkey");

            entity.HasIndex(e => new { e.MemberId, e.SquadId }, "SquadMembership_memberId_squadId_key").IsUnique();

            entity.HasIndex(e => e.SquadId, "SquadMembership_squadId_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.SquadId)
                .HasMaxLength(36)
                .HasColumnName("squadId");
            entity.Property(e => e.WeeklyHours).HasColumnName("weeklyHours");

            entity.HasOne(d => d.Member).WithMany(p => p.SquadMembership)
                .HasForeignKey(d => d.MemberId)
                .HasConstraintName("SquadMembership_memberId_fkey");

            entity.HasOne(d => d.Squad).WithMany(p => p.SquadMembership)
                .HasForeignKey(d => d.SquadId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("SquadMembership_squadId_fkey");
        });

        modelBuilder.Entity<StandupEntry>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("StandupEntry_pkey");

            entity.HasIndex(e => new { e.Date, e.SquadId, e.MemberId }, "StandupEntry_date_squadId_memberId_key").IsUnique();

            entity.HasIndex(e => new { e.SquadId, e.Date }, "StandupEntry_squadId_date_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Blockers)
                .HasDefaultValue("")
                .HasColumnName("blockers");
            entity.Property(e => e.Date).HasColumnName("date");
            entity.Property(e => e.IsOff).HasColumnName("isOff");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.OffReason)
                .HasDefaultValue("")
                .HasColumnName("offReason");
            entity.Property(e => e.SquadId)
                .HasMaxLength(36)
                .HasColumnName("squadId");
            entity.Property(e => e.Status)
                .HasDefaultValue("")
                .HasColumnName("status");
            entity.Property(e => e.Today)
                .HasDefaultValue("")
                .HasColumnName("today");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
            entity.Property(e => e.Yesterday)
                .HasDefaultValue("")
                .HasColumnName("yesterday");

            entity.HasOne(d => d.Member).WithMany(p => p.StandupEntry)
                .HasForeignKey(d => d.MemberId)
                .HasConstraintName("StandupEntry_memberId_fkey");

            entity.HasOne(d => d.Squad).WithMany(p => p.StandupEntry)
                .HasForeignKey(d => d.SquadId)
                .HasConstraintName("StandupEntry_squadId_fkey");
        });

        modelBuilder.Entity<TaskBaseline>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("TaskBaseline_pkey");

            entity.HasIndex(e => e.WorkItemId, "TaskBaseline_workItemId_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.AcceptedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("acceptedAt");
            entity.Property(e => e.BaselineEnd).HasColumnName("baselineEnd");
            entity.Property(e => e.BaselineStart).HasColumnName("baselineStart");
            entity.Property(e => e.WorkItemId)
                .HasMaxLength(36)
                .HasColumnName("workItemId");

            entity.HasOne(d => d.WorkItem).WithOne(p => p.TaskBaseline)
                .HasForeignKey<TaskBaseline>(d => d.WorkItemId)
                .HasConstraintName("TaskBaseline_workItemId_fkey");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("User_pkey");

            entity.HasIndex(e => e.Email, "User_email_key")
                .IsUnique()
                .HasFilter("([email] IS NOT NULL)");

            entity.HasIndex(e => e.MemberId, "User_memberId_key")
                .IsUnique()
                .HasFilter("([memberId] IS NOT NULL)");

            entity.HasIndex(e => e.RoleId, "User_roleId_idx");

            entity.HasIndex(e => e.Username, "User_username_key").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Active)
                .HasDefaultValue(true)
                .HasColumnName("active");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.DisplayName)
                .HasMaxLength(200)
                .HasColumnName("displayName");
            entity.Property(e => e.Email)
                .HasMaxLength(200)
                .HasColumnName("email");
            entity.Property(e => e.FailedSignIns).HasColumnName("failedSignIns");
            entity.Property(e => e.LastLoginAt).HasColumnName("lastLoginAt");
            entity.Property(e => e.LockedUntil).HasColumnName("lockedUntil");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.MustChangePassword).HasColumnName("mustChangePassword");
            entity.Property(e => e.PasswordHash)
                .HasMaxLength(200)
                .HasColumnName("passwordHash");
            entity.Property(e => e.RoleId)
                .HasMaxLength(36)
                .HasColumnName("roleId");
            entity.Property(e => e.SessionVersion)
                .HasDefaultValue(1)
                .HasColumnName("sessionVersion");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");
            entity.Property(e => e.Username)
                .HasMaxLength(100)
                .HasColumnName("username");

            entity.HasOne(d => d.Member).WithOne(p => p.User)
                .HasForeignKey<User>(d => d.MemberId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("User_memberId_fkey");

            entity.HasOne(d => d.Role).WithMany(p => p.User)
                .HasForeignKey(d => d.RoleId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("User_roleId_fkey");
        });

        modelBuilder.Entity<UtilizationEntry>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("UtilizationEntry_pkey");

            entity.HasIndex(e => new { e.Date, e.MemberId }, "UtilizationEntry_date_memberId_idx");

            entity.HasIndex(e => new { e.MemberId, e.Date }, "UtilizationEntry_memberId_date_idx");

            entity.HasIndex(e => e.ProductId, "UtilizationEntry_productId_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.Date).HasColumnName("date");
            entity.Property(e => e.Kind)
                .HasMaxLength(20)
                .HasColumnName("kind");
            entity.Property(e => e.MemberId)
                .HasMaxLength(36)
                .HasColumnName("memberId");
            entity.Property(e => e.ProductId)
                .HasMaxLength(36)
                .HasColumnName("productId");
            entity.Property(e => e.SavedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("savedAt");
            entity.Property(e => e.SavedById)
                .HasMaxLength(36)
                .HasColumnName("savedById");

            entity.HasOne(d => d.Member).WithMany(p => p.UtilizationEntry)
                .HasForeignKey(d => d.MemberId)
                .HasConstraintName("UtilizationEntry_memberId_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.UtilizationEntry)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("UtilizationEntry_productId_fkey");
        });

        modelBuilder.Entity<WorkItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("WorkItem_pkey");

            entity.HasIndex(e => e.AssigneeId, "WorkItem_assigneeId_idx");

            entity.HasIndex(e => new { e.LobId, e.AdoId }, "WorkItem_lobId_adoId_idx");

            entity.HasIndex(e => new { e.LobId, e.Number }, "WorkItem_lobId_number_key").IsUnique();

            entity.HasIndex(e => new { e.LobId, e.Type }, "WorkItem_lobId_type_idx");

            entity.HasIndex(e => e.ParentId, "WorkItem_parentId_idx");

            entity.HasIndex(e => e.SprintId, "WorkItem_sprintId_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.AcceptanceCriteria)
                .HasDefaultValue("")
                .HasColumnName("acceptanceCriteria");
            entity.Property(e => e.AdoId).HasColumnName("adoId");
            entity.Property(e => e.AdoSnapshot).HasColumnName("adoSnapshot");
            entity.Property(e => e.AssigneeId)
                .HasMaxLength(36)
                .HasColumnName("assigneeId");
            entity.Property(e => e.Blocked).HasColumnName("blocked");
            entity.Property(e => e.BlockedReason)
                .HasDefaultValue("")
                .HasColumnName("blockedReason");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("createdAt");
            entity.Property(e => e.Description)
                .HasDefaultValue("")
                .HasColumnName("description");
            entity.Property(e => e.DoneAt).HasColumnName("doneAt");
            entity.Property(e => e.EstimateHours).HasColumnName("estimateHours");
            entity.Property(e => e.LobId)
                .HasMaxLength(36)
                .HasColumnName("lobId");
            entity.Property(e => e.Number).HasColumnName("number");
            entity.Property(e => e.ParentId)
                .HasMaxLength(36)
                .HasColumnName("parentId");
            entity.Property(e => e.Priority)
                .HasMaxLength(10)
                .HasDefaultValue("MEDIUM")
                .HasColumnName("priority");
            entity.Property(e => e.Rank).HasColumnName("rank");
            entity.Property(e => e.SprintId)
                .HasMaxLength(36)
                .HasColumnName("sprintId");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValue("NEW")
                .HasColumnName("status");
            entity.Property(e => e.Title)
                .HasMaxLength(1000)
                .HasColumnName("title");
            entity.Property(e => e.Type)
                .HasMaxLength(20)
                .HasColumnName("type");
            entity.Property(e => e.UpdatedAt).HasColumnName("updatedAt");

            entity.HasOne(d => d.Assignee).WithMany(p => p.WorkItem)
                .HasForeignKey(d => d.AssigneeId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("WorkItem_assigneeId_fkey");

            entity.HasOne(d => d.Lob).WithMany(p => p.WorkItem)
                .HasForeignKey(d => d.LobId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("WorkItem_lobId_fkey");

            entity.HasOne(d => d.Parent).WithMany(p => p.InverseParent)
                .HasForeignKey(d => d.ParentId)
                .HasConstraintName("WorkItem_parentId_fkey");

            entity.HasOne(d => d.Sprint).WithMany(p => p.WorkItem)
                .HasForeignKey(d => d.SprintId)
                .HasConstraintName("WorkItem_sprintId_fkey");
        });

        modelBuilder.Entity<WorkItemHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("WorkItemHistory_pkey");

            entity.HasIndex(e => new { e.Field, e.ChangedAt }, "WorkItemHistory_field_changedAt_idx");

            entity.HasIndex(e => new { e.WorkItemId, e.ChangedAt }, "WorkItemHistory_workItemId_changedAt_idx");

            entity.Property(e => e.Id)
                .HasMaxLength(36)
                .HasColumnName("id");
            entity.Property(e => e.ChangedAt)
                .HasDefaultValueSql("(getdate())")
                .HasColumnName("changedAt");
            entity.Property(e => e.ChangedById)
                .HasMaxLength(36)
                .HasColumnName("changedById");
            entity.Property(e => e.Field)
                .HasMaxLength(50)
                .HasColumnName("field");
            entity.Property(e => e.NewValue).HasColumnName("newValue");
            entity.Property(e => e.OldValue).HasColumnName("oldValue");
            entity.Property(e => e.WorkItemId)
                .HasMaxLength(36)
                .HasColumnName("workItemId");

            entity.HasOne(d => d.WorkItem).WithMany(p => p.WorkItemHistory)
                .HasForeignKey(d => d.WorkItemId)
                .HasConstraintName("WorkItemHistory_workItemId_fkey");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
