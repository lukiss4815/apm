using System.Text;
using System.Text.Json.Nodes;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks.Validation;

/// <summary>
/// Level-1 validation (ansible-integration.md §4.3), hand-written and free of I/O: the caller loads the module
/// definitions, host groups and Draft ids the content refers to. Level 1 owns every content rule, including the schema
/// limits of openapi.yaml (api.md §3 step 6). It never throws for invalid content; it reports errors keyed by camelCase
/// JSON paths with 0-based indexes (api.md §6).
/// </summary>
public sealed class Level1Validator(IPlaybookYamlGenerator generator)
{
    public const int MaxTargetGroups = 10;
    public const int MaxTasks = 200;

    /// <summary>Generated YAML limit (1 MB, the request body limit of api.md §9).</summary>
    public const int MaxYamlBytes = 1024 * 1024;

    /// <summary><c>createPlaybook</c> / <c>updatePlaybook</c>: name, description and (create only) target groups.</summary>
    public Level1PlaybookResult ValidatePlaybook(
        Level1Operation operation,
        PlaybookFieldsInput input,
        IReadOnlyDictionary<Guid, HostGroup> groups)
    {
        if (operation is not (Level1Operation.CreatePlaybook or Level1Operation.UpdatePlaybook))
        {
            throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not a playbook operation.");
        }

        var errors = new Level1Errors();
        AddIfError(errors, "name", TextRules.CheckName(input.Name));
        AddIfError(errors, "description", TextRules.CheckDescription(input.Description));

        if (operation == Level1Operation.CreatePlaybook)
        {
            // A new playbook has no Draft yet, so an archived group is never allowed.
            CheckTargetGroups(input.TargetGroupIds ?? [], groups, new HashSet<Guid>(), errors);
        }

        return new Level1PlaybookResult(errors.ToDictionary());
    }

    /// <summary>Save, preview, validate and submit of a version's content.</summary>
    public Level1VersionResult ValidateVersion(Level1Operation operation, VersionContentInput content, Level1VersionContext context)
    {
        if (operation is not (Level1Operation.Save or Level1Operation.Preview or Level1Operation.Validate or Level1Operation.Submit))
        {
            throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not a version operation.");
        }

        var errors = new Level1Errors();

        // Every version operation reports 0 groups; preview still generates (hosts: []), §4.3 target-group row.
        var groupNames = CheckTargetGroups(content.TargetGroupIds, context.Groups, context.DraftGroupIds, errors);

        var tasks = content.Tasks;
        if (tasks.Count > MaxTasks)
        {
            errors.Add("tasks", $"At most {MaxTasks} tasks are allowed.");
        }

        if (operation == Level1Operation.Submit && tasks.Count == 0)
        {
            errors.Add("tasks", "Add at least one task before submitting.");
        }

        var normalized = new List<JsonObject>(tasks.Count);
        var elements = new List<TaskYamlInput>(tasks.Count);
        var seenIds = new HashSet<Guid>();
        for (var i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            var key = $"tasks[{i}]";
            if (task is null)
            {
                // JSON null in the array: model binding does not reject it (element nullability is not enforced).
                errors.Add(key, "The task is missing.");
                normalized.Add([]);
                continue;
            }

            var parameters = ParamsNormalizer.Normalize(task.Params ?? []);
            normalized.Add(parameters);

            if (task.Position != i + 1)
            {
                errors.Add($"{key}.position", $"The position must be {i + 1}.");
            }

            if (operation == Level1Operation.Save && task.Id is { } id)
            {
                if (!context.DraftTaskIds.Contains(id))
                {
                    errors.Add($"{key}.id", "The task id does not belong to this Draft.");
                }
                else if (!seenIds.Add(id))
                {
                    errors.Add($"{key}.id", "The task id is used more than once.");
                }
            }

            var nameError = TextRules.CheckName(task.Name);
            AddIfError(errors, $"{key}.name", nameError);

            var condition = CheckCondition(task.Condition, content.GatherFacts, $"{key}.condition", errors);

            var module = CheckModule(task.ModuleFqcn, context.Modules, $"{key}.moduleFqcn", errors);
            if (module is null)
            {
                // Without a valid module the params cannot be checked, and preview omits the whole task.
                continue;
            }

            var validParams = TaskParamsValidator.Validate(module, parameters, $"{key}.params", errors);
            elements.Add(new TaskYamlInput(
                i + 1,
                nameError is null ? task.Name : null,
                module.Fqcn,
                validParams,
                module.BasicOptions,
                condition,
                task.Become,
                task.ChangedWhen));
        }

        var input = new PlaybookYamlInput(
            context.PlaybookId,
            context.VersionNumber,
            context.PlaybookName,
            groupNames,
            content.Become,
            content.GatherFacts,
            elements);
        var generated = generator.Generate(input);
        if (Encoding.UTF8.GetByteCount(generated.Yaml) > MaxYamlBytes)
        {
            errors.Add("tasks", "The generated YAML is larger than 1 MB.");
        }

        return new Level1VersionResult(errors.ToDictionary(), normalized, input, generated);
    }

