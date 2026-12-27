using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Tests.Playbooks;

/// <summary>Pure rules of B3b: allowedActions (api.md §5), ValidationState (ansible-integration.md §6.5), file name (api.md §8), trigger mapping (api.md §6.2).</summary>
public sealed class PlaybookRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private sealed record User(Guid Id, params string[] RoleList) : ICurrentUser
    {
        public string DisplayName => "Test";

        public IReadOnlyList<string> Roles => RoleList;
    }

    private static readonly User Owner = new(Guid.NewGuid(), AppRoles.Author);
    private static readonly User OtherAuthor = new(Guid.NewGuid(), AppRoles.Author);
    private static readonly User Admin = new(Guid.NewGuid(), AppRoles.Author, AppRoles.Reviewer, AppRoles.Admin);
    private static readonly User ReviewerOnly = new(Guid.NewGuid(), AppRoles.Reviewer);
    private static readonly User OwnerWithoutAuthorRole = new(Owner.Id, AppRoles.Reviewer);

    private static (Playbook Playbook, PlaybookVersion V1, PlaybookVersion V2) Playbook()
    {
        var playbook = Domain.Entities.Playbook.Create(Owner.Id, "P", null, Now);
        var v1 = PlaybookVersion.CreateFirst(playbook.Id, Owner.Id, [Guid.NewGuid()], Now);
        var v2 = PlaybookVersion.CreateDraftFrom(v1, 2, Owner.Id, _ => true, Now);
        return (playbook, v1, v2);
    }

    // ---- allowedActions -------------------------------------------------------------------------------------------

    private static IReadOnlyList<string> Actions(
        User user,
        PlaybookVersion version,
        Playbook playbook,
        string status = "NotRun",
        bool archivedGroup = false)
        => VersionPermissions.AllowedActions(user, version, playbook, status, archivedGroup);

    private static PlaybookVersion WithOneTask(PlaybookVersion version)
    {
        version.ReplaceContent(
            false,
            true,
            version.OrderedGroupIds,
            [new TaskContent(null, "T", "ansible.builtin.ping", [], null, null, null)],
            Now);
        return version;
    }

    [Fact]
    public void Version_actions_follow_api_md_section_5()
    {
        var (playbook, v1, v2) = Playbook();

        Assert.Equal(["Edit", "Validate", "Download"], Actions(Owner, v1, playbook));
        Assert.Equal(["Edit", "Validate", "Delete", "Download"], Actions(Owner, v2, playbook));
        Assert.Equal(["Download"], Actions(OtherAuthor, v2, playbook));
        Assert.Equal(["Delete", "Download"], Actions(Admin, v2, playbook));
        Assert.Equal(["Download"], Actions(Admin, v1, playbook));
        Assert.Equal(["Download"], Actions(ReviewerOnly, v2, playbook));
        Assert.Equal(["Delete", "Download"], Actions(OwnerWithoutAuthorRole, v2, playbook));

        playbook.Archive(Now);
        Assert.Equal(["Download"], Actions(Owner, v2, playbook, "Passed"));
        Assert.Equal(["Download"], Actions(Admin, v2, playbook));
    }

    [Fact]
    public void Submit_needs_passed_at_least_one_task_and_no_archived_group()
    {
        var (playbook, _, v2) = Playbook();
        WithOneTask(v2);

        Assert.Equal(["Edit", "Validate", "Submit", "Delete", "Download"], Actions(Owner, v2, playbook, "Passed"));
        Assert.DoesNotContain("Submit", Actions(Owner, v2, playbook, "Outdated"));
        Assert.DoesNotContain("Submit", Actions(Owner, v2, playbook, "Failed"));
        Assert.DoesNotContain("Submit", Actions(Owner, v2, playbook, "NotRun"));
        Assert.DoesNotContain("Submit", Actions(Owner, v2, playbook, "Passed", archivedGroup: true));
        Assert.Equal(["Download"], Actions(OtherAuthor, v2, playbook, "Passed"));
        Assert.Equal(["Delete", "Download"], Actions(Admin, v2, playbook, "Passed")); // Admin cannot submit another's Draft
        Assert.Equal(["Delete", "Download"], Actions(OwnerWithoutAuthorRole, v2, playbook, "Passed"));

        var (playbook2, v1WithoutTasks, _) = Playbook();
        Assert.Equal(["Edit", "Validate", "Download"], Actions(Owner, v1WithoutTasks, playbook2, "Passed")); // 0 tasks
    }

    [Fact]
    public void Submitted_version_offers_only_download()
    {
        var (playbook, v1, _) = Playbook();
        WithOneTask(v1).Submit("yaml", Now);

        Assert.Equal(["Download"], Actions(Owner, v1, playbook, "Passed"));
    }

    /// <summary>InReview: every Reviewer except the version author – Admin bypasses neither the role nor the self-review rule.</summary>
    [Fact]
    public void Review_is_offered_on_a_version_in_review_to_reviewers_who_are_not_its_author()
    {
        var adminWithoutReviewer = new User(Guid.NewGuid(), AppRoles.Author, AppRoles.Admin);
        var ownerWithEveryRole = new User(Owner.Id, AppRoles.Author, AppRoles.Reviewer, AppRoles.Admin);
        var (playbook, v1, v2) = Playbook();
        WithOneTask(v1).Submit("yaml", Now);

        Assert.Equal(["Review", "Download"], Actions(ReviewerOnly, v1, playbook, "Passed"));
        Assert.Equal(["Review", "Download"], Actions(Admin, v1, playbook, "Passed"));
        Assert.Equal(["Download"], Actions(OtherAuthor, v1, playbook, "Passed"));
        Assert.Equal(["Download"], Actions(adminWithoutReviewer, v1, playbook, "Passed"));
        Assert.Equal(["Download"], Actions(ownerWithEveryRole, v1, playbook, "Passed"));
        Assert.DoesNotContain("Review", Actions(ReviewerOnly, v2, playbook)); // a Draft
    }

    [Fact]
    public void Playbook_actions_follow_api_md_section_5()
    {
        var (playbook, _, _) = Playbook();

        Assert.Equal(["Update", "Archive"], PlaybookPermissions.AllowedActions(Owner, playbook, hasDraft: true, hasVersionInReview: false));
        Assert.Equal(["Update", "Archive", "CreateDraft"], PlaybookPermissions.AllowedActions(Owner, playbook, hasDraft: false, hasVersionInReview: false));
        Assert.Equal(["Update", "CreateDraft"], PlaybookPermissions.AllowedActions(Owner, playbook, hasDraft: false, hasVersionInReview: true));
        Assert.Equal(["CreateDraft"], PlaybookPermissions.AllowedActions(OtherAuthor, playbook, hasDraft: false, hasVersionInReview: false));
        Assert.Empty(PlaybookPermissions.AllowedActions(OtherAuthor, playbook, hasDraft: true, hasVersionInReview: false));
        Assert.Equal(["Update", "Archive", "CreateDraft"], PlaybookPermissions.AllowedActions(Admin, playbook, hasDraft: false, hasVersionInReview: false));
        Assert.Empty(PlaybookPermissions.AllowedActions(ReviewerOnly, playbook, hasDraft: false, hasVersionInReview: false));

        playbook.Archive(Now);
        Assert.Empty(PlaybookPermissions.AllowedActions(Owner, playbook, hasDraft: false, hasVersionInReview: false));
        Assert.Empty(PlaybookPermissions.AllowedActions(Admin, playbook, hasDraft: false, hasVersionInReview: false));
    }

    // ---- ValidationState (one test per rule of §6.5) --------------------------------------------------------------

    private const string H = "aaaa";
    private const string Other = "bbbb";

    private static LatestRun Run(bool success, string hash, int minute) => new(success, hash, Now.AddMinutes(minute));

    private static ValidationStateDto State(LatestRun? syntaxCheck, LatestRun? lint) =>
        ValidationStateCalculator.Compute(syntaxCheck, lint, () => H);

    [Fact]
    public void Rule_1_no_runs_is_not_run_without_computing_the_hash()
    {
        var state = ValidationStateCalculator.Compute(null, null, () => throw new InvalidOperationException("not needed"));

        Assert.Equal(new ValidationStateDto("NotRun", null), state);
    }

    [Fact]
    public void Rule_2_both_tools_succeeded_on_the_current_yaml_is_passed()
        => Assert.Equal(new ValidationStateDto("Passed", Now.AddMinutes(2)), State(Run(true, H, 1), Run(true, H, 2)));

    [Theory]
    [InlineData(false, true)]  // syntax-check failed
    [InlineData(true, false)]  // lint failed
    [InlineData(false, false)]
    public void Rule_3_a_failed_run_on_the_current_yaml_is_failed(bool syntaxOk, bool lintOk)
        => Assert.Equal("Failed", State(Run(syntaxOk, H, 1), Run(lintOk, H, 2)).Status);

    [Fact]
    public void Rule_3_failed_syntax_check_without_lint_is_failed()
        => Assert.Equal(new ValidationStateDto("Failed", Now.AddMinutes(1)), State(Run(false, H, 1), null));

    [Fact]
    public void Rule_4_runs_of_another_yaml_are_outdated()
    {
        Assert.Equal(new ValidationStateDto("Outdated", Now.AddMinutes(2)), State(Run(true, Other, 1), Run(true, Other, 2)));
        Assert.Equal("Outdated", State(Run(true, H, 1), null).Status);           // lint missing
        Assert.Equal("Outdated", State(Run(true, H, 1), Run(true, Other, 2)).Status);
        Assert.Equal("Outdated", State(Run(false, Other, 1), Run(false, Other, 2)).Status);
        Assert.Equal("Outdated", State(null, Run(true, H, 2)).Status);
        Assert.Equal("Outdated", State(Run(true, Other, 1), Run(false, H, 2)).Status); // rule 3 needs S on the current YAML
        Assert.Equal("Outdated", State(Run(false, Other, 1), Run(true, H, 2)).Status);
    }

    [Fact]
    public void Rules_are_evaluated_in_order_and_checked_at_is_the_latest_run_of_either_tool()
    {
        // S failed on the current YAML wins over an older passing lint (rule 3 before rule 4).
        Assert.Equal(new ValidationStateDto("Failed", Now.AddMinutes(3)), State(Run(false, H, 3), Run(true, Other, 2)));

        // checkedAt = max(created_at) of S and L, also when the newer run is the lint run.
        Assert.Equal(Now.AddMinutes(5), State(Run(true, H, 1), Run(false, H, 5)).CheckedAt);
        Assert.Equal(Now.AddMinutes(4), State(Run(true, Other, 4), null).CheckedAt);
    }

    // ---- download file name ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Install nginx", 3, "install-nginx-v3.yml")]
    [InlineData("  --Install   NGINX!!  ", 1, "install-nginx-v1.yml")]
    [InlineData("a_b.c/d", 2, "a-b-c-d-v2.yml")]
    [InlineData("Ünïcödé", 1, "n-c-d-v1.yml")]
    [InlineData("✓✓✓", 1, "playbook-v1.yml")]
    [InlineData("", 1, "playbook-v1.yml")]
    public void File_name_uses_the_slug_rule(string name, int number, string expected)
        => Assert.Equal(expected, DownloadFileName.For(name, number));

    [Fact]
    public void Slug_is_truncated_to_60_and_trailing_dashes_are_trimmed_again()
    {
        Assert.Equal(new string('a', 60), DownloadFileName.Slug(new string('a', 70)));
        Assert.Equal(new string('a', 59), DownloadFileName.Slug(new string('a', 59) + " b" + new string('c', 10)));
        Assert.Equal("a-b", DownloadFileName.Slug("a" + new string('!', 100) + "b")); // a run of separators is one "-"
    }

    // ---- trigger mapping ------------------------------------------------------------------------------------------

    [Fact]
    public void Mapped_trigger_becomes_a_guard_conflict_with_its_code_and_others_are_not_mapped()
    {
        TriggerCase[] cases = [PlaybookTriggerCases.GroupArchived];

        var conflict = TriggerConflicts.Map(new DatabaseTriggerException("trg_pvtg_group_active", "Host group is archived"), cases);

        Assert.NotNull(conflict);
        Assert.Equal(ErrorCodes.HostGroupArchived, conflict.Code);
        Assert.Equal("trg_pvtg_group_active", conflict.TriggerFunction);
        Assert.IsType<DatabaseTriggerException>(conflict.InnerException);
        Assert.Null(TriggerConflicts.Map(new DatabaseTriggerException("trg_immutable_row", "Rows of reviews are immutable"), cases));
        Assert.Null(TriggerConflicts.Map(new DatabaseTriggerException("trg_pvtg_group_active", "Something else"), cases)); // same function, other branch
        Assert.Null(TriggerConflicts.Map(new DatabaseTriggerException("trg_pvtg_group_active"), cases));                   // no message
        Assert.Null(TriggerConflicts.Map(new DatabaseTriggerException(null, "Host group is archived"), cases));
    }

    [Theory]
    [InlineData("trg_playbook_versions_guard", "Cannot submit a version of an archived playbook", ErrorCodes.PlaybookArchived)]
    [InlineData("trg_playbook_versions_guard", "A submitted version needs at least one task and one target group", ErrorCodes.ValidationRequired)]
    [InlineData("trg_playbook_versions_guard", "No successful validation (syntax-check and ansible-lint) for the current YAML", ErrorCodes.ValidationRequired)]
    [InlineData("trg_playbook_versions_guard", "A version in status InReview is immutable", ErrorCodes.VersionNotDraft)]
    [InlineData("trg_validation_runs_check", "Only the author can validate a Draft", ErrorCodes.VersionNotDraft)]
    [InlineData("trg_reviews_check", "Only a version in review can be reviewed (status is Approved)", ErrorCodes.VersionNotInReview)]
    public void B4_and_B5_trigger_branches_map_by_function_and_message(string function, string message, string code)
    {
        var conflict = TriggerConflicts.Map(new DatabaseTriggerException(function, message), PlaybookTriggerCases.All);

        Assert.NotNull(conflict);
        Assert.Equal(code, conflict.Code);
    }

    [Fact]
    public void Submit_message_of_another_function_is_not_mapped()
        => Assert.Null(TriggerConflicts.Map(
            new DatabaseTriggerException("trg_playbooks_guard", "No successful validation (syntax-check and ansible-lint) for the current YAML"),
            PlaybookTriggerCases.All));

    [Theory]
    [InlineData("Only users with the Reviewer role can review")]
    [InlineData("The author cannot review their own version")]
    public void Other_branches_of_the_review_check_are_not_mapped(string message)
        => Assert.Null(TriggerConflicts.Map(new DatabaseTriggerException("trg_reviews_check", message), PlaybookTriggerCases.All));

    [Fact]
    public void Role_branch_of_the_version_guard_is_not_mapped_by_any_case()
    {
        // api.md §6.2: the role checks are "not in the table" → 500 with an error log.
        var roleError = new DatabaseTriggerException("trg_playbook_versions_guard", "Only users with the Author role can create versions");

        Assert.Null(TriggerConflicts.Map(roleError, PlaybookTriggerCases.All));
    }

    [Fact]
    public void Every_trigger_case_message_is_raised_by_its_function_in_reference_schema_sql()
    {
        var schema = File.ReadAllText(Path.Combine(RepositoryRoot(), "agent-docs", "reference", "schema.sql"));

        Assert.All(PlaybookTriggerCases.All, c =>
        {
            var start = schema.IndexOf($"CREATE FUNCTION {c.Function}()", StringComparison.Ordinal);
            Assert.True(start >= 0, $"function {c.Function} not in schema.sql");
            var end = schema.IndexOf("$$;", start, StringComparison.Ordinal);
            Assert.Contains($"RAISE EXCEPTION '{c.MessageStart}", schema[start..end], StringComparison.Ordinal);
        });
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (AGENTS.md) not found above " + AppContext.BaseDirectory);
    }
}
