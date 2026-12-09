using Shouldly;

namespace AgentHub.Api.UnitTests;

/// <summary>
/// Testy jednostkowe metod pomocniczych RBAC (<see cref="RoleEndpoints.ParsePermissions"/> i <see cref="RoleEndpoints.ToPermissionList"/>).
/// Cel: weryfikacja konwersji między listą nazw uprawnień a maską bitową <see cref="ProjectPermission"/>,
/// ochrony przed eskalacją uprawnień (ignorowanie wartości "All") oraz odporności na nieznane i puste wpisy.
/// </summary>
public sealed class RolePermissionHelpersTests
{
    // ---------- ParsePermissions ----------

    // Co testuje: parsowanie nazw uprawnień niezależnie od wielkości liter i łączenie ich operacją bitową OR.
    // Po co: zapewnia elastyczną deserializację uprawnień przesyłanych z frontendu do flagi ProjectPermission.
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

    // Co testuje: jawne ignorowanie nazwy "All" podczas parsowania uprawnień roli.
    // Po co: blokuje próbę eskalacji uprawnień (nadania sobie pełnych praw właściciela przez żądanie HTTP).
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

    // Co testuje: bezpieczne ignorowanie nulli, pustych napisów i nieznanych nazw uprawnień.
    // Po co: chroni endpointy ról przed błędami przy przestarzałych lub błędnych nazwach uprawnień.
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

    // Co testuje: wykluczanie meta-flag (None, All, DefaultMember) z listy zwracanej przez ToPermissionList.
    // Po co: frontend wyświetla tylko pojedyncze, przypisywalne uprawnienia w formularzu ról.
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

    // Co testuje: bezstratną konwersję dwukierunkową (round-trip) maska -> lista nazw -> maska.
    // Po co: gwarantuje spójność między bazą danych (int) a kontraktem JSON API i testami na frontendzie.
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