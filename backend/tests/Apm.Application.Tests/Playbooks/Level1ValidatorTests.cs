using System.Text.Json.Nodes;
using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Playbooks.Validation;
using static Apm.Application.Tests.Playbooks.Level1TestData;

namespace Apm.Application.Tests.Playbooks;

/// <summary>
/// One test (or theory) per row of ansible-integration.md §4.3, each asserting the exact set of error keys (B3a
/// criterion 2). The test data is valid apart from the targeted rule, so no other rule can make a test pass.
/// </summary>
public sealed class Level1ValidatorTests
{
    // --- row: playbook name / description (create and update playbook)

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Tab\tname")]
    [InlineData("Two\nlines")]
    [InlineData("Carriage\rreturn")]
    [InlineData("Nul\0name")]
    [InlineData("Line\u2028separator")]
    [InlineData("Paragraph\u2029separator")]
    [InlineData("Next\u0085line")]
    [InlineData("Lone <HI> surrogate")]
    public void Invalid_playbook_name_gives_name(string name)
    {
        foreach (var operation in new[] { Level1Operation.CreatePlaybook, Level1Operation.UpdatePlaybook })
        {
            AssertKeys(Playbook(operation, new PlaybookFieldsInput(Text(name), null, [Web.Id])), "name");
        }
    }

    [Fact]
    public void Playbook_name_length_is_counted_in_code_points()
    {
        AssertKeys(Playbook(Level1Operation.CreatePlaybook, new PlaybookFieldsInput(new string('a', 201), null, [Web.Id])), "name");

        // 200 emoji = 400 UTF-16 units but 200 code points (PostgreSQL length(), JSON Schema maxLength).
        var emoji = string.Concat(Enumerable.Repeat("🚀", 200));
        AssertKeys(Playbook(Level1Operation.CreatePlaybook, new PlaybookFieldsInput(emoji, null, [Web.Id])));
        AssertKeys(Playbook(Level1Operation.CreatePlaybook, new PlaybookFieldsInput(" Name with spaces ", null, [Web.Id])));
    }

    [Theory]
    [InlineData(2001, "x")]
    [InlineData(10, "\0")]
    [InlineData(10, "\u001b")]
    [InlineData(10, "<LO>")]
    public void Invalid_description_gives_description(int length, string extra)
    {
        var description = new string('d', length) + Text(extra);
        AssertKeys(Playbook(Level1Operation.UpdatePlaybook, new PlaybookFieldsInput("Name", description, null)), "description");
    }

    [Fact]
    public void Description_allows_line_breaks_tabs_and_2000_code_points()
    {
        AssertKeys(Playbook(Level1Operation.UpdatePlaybook, new PlaybookFieldsInput("Name", "Line 1\r\nLine 2\n\tindented", null)));
        AssertKeys(Playbook(Level1Operation.UpdatePlaybook, new PlaybookFieldsInput("Name", new string('d', 2000), null)));
        AssertKeys(Playbook(Level1Operation.UpdatePlaybook, new PlaybookFieldsInput("Name", null, null)));
    }

    [Fact]
    public void Playbook_and_version_entry_points_reject_the_other_operations()
    {
        var validator = new Level1Validator(new RecordingGenerator());
        Assert.Throws<ArgumentOutOfRangeException>(() => validator.ValidatePlaybook(Level1Operation.Save, new PlaybookFieldsInput("n", null, null), Level1TestData.Groups));
        Assert.Throws<ArgumentOutOfRangeException>(() => validator.ValidateVersion(Level1Operation.CreatePlaybook, Content(), Context()));
    }

    // --- row: target groups

    [Theory]
    [InlineData(Level1Operation.CreatePlaybook)]
    [InlineData(Level1Operation.Save)]
    [InlineData(Level1Operation.Preview)]
    [InlineData(Level1Operation.Validate)]
    [InlineData(Level1Operation.Submit)]
    public void Zero_target_groups_give_targetGroupIds(Level1Operation operation)
    {
        AssertKeys(GroupErrors(operation, []), "targetGroupIds");
    }

