using System;
using Apm.Infrastructure.Migrations.Sql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Apm.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "module_definitions",
                columns: table => new
                {
                    fqcn = table.Column<string>(type: "text", nullable: false),
                    short_description = table.Column<string>(type: "text", nullable: false),
                    options_schema = table.Column<string>(type: "jsonb", nullable: false),
                    constraints = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    basic_options = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    denied_options = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    ansible_version = table.Column<string>(type: "text", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("module_definitions_pkey", x => x.fqcn);
                    table.CheckConstraint("module_definitions_basic_not_denied", "NOT (basic_options && denied_options)");
                    table.CheckConstraint("module_definitions_constraints_is_object", "jsonb_typeof(constraints) = 'object'");
                    table.CheckConstraint("module_definitions_fqcn_format", "fqcn ~ '^[a-z0-9_]+\\.[a-z0-9_]+\\.[a-z0-9_]+$'");
                    table.CheckConstraint("module_definitions_options_is_object", "jsonb_typeof(options_schema) = 'object'");
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "text", nullable: true),
                    display_name = table.Column<string>(type: "text", nullable: false),
                    roles = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("users_pkey", x => x.id);
                    table.CheckConstraint("users_display_name_not_blank", "length(trim(display_name)) > 0");
                    table.CheckConstraint("users_roles_valid", "roles <@ ARRAY['Author', 'Reviewer', 'Admin']::text[]");
                });

            migrationBuilder.CreateTable(
                name: "host_groups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("host_groups_pkey", x => x.id);
                    table.CheckConstraint("host_groups_description_len", "description IS NULL OR length(description) <= 500");
                    table.CheckConstraint("host_groups_name_format", "name ~ '^[a-z][a-z0-9_]{0,62}$' AND name NOT IN ('all', 'ungrouped', 'localhost')");
                    table.ForeignKey(
                        name: "host_groups_created_by_fkey",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "playbooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("playbooks_pkey", x => x.id);
                    table.CheckConstraint("playbooks_description_len", "description IS NULL OR length(description) <= 2000");
                    table.CheckConstraint("playbooks_name_length", "length(name) <= 200");
                    table.CheckConstraint("playbooks_name_not_blank", "length(trim(name)) > 0");
                    table.ForeignKey(
                        name: "playbooks_owner_id_fkey",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_identities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issuer = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("user_identities_pkey", x => x.id);
                    table.CheckConstraint("user_identities_issuer_not_blank", "length(trim(issuer)) > 0");
                    table.CheckConstraint("user_identities_subject_not_blank", "length(trim(subject)) > 0");
                    table.ForeignKey(
                        name: "user_identities_user_id_fkey",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audit_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    entity_type = table.Column<string>(type: "text", nullable: false),
                    entity_id = table.Column<string>(type: "text", nullable: false),
                    playbook_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    details = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb")
                },
                constraints: table =>
                {
                    table.PrimaryKey("audit_events_pkey", x => x.id);
                    table.CheckConstraint("audit_events_action_valid", "action IN ('playbook.created', 'playbook.updated', 'playbook.archived', 'version.draft_created', 'version.draft_saved', 'version.draft_deleted', 'version.validated', 'version.submitted', 'version.approved', 'version.rejected', 'version.downloaded', 'host_group.created', 'host_group.updated', 'host_group.archived', 'module.imported', 'module.enabled', 'module.disabled')");
                    table.CheckConstraint("audit_events_details_is_object", "jsonb_typeof(details) = 'object'");
                    table.CheckConstraint("audit_events_entity_type_valid", "entity_type IN ('playbook', 'version', 'host_group', 'module')");
                    table.ForeignKey(
                        name: "audit_events_actor_id_fkey",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "audit_events_playbook_id_fkey",
                        column: x => x.playbook_id,
                        principalTable: "playbooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "playbook_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    playbook_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_number = table.Column<int>(type: "integer", nullable: false),
                    parent_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false, defaultValueSql: "'Draft'"),
                    become = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    gather_facts = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "true"),
                    generated_yaml = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("playbook_versions_pkey", x => x.id);
                    table.CheckConstraint("playbook_versions_not_own_parent", "parent_version_id IS DISTINCT FROM id");
                    table.CheckConstraint("playbook_versions_number_pos", "version_number > 0");
                    table.CheckConstraint("playbook_versions_status_valid", "status IN ('Draft', 'InReview', 'Approved', 'Rejected')");
                    table.CheckConstraint("playbook_versions_submitted_consistent", "(status = 'Draft' AND submitted_at IS NULL AND generated_yaml IS NULL) OR (status <> 'Draft' AND submitted_at IS NOT NULL AND generated_yaml IS NOT NULL)");
                    table.ForeignKey(
                        name: "playbook_versions_created_by_fkey",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "playbook_versions_parent_version_id_fkey",
                        column: x => x.parent_version_id,
                        principalTable: "playbook_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "playbook_versions_playbook_id_fkey",
                        column: x => x.playbook_id,
                        principalTable: "playbooks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "playbook_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    module_fqcn = table.Column<string>(type: "text", nullable: false),
                    @params = table.Column<string>(name: "params", type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    when_fact = table.Column<string>(type: "text", nullable: true),
                    when_operator = table.Column<string>(type: "text", nullable: true),
                    when_value = table.Column<string>(type: "text", nullable: true),
                    become = table.Column<bool>(type: "boolean", nullable: true),
                    changed_when = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("playbook_tasks_pkey", x => x.id);
                    table.CheckConstraint("playbook_tasks_name_length", "length(name) <= 200");
                    table.CheckConstraint("playbook_tasks_name_not_blank", "length(trim(name)) > 0");
                    table.CheckConstraint("playbook_tasks_params_is_object", "jsonb_typeof(params) = 'object'");
                    table.CheckConstraint("playbook_tasks_position_pos", "position > 0");
                    table.CheckConstraint("playbook_tasks_when_complete", "(when_fact IS NULL) = (when_operator IS NULL) AND (when_fact IS NULL) = (when_value IS NULL)");
                    table.CheckConstraint("playbook_tasks_when_fact_valid", "when_fact IN ('os_family', 'distribution', 'distribution_major_version')");
                    table.CheckConstraint("playbook_tasks_when_operator_valid", "when_operator IN ('==', '!=')");
                    table.CheckConstraint("playbook_tasks_when_value_format", "when_value ~ '^[A-Za-z0-9._-]{1,64}$'");
                    table.ForeignKey(
                        name: "playbook_tasks_module_fqcn_fkey",
                        column: x => x.module_fqcn,
                        principalTable: "module_definitions",
                        principalColumn: "fqcn",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "playbook_tasks_version_id_fkey",
                        column: x => x.version_id,
                        principalTable: "playbook_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "playbook_version_target_groups",
                columns: table => new
                {
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("playbook_version_target_groups_pkey", x => new { x.version_id, x.group_id });
                    table.CheckConstraint("pvtg_position_pos", "position > 0");
                    table.ForeignKey(
                        name: "playbook_version_target_groups_group_id_fkey",
                        column: x => x.group_id,
                        principalTable: "host_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "playbook_version_target_groups_version_id_fkey",
                        column: x => x.version_id,
                        principalTable: "playbook_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reviews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reviewer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decision = table.Column<string>(type: "text", nullable: false),
                    comment = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("reviews_pkey", x => x.id);
                    table.CheckConstraint("reviews_comment_length", "comment IS NULL OR length(comment) <= 2000");
                    table.CheckConstraint("reviews_decision_valid", "decision IN ('Approved', 'Rejected')");
                    table.CheckConstraint("reviews_reject_needs_comment", "decision = 'Approved' OR length(trim(coalesce(comment, ''))) > 0");
                    table.ForeignKey(
                        name: "reviews_reviewer_id_fkey",
                        column: x => x.reviewer_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "reviews_version_id_fkey",
                        column: x => x.version_id,
                        principalTable: "playbook_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "validation_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tool = table.Column<string>(type: "text", nullable: false),
                    tool_version = table.Column<string>(type: "text", nullable: true),
                    success = table.Column<bool>(type: "boolean", nullable: false),
                    issues = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    output = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''"),
                    yaml_sha256 = table.Column<string>(type: "text", nullable: false),
                    duration_ms = table.Column<int>(type: "integer", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("validation_runs_pkey", x => x.id);
                    table.CheckConstraint("validation_runs_duration_ok", "duration_ms IS NULL OR duration_ms >= 0");
                    table.CheckConstraint("validation_runs_issues_array", "jsonb_typeof(issues) = 'array'");
                    table.CheckConstraint("validation_runs_output_len", "length(output) <= 262144");
                    table.CheckConstraint("validation_runs_sha_format", "yaml_sha256 ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("validation_runs_tool_valid", "tool IN ('syntax-check', 'ansible-lint')");
                    table.ForeignKey(
                        name: "validation_runs_created_by_fkey",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "validation_runs_version_id_fkey",
                        column: x => x.version_id,
                        principalTable: "playbook_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "users",
                columns: new[] { "id", "created_at", "display_name", "email", "last_seen_at", "roles" },
                values: new object[] { new Guid("00000000-0000-0000-0000-000000000001"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "APM System", null, null, new string[0] });

            migrationBuilder.CreateIndex(
                name: "audit_events_actor_idx",
                table: "audit_events",
                columns: new[] { "actor_id", "occurred_at" },
                descending: new[] { false, true },
                filter: "actor_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "audit_events_occurred_idx",
                table: "audit_events",
                column: "occurred_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "audit_events_playbook_idx",
                table: "audit_events",
                columns: new[] { "playbook_id", "occurred_at" },
                descending: new[] { false, true },
                filter: "playbook_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "host_groups_name_uq",
                table: "host_groups",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "playbook_tasks_module_idx",
                table: "playbook_tasks",
                column: "module_fqcn");

            migrationBuilder.CreateIndex(
                name: "pvtg_group_idx",
                table: "playbook_version_target_groups",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "playbook_versions_created_by_idx",
                table: "playbook_versions",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "playbook_versions_in_review_idx",
                table: "playbook_versions",
                column: "submitted_at",
                filter: "status = 'InReview'");

            migrationBuilder.CreateIndex(
                name: "playbook_versions_number_uq",
                table: "playbook_versions",
                columns: new[] { "playbook_id", "version_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "playbook_versions_one_draft_uq",
                table: "playbook_versions",
                column: "playbook_id",
                unique: true,
                filter: "status = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "playbook_versions_parent_idx",
                table: "playbook_versions",
                column: "parent_version_id",
                filter: "parent_version_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "playbooks_owner_idx",
                table: "playbooks",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "playbooks_updated_idx",
                table: "playbooks",
                column: "updated_at",
                descending: new bool[0],
                filter: "NOT is_archived");

            migrationBuilder.CreateIndex(
                name: "reviews_reviewer_idx",
                table: "reviews",
                column: "reviewer_id");

            migrationBuilder.CreateIndex(
                name: "reviews_version_id_uq",
                table: "reviews",
                column: "version_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "user_identities_issuer_subject_uq",
                table: "user_identities",
                columns: new[] { "issuer", "subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "user_identities_user_id_idx",
                table: "user_identities",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "validation_runs_version_latest_idx",
                table: "validation_runs",
                columns: new[] { "version_id", "tool", "created_at" },
                descending: new[] { false, false, true });

            // Elements EF Core cannot model (database.md §7), after all tables exist:
            // functions and triggers copied verbatim from agent-docs/reference/schema.sql ...
            migrationBuilder.Sql(EmbeddedSql.Read("0001_functions_triggers.sql"));

            // ... and the two deferrable unique constraints (checked at commit, so positions can be swapped).
            migrationBuilder.Sql(
                "ALTER TABLE playbook_tasks ADD CONSTRAINT playbook_tasks_position_uq "
                + "UNIQUE (version_id, position) DEFERRABLE INITIALLY DEFERRED;");
            migrationBuilder.Sql(
                "ALTER TABLE playbook_version_target_groups ADD CONSTRAINT pvtg_position_uq "
                + "UNIQUE (version_id, position) DEFERRABLE INITIALLY DEFERRED;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Triggers and functions first: apm_has_role depends on users (database.md §7).
            migrationBuilder.Sql(EmbeddedSql.Read("0001_functions_triggers_down.sql"));

            migrationBuilder.DropTable(
                name: "audit_events");

            migrationBuilder.DropTable(
                name: "playbook_tasks");

            migrationBuilder.DropTable(
                name: "playbook_version_target_groups");

            migrationBuilder.DropTable(
                name: "reviews");

            migrationBuilder.DropTable(
                name: "user_identities");

            migrationBuilder.DropTable(
                name: "validation_runs");

            migrationBuilder.DropTable(
                name: "module_definitions");

            migrationBuilder.DropTable(
                name: "host_groups");

            migrationBuilder.DropTable(
                name: "playbook_versions");

            migrationBuilder.DropTable(
                name: "playbooks");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