    /// <summary>1–10 distinct, existing groups; an archived group only when the Draft already has it. Returns the valid names in order, duplicates once.</summary>
    private static List<string> CheckTargetGroups(
        IReadOnlyList<Guid> ids,
        IReadOnlyDictionary<Guid, HostGroup> groups,
        IReadOnlySet<Guid> draftGroupIds,
        Level1Errors errors)
    {
        const string key = "targetGroupIds";
        if (ids.Count == 0)
        {
            errors.Add(key, "Select at least one target group.");
        }

        if (ids.Count > MaxTargetGroups)
        {
            errors.Add(key, $"At most {MaxTargetGroups} target groups are allowed.");
        }

        var names = new List<string>();
        var seen = new HashSet<Guid>();
        foreach (var id in ids)
        {
            if (!seen.Add(id))
            {
                errors.Add(key, $"Target group {id} is selected more than once.");
                continue;
            }

            if (!groups.TryGetValue(id, out var group))
            {
                errors.Add(key, $"Target group {id} does not exist.");
                continue;
            }

            if (group.IsArchived && !draftGroupIds.Contains(id))
            {
                errors.Add(key, $"Target group '{group.Name}' is archived.");
                continue;
            }

            names.Add(group.Name);
        }

        return names;
    }

    private static ModuleDefinition? CheckModule(
        string? fqcn,
        IReadOnlyDictionary<string, ModuleDefinition> modules,
        string key,
        Level1Errors errors)
    {
        if (!ModuleFqcn.IsValid(fqcn))
        {
            errors.Add(key, "The module name is not a valid FQCN (e.g. ansible.builtin.copy).");
            return null;
        }

        if (!modules.TryGetValue(fqcn!, out var module) || !string.Equals(module.Fqcn, fqcn, StringComparison.Ordinal))
        {
            errors.Add(key, $"Module '{fqcn}' does not exist.");
            return null;
        }

        if (!module.IsEnabled)
        {
            errors.Add(key, $"Module '{fqcn}' is disabled.");
            return null;
        }

        return module;
    }

    private static TaskYamlCondition? CheckCondition(TaskConditionInput? condition, bool gatherFacts, string key, Level1Errors errors)
    {
        if (condition is null)
        {
            return null;
        }

        var valid = true;
        if (!TaskConditionRules.IsValidFact(condition.Fact))
        {
            errors.Add(key, $"The fact must be one of: {string.Join(", ", TaskConditionRules.Facts)}.");
            valid = false;
        }

        if (!TaskConditionRules.IsValidOperator(condition.Operator))
        {
            errors.Add(key, $"The operator must be one of: {string.Join(", ", TaskConditionRules.Operators)}.");
            valid = false;
        }

        if (!TaskConditionRules.IsValidValue(condition.Value))
        {
            errors.Add(key, "The value must be 1–64 characters: letters, digits, '.', '_' or '-'.");
            valid = false;
        }

        if (!gatherFacts)
        {
            errors.Add(key, "A condition requires gather facts to be enabled.");
            valid = false;
        }

        return valid ? new TaskYamlCondition(condition.Fact, condition.Operator, condition.Value) : null;
    }

    private static void AddIfError(Level1Errors errors, string key, string? message)
    {
        if (message is not null)
        {
            errors.Add(key, message);
        }
    }
}