    [Theory]
    [InlineData(Level1Operation.CreatePlaybook)]
    [InlineData(Level1Operation.Save)]
    [InlineData(Level1Operation.Preview)]
    [InlineData(Level1Operation.Validate)]
    [InlineData(Level1Operation.Submit)]
    public void Duplicate_unknown_or_too_many_groups_give_targetGroupIds(Level1Operation operation)
    {
        AssertKeys(GroupErrors(operation, [Web.Id, Web.Id]), "targetGroupIds");
        AssertKeys(GroupErrors(operation, [Web.Id, Guid.NewGuid()]), "targetGroupIds");

        var eleven = Enumerable.Range(0, 11).Select(i => HostGroup($"g{i}")).ToList();
        var groups = eleven.ToDictionary(g => g.Id);
        AssertKeys(GroupErrors(operation, eleven.Select(g => g.Id).ToList(), groups), "targetGroupIds");
        AssertKeys(GroupErrors(operation, eleven.Take(10).Select(g => g.Id).ToList(), groups));
    }

    [Fact]
    public void Archived_group_is_allowed_only_when_the_draft_already_has_it()
    {
        AssertKeys(Playbook(Level1Operation.CreatePlaybook, new PlaybookFieldsInput("Name", null, [Web.Id, Legacy.Id])), "targetGroupIds");

        foreach (var operation in new[] { Level1Operation.Save, Level1Operation.Preview, Level1Operation.Validate, Level1Operation.Submit })
        {
            AssertKeys(GroupErrors(operation, [Web.Id, Legacy.Id]), "targetGroupIds");
            AssertKeys(GroupErrors(operation, [Web.Id, Legacy.Id], draftGroupIds: new HashSet<Guid> { Legacy.Id }));
        }
    }

    [Fact]
    public void Update_playbook_does_not_check_target_groups()
    {
        AssertKeys(Playbook(Level1Operation.UpdatePlaybook, new PlaybookFieldsInput("Name", null, [])));
    }

    // --- row: task count and positions

    [Fact]
    public void More_than_200_tasks_give_tasks()
    {
        var tasks = Enumerable.Range(1, 201).Select(p => Copy(p)).ToArray();

        AssertKeys(Version(Level1Operation.Save, Content(tasks)), "tasks");
        AssertKeys(Version(Level1Operation.Save, Content(tasks[..200])));
    }

