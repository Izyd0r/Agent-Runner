using Shouldly;

namespace AgentHub.Api.UnitTests;

public sealed class RolePermissionHelpersTests
{
    // ---------- ParsePermissions ----------

    [Fact]
    public void ParsePermissions_parses_valid_flags_case_insensitively_and_combines_bitmask()
    {
        var mask = RoleEndpoints.ParsePermissions([
            "createtasks",
            "EDITTASKS",
            "MoveTasks",
            "dElEtEtAsKs"
        ]);

        mask.ShouldBe(
            ProjectPermission.CreateTasks |
            ProjectPermission.EditTasks |
            ProjectPermission.MoveTasks |
            ProjectPermission.DeleteTasks);
    }

    [Theory]
    [InlineData("All")]
    [InlineData("all")]
    [InlineData("ALL")]
    public void ParsePermissions_explicitly_ignores_All_to_prevent_privilege_escalation(string allVariant)
    {
        var onlyAll = RoleEndpoints.ParsePermissions([allVariant]);
        onlyAll.ShouldBe(ProjectPermission.None);

        var mixed = RoleEndpoints.ParsePermissions(["CreateTasks", allVariant]);
        mixed.ShouldBe(ProjectPermission.CreateTasks);
        mixed.HasFlag(ProjectPermission.ManageRoles).ShouldBeFalse();
    }

    [Fact]
    public void ParsePermissions_handles_null_empty_whitespace_and_unknown_values_gracefully()
    {
        RoleEndpoints.ParsePermissions(null).ShouldBe(ProjectPermission.None);
        RoleEndpoints.ParsePermissions([]).ShouldBe(ProjectPermission.None);
        RoleEndpoints.ParsePermissions(["", "   ", "NotAPermission", "12345"])
            .ShouldBe(ProjectPermission.None);

        var mixed = RoleEndpoints.ParsePermissions(["NotAPermission", "ManageColumns", ""]);
        mixed.ShouldBe(ProjectPermission.ManageColumns);
    }

    [Fact]
    public void ParsePermissions_deduplicates_repeated_permission_names()
    {
        var mask = RoleEndpoints.ParsePermissions(["ManageAgents", "manageagents", "MANAGEAGENTS"]);

        mask.ShouldBe(ProjectPermission.ManageAgents);
    }

    // ---------- ToPermissionList ----------

    [Fact]
    public void ToPermissionList_returns_empty_for_None()
    {
        var list = RoleEndpoints.ToPermissionList(ProjectPermission.None);

        list.ShouldBeEmpty();
    }

    [Fact]
    public void ToPermissionList_excludes_meta_flags_None_All_and_DefaultMember()
    {
        var allList = RoleEndpoints.ToPermissionList(ProjectPermission.All);
        allList.ShouldNotBeEmpty();
        allList.ShouldNotContain(nameof(ProjectPermission.None));
        allList.ShouldNotContain(nameof(ProjectPermission.All));
        allList.ShouldNotContain(nameof(ProjectPermission.DefaultMember));

        var defaultMemberList = RoleEndpoints.ToPermissionList(ProjectPermission.DefaultMember);
        defaultMemberList.ShouldNotContain(nameof(ProjectPermission.None));
        defaultMemberList.ShouldNotContain(nameof(ProjectPermission.All));
        defaultMemberList.ShouldNotContain(nameof(ProjectPermission.DefaultMember));
    }

    [Fact]
    public void ToPermissionList_and_ParsePermissions_round_trip_cleanly()
    {
        var allAssignableMask = RoleEndpoints.ParsePermissions(
            RoleEndpoints.ToPermissionList(ProjectPermission.All));

        var roundTrippedNames = RoleEndpoints.ToPermissionList(allAssignableMask);
        var roundTrippedMask = RoleEndpoints.ParsePermissions(roundTrippedNames);

        roundTrippedMask.ShouldBe(allAssignableMask);
        roundTrippedNames.Distinct().Count().ShouldBe(roundTrippedNames.Count);
    }

    [Fact]
    public void DefaultMember_round_trips_to_its_underlying_individual_permissions()
    {
        var names = RoleEndpoints.ToPermissionList(ProjectPermission.DefaultMember);
        var reparsed = RoleEndpoints.ParsePermissions(names);

        reparsed.ShouldBe(ProjectPermission.DefaultMember);
    }
}