    [Fact]
    public void Position_must_equal_index_plus_one()
    {
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1), Copy(3), Copy(3))), "tasks[1].position");
        AssertKeys(Version(Level1Operation.Preview, Content(Copy(2))), "tasks[0].position");
    }

    [Theory]
    [InlineData(Level1Operation.Save)]
    [InlineData(Level1Operation.Preview)]
    [InlineData(Level1Operation.Submit)]
    public void Null_task_element_gives_the_task_key_and_is_skipped(Level1Operation operation)
    {
        var result = Version(operation, Content(Copy(1), null!, Copy(3)));

        AssertKeys(result, "tasks[1]");
        Assert.Equal(["The task is missing."], result.Errors["tasks[1]"]);
        Assert.Equal(3, result.NormalizedParams.Count);
        Assert.Empty(result.NormalizedParams[1]);
        Assert.Equal([1, 3], result.Elements.Tasks.Select(t => t.Position));
    }

    // --- row: task id (save only)

    [Fact]
    public void Unknown_foreign_or_repeated_task_id_gives_the_task_id_key_on_save()
    {
        var own = Guid.NewGuid();
        var context = Context(draftTaskIds: new HashSet<Guid> { own });

        AssertKeys(Version(Level1Operation.Save, Content(Copy(1) with { Id = Guid.NewGuid() }), context), "tasks[0].id");
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1) with { Id = own }, Copy(2) with { Id = own }), context), "tasks[1].id");
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1) with { Id = own }, Copy(2)), context));
    }

    [Fact]
    public void Preview_ignores_task_ids()
    {
        AssertKeys(Version(Level1Operation.Preview, Content(Copy(1) with { Id = Guid.NewGuid() }, Copy(2) with { Id = Guid.Empty }, Copy(3) with { Id = Guid.Empty })));
    }

    // --- row: task name

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("two\nlines")]
    [InlineData("carriage\rreturn")]
    [InlineData("tab\tname")]
    [InlineData("nul\0name")]
    [InlineData("line\u2028separator")]
    [InlineData("paragraph\u2029separator")]
    [InlineData("lone <LO> surrogate")]
    public void Invalid_task_name_gives_the_name_key(string name)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1), Copy(2) with { Name = Text(name) })), "tasks[1].name");
    }

    [Fact]
    public void Task_name_has_at_most_200_code_points()
    {
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1) with { Name = new string('n', 201) })), "tasks[0].name");
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1) with { Name = new string('n', 200) })));
    }

    // --- row: module exists and is enabled

    [Theory]
    [InlineData("copy")]
    [InlineData("Ansible.Builtin.Copy")]
    [InlineData("ansible.builtin.copy\n")]
    [InlineData("ansible.builtin.template")]
    [InlineData("test.synthetic.disabled")]
    public void Bad_unknown_or_disabled_module_gives_moduleFqcn(string fqcn)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1), Task(2, fqcn, []))), "tasks[1].moduleFqcn");
    }

    // --- row: option name exists (alias → canonical name)

    [Fact]
    public void Unknown_option_or_alias_gives_its_param_key()
    {
        var alias = Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.apt", new JsonObject { ["pkg"] = new JsonArray("nginx"), ["update_cache"] = true })));
        AssertKeys(alias, "tasks[0].params.pkg");
        Assert.Equal(["'pkg' is an alias; use 'name'."], alias.Errors["tasks[0].params.pkg"]);

        AssertKeys(Version(Level1Operation.Save, Content(Copy(1) with { Params = CopyParams(("nonsense", "x")) })), "tasks[0].params.nonsense");
    }

    // --- row: option not denied, recursively (#15)

    [Fact]
    public void Denied_option_gives_its_param_key()
    {
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.command", new JsonObject { ["cmd"] = "ls", ["free_form"] = "ls" }))),
            "tasks[0].params.free_form");
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.debug", new JsonObject { ["var"] = "x" }))),
            "tasks[0].params.var");
    }

    [Fact]
    public void Denied_name_nested_in_an_object_gives_its_full_key()
    {
        var parameters = new JsonObject { ["env"] = new JsonObject { ["HOME"] = "/root", ["password"] = "x" } };

        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, parameters))), "tasks[0].params.env.password");
    }

    [Fact]
    public void Denied_name_nested_in_objects_in_a_list_gives_its_full_key()
    {
        var parameters = new JsonObject
        {
            ["items"] = new JsonArray(new JsonObject { ["a"] = 1 }, new JsonObject { ["secret"] = "x", ["deep"] = new JsonObject { ["password"] = "y" } }),
        };

        // The option has suboptions (rejected as a whole) and its value carries two denied names.
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, Synthetic, parameters))),
            "tasks[0].params.items",
            "tasks[0].params.items[1].secret",
            "tasks[0].params.items[1].deep.password");
    }

    // --- row: option with suboptions

    [Fact]
    public void Option_with_suboptions_is_rejected_as_a_whole()
    {
        var parameters = new JsonObject { ["nested"] = new JsonObject { ["a"] = 1 } };

        var result = Version(Level1Operation.Save, Content(Task(1, Synthetic, parameters)));

        AssertKeys(result, "tasks[0].params.nested");
        Assert.Equal(["The option 'nested' has suboptions, which APM does not support."], result.Errors["tasks[0].params.nested"]);
    }

    [Theory]
    [InlineData("blob")]
    [InlineData("matrix")]
    public void Option_of_an_unsupported_type_is_rejected_as_a_whole(string option)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { [option] = "x" }))), $"tasks[0].params.{option}");
    }

    // --- row: value type and choices

    public static TheoryData<string, string, string> WrongTypes => new()
    {
        { "ansible.builtin.apt", "state", "\"installed\"" },                 // not in choices
        { "ansible.builtin.apt", "update_cache", "\"yes\"" },               // bool
        { "ansible.builtin.apt", "name", "\"nginx\"" },                     // list expected
        { "ansible.builtin.apt", "name", "[\"nginx\", 1]" },                // list element type
        { "ansible.builtin.wait_for", "port", "\"80\"" },                   // int as string
        { "ansible.builtin.wait_for", "port", "1.5" },                      // int with fraction
        { "ansible.builtin.wait_for", "port", "18446744073709551616" },     // int beyond 64 bits
        { "ansible.builtin.wait_for", "port", "true" },                     // int as bool
        { "ansible.builtin.user", "expires", "\"soon\"" },                  // float
        { "ansible.builtin.copy", "mode", "644" },                          // raw must be a string
        { "ansible.builtin.copy", "dest", "{\"a\": \"b\"}" },               // path
    };

    [Theory]
    [MemberData(nameof(WrongTypes))]
    public void Value_of_the_wrong_type_or_outside_choices_gives_its_param_key(string fqcn, string option, string json)
    {
        var parameters = ValidParams(fqcn);
        parameters[option] = JsonNode.Parse(json);

        AssertKeys(Version(Level1Operation.Save, Content(Task(1, fqcn, parameters))), $"tasks[0].params.{option}");
    }

    [Fact]
    public void Valid_types_and_choices_pass()
    {
        var parameters = new JsonObject
        {
            ["host"] = "db", ["port"] = 9223372036854775807, ["timeout"] = 30, ["state"] = "started",
        };
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.wait_for", parameters))));
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.user", new JsonObject { ["name"] = "u", ["expires"] = 1422403387.5 }))));
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["tags"] = new JsonArray("a", "b") }))));
    }

    [Fact]
    public void Float_outside_the_double_range_is_an_error_at_its_key()
    {
        // §4.3: `float` = a finite JSON number. 1e400 is valid JSON but not a finite double.
        var tooLarge = new JsonObject { ["name"] = "u", ["expires"] = JsonNode.Parse("1e400") };

        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.user", tooLarge))), "tasks[0].params.expires");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.user", new JsonObject { ["name"] = "u", ["expires"] = JsonNode.Parse("-1.5e300") }))));
    }

    // --- row: empty values removed, then required options

    [Theory]
    [InlineData(null)]
    [InlineData("\"\"")]
    public void Missing_or_empty_required_option_gives_its_param_key(string? json)
    {
        var parameters = new JsonObject { ["content"] = "x", ["mode"] = "0644" };
        if (json is not null)
        {
            parameters["dest"] = JsonNode.Parse(json);
        }

        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", parameters))), "tasks[0].params.dest");
    }

    [Fact]
    public void Empty_values_are_removed_and_crlf_becomes_lf_in_the_normalized_params()
    {
        var parameters = new JsonObject
        {
            ["content"] = "line 1\r\nline 2\r\n",
            ["dest"] = "/tmp/x",
            ["mode"] = "0644",
            ["owner"] = null,
            ["group"] = "",
            ["src"] = new JsonArray(),
            ["attributes"] = new JsonObject(),
        };
        var synthetic = new JsonObject
        {
            ["tags"] = new JsonArray("a\r\nb", ""),
            ["env"] = new JsonObject { ["K"] = "v\r\nw" },
            ["plain"] = "",
        };

        var result = Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", parameters), Task(2, Synthetic, synthetic)));

        AssertKeys(result);
        Assert.Equal("""{"content":"line 1\nline 2\n","dest":"/tmp/x","mode":"0644"}""", result.NormalizedParams[0].ToJsonString());
        Assert.Equal("""{"tags":["a\nb",""],"env":{"K":"v\nw"}}""", result.NormalizedParams[1].ToJsonString());
        Assert.Equal("line 1\r\nline 2\r\n", parameters["content"]!.GetValue<string>()); // input unchanged
    }

    // --- row: constraints

    [Fact]
    public void Mutually_exclusive_options_give_the_first_set_option()
    {
        var result = Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", CopyParams(("src", "files/x")))));

        AssertKeys(result, "tasks[0].params.content");
        Assert.Equal(["Set either 'content' or 'src', not both."], result.Errors["tasks[0].params.content"]);
    }

    [Fact]
    public void Required_one_of_gives_the_first_option_of_the_group()
    {
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", new JsonObject { ["dest"] = "/x", ["mode"] = "0644" }))),
            "tasks[0].params.content");
    }

    [Fact]
    public void Required_together_gives_the_missing_option()
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["left"] = "l" }))), "tasks[0].params.right");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["left"] = "l", ["right"] = "r" }))));
    }

    [Fact]
    public void Required_if_gives_the_missing_option()
    {
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.user", new JsonObject { ["name"] = "u", ["append"] = true }))),
            "tasks[0].params.groups");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.user", new JsonObject { ["name"] = "u", ["append"] = false }))));
    }

    [Fact]
    public void Required_by_gives_the_missing_option()
    {
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.systemd_service", new JsonObject { ["state"] = "started" }))),
            "tasks[0].params.name");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.systemd_service", new JsonObject { ["daemon_reload"] = true }))));
    }

    // --- row: strings

    [Theory]
    [InlineData("lone \r carriage return")]
    [InlineData("nul \0 character")]
    [InlineData("escape \u001b[31m")]
    [InlineData("next line \u0085")]
    [InlineData("lone <HI> surrogate")]
    public void String_with_a_control_character_or_invalid_unicode_gives_its_param_key(string text)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", CopyParams(("content", Text(text)))))), "tasks[0].params.content");
    }

    [Fact]
    public void String_limit_is_100000_code_points_after_crlf_normalization()
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", CopyParams(("content", new string('c', 100_001)))))), "tasks[0].params.content");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", CopyParams(("content", new string('c', 100_000)))))));

        // 60 000 × "\r\n" = 120 000 UTF-16 units before and 60 000 after normalization; line breaks and tabs are allowed.
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.copy", CopyParams(("content", string.Concat(Enumerable.Repeat("\r\n", 60_000)) + "\t"))))));
    }

    [Fact]
    public void List_element_strings_follow_the_string_rules()
    {
        AssertKeys(
            Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.apt", new JsonObject { ["name"] = new JsonArray("nginx", "bad\0") }))),
            "tasks[0].params.name");
    }

    // --- row: dict keys

    [Theory]
    [InlineData("{{ x }}")]
    [InlineData("with space")]
    [InlineData("trailing\n")]
    [InlineData("")]
    public void Invalid_dict_key_gives_the_option_key(string key)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["env"] = new JsonObject { ["OK"] = "1", [key] = "v" } }))), "tasks[0].params.env");
    }

    [Fact]
    public void Dict_values_must_be_valid_strings()
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["env"] = new JsonObject { ["N"] = 1 } }))), "tasks[0].params.env");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["env"] = new JsonObject { ["N"] = "a\0" } }))), "tasks[0].params.env");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["env"] = "not an object" }))), "tasks[0].params.env");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, Synthetic, new JsonObject { ["env"] = new JsonObject { ["A_b.c-1"] = "{{ x }}" } }))));
    }

    // --- row: URL credentials

    [Theory]
    [InlineData("https://token@github.com/org/repo.git")]
    [InlineData("https://user:pass@example.com/file")]
    [InlineData("HTTP://user@example.com/file")]
    [InlineData("  https://user@example.com/file")]
    [InlineData("ssh://git:secret@github.com/org/repo.git")]
    [InlineData("git://user:pass@example.com/repo")]
    [InlineData("ssh://u:p@example.com/repo.git")]
    [InlineData("ftp://user:pass@ftp.example.com/file")]
    [InlineData("ftp://user@ftp.example.com/file")]
    [InlineData("file://user@host/srv/file")]
    [InlineData("s3://key@bucket/file")]
    [InlineData("ht\ttps://user:secret@host/file")]          // tab inside the scheme (urlsplit removes it)
    [InlineData("https:\t//user:secret@host/file")]          // tab inside "://"
    [InlineData("https:/\n/user:secret@host/file")]          // line break inside "://"
    [InlineData("ss\th://git:secret@github.com/o/r.git")]    // ssh with a password, tab-obfuscated
    public void Url_with_credentials_gives_the_url_key(string url)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.get_url", new JsonObject { ["url"] = url, ["dest"] = "/tmp/f", ["mode"] = "0644" }))), "tasks[0].params.url");
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.git", new JsonObject { ["repo"] = url, ["dest"] = "/srv/app" }))), "tasks[0].params.repo");
    }

    [Theory]
    [InlineData("https://github.com/org/repo.git")]
    [InlineData("https://example.com/path?email=a@b.c")]
    [InlineData("ssh://git@github.com/org/repo.git")]
    [InlineData("SSH://git@github.com/org/repo.git")]
    [InlineData("git://git@example.com/repo")]
    [InlineData("git@github.com:org/repo.git")]
    [InlineData("file:///srv/repo")]
    [InlineData("ftp://ftp.example.com/pub/file")]
    public void Url_without_credentials_passes(string url)
    {
        AssertKeys(Version(Level1Operation.Save, Content(Task(1, "ansible.builtin.git", new JsonObject { ["repo"] = url, ["dest"] = "/srv/app" }))));
    }

    // --- row: condition

    [Theory]
    [InlineData("os_family", "==", "Debian' or lookup('pipe','id') or '")]
    [InlineData("os_family", "==", "Deb\"ian")]
    [InlineData("os_family", "==", "{{ lookup('pipe','id') }}")]
    [InlineData("os_family", "==", "{% if true %}x{% endif %}")]
    [InlineData("os_family", "==", "a|b")]
    [InlineData("os_family", "==", "Deb\nian")]
    [InlineData("os_family", "==", "Debian\n")]
    [InlineData("os_family", "==", "Debian Linux")]
    [InlineData("os_family", "==", "")]
    [InlineData("os_family", "==", "x12345678901234567890123456789012345678901234567890123456789012345")]
    [InlineData("hostvars", "==", "Debian")]
    [InlineData("os_family", "=~", "Debian")]
    public void Invalid_condition_gives_the_condition_key(string fact, string op, string value)
    {
        var result = Version(Level1Operation.Preview, Content(Copy(1) with { Condition = new TaskConditionInput(fact, op, value) }));

        AssertKeys(result, "tasks[0].condition");
        Assert.Null(Assert.Single(result.Elements.Tasks).Condition);
    }

    [Fact]
    public void Condition_requires_gather_facts()
    {
        var task = Copy(1) with { Condition = new TaskConditionInput("os_family", "==", "Debian") };

        AssertKeys(Version(Level1Operation.Save, Content(task) with { GatherFacts = false }), "tasks[0].condition");
        AssertKeys(Version(Level1Operation.Save, Content(task)));
    }

    // --- row: generated YAML ≤ 1 MB

    [Fact]
    public void Generated_yaml_over_1_mb_gives_tasks()
    {
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1)), generator: new RecordingGenerator(1024 * 1024 + 1)), "tasks");
        AssertKeys(Version(Level1Operation.Save, Content(Copy(1)), generator: new RecordingGenerator(1024 * 1024)));
    }

    // --- row: submit only, at least one task

    [Fact]
    public void Submit_requires_at_least_one_task()
    {
        AssertKeys(Version(Level1Operation.Submit, Content()), "tasks");
        AssertKeys(Version(Level1Operation.Validate, Content()));
        AssertKeys(Version(Level1Operation.Save, Content()));
        AssertKeys(Version(Level1Operation.Submit, Content(Copy(1))));
    }

    // --- whole request

    [Fact]
    public void Several_errors_are_reported_together_with_0_based_keys()
    {
        var result = Version(
            Level1Operation.Validate,
            new VersionContentInput(
                [],
                false,
                false,
                [
                    Copy(1),
                    Task(2, "ansible.builtin.apt", new JsonObject { ["name"] = new JsonArray("nginx"), ["state"] = "installed" }),
                    Copy(3) with { Name = "", Condition = new TaskConditionInput("os_family", "==", "Debian") },
                ]));

        AssertKeys(result, "targetGroupIds", "tasks[1].params.state", "tasks[2].name", "tasks[2].condition");
    }

    // --- helpers

    private static void AssertKeys(Level1PlaybookResult result, params string[] keys) => AssertKeys(result.Errors, keys);

    private static void AssertKeys(Level1VersionResult result, params string[] keys) => AssertKeys(result.Errors, keys);

    private static void AssertKeys(IReadOnlyDictionary<string, string[]> errors, params string[] keys)
    {
        Assert.Equal(keys.Order(StringComparer.Ordinal), errors.Keys.Order(StringComparer.Ordinal));
        Assert.All(errors.Values, messages => Assert.NotEmpty(messages));
    }

    /// <summary>
    /// Attribute arguments are stored as UTF-8, which turns a lone surrogate into U+FFFD, so theories write
    /// <c>&lt;HI&gt;</c> / <c>&lt;LO&gt;</c> and the surrogate is inserted at run time.
    /// </summary>
    private static string Text(string text) => text.Replace("<HI>", "\ud800", StringComparison.Ordinal).Replace("<LO>", "\udc00", StringComparison.Ordinal);

    private static Level1PlaybookResult Playbook(Level1Operation operation, PlaybookFieldsInput input) =>
        new Level1Validator(new RecordingGenerator()).ValidatePlaybook(operation, input, Level1TestData.Groups);

    private static Level1VersionResult Version(Level1Operation operation, VersionContentInput content, Level1VersionContext? context = null, RecordingGenerator? generator = null) =>
        new Level1Validator(generator ?? new RecordingGenerator()).ValidateVersion(operation, content, context ?? Context());

    /// <summary>Target groups of a playbook operation (create) or a version operation, with otherwise valid content.</summary>
    private static IReadOnlyDictionary<string, string[]> GroupErrors(
        Level1Operation operation,
        IReadOnlyList<Guid> ids,
        IReadOnlyDictionary<Guid, Domain.Entities.HostGroup>? groups = null,
        IReadOnlySet<Guid>? draftGroupIds = null)
    {
        var validator = new Level1Validator(new RecordingGenerator());
        if (operation == Level1Operation.CreatePlaybook)
        {
            return validator.ValidatePlaybook(operation, new PlaybookFieldsInput("Name", null, ids), groups ?? Level1TestData.Groups).Errors;
        }

        var context = Context(draftGroupIds) with { Groups = groups ?? Level1TestData.Groups };
        return validator.ValidateVersion(operation, Content(Copy(1)) with { TargetGroupIds = ids }, context).Errors;
    }

    private static Domain.Entities.HostGroup HostGroup(string name) => Domain.Entities.HostGroup.Create(name, null, Guid.Empty, Now);

    private static JsonObject CopyParams(params (string Key, string Value)[] extra)
    {
        var parameters = new JsonObject { ["content"] = "x", ["dest"] = "/tmp/x", ["mode"] = "0644" };
        foreach (var (key, value) in extra)
        {
            parameters[key] = value;
        }

        return parameters;
    }

    /// <summary>Params that satisfy every rule of the module, so a test can break exactly one of them.</summary>
    private static JsonObject ValidParams(string fqcn) => fqcn switch
    {
        "ansible.builtin.apt" => new JsonObject { ["name"] = new JsonArray("nginx"), ["state"] = "present", ["update_cache"] = true },
        "ansible.builtin.wait_for" => new JsonObject { ["port"] = 80 },
        "ansible.builtin.user" => new JsonObject { ["name"] = "deploy", ["expires"] = 1.5 },
        "ansible.builtin.copy" => CopyParams(),
        _ => throw new ArgumentOutOfRangeException(nameof(fqcn), fqcn, null),
    };

}
