# Workflow

> **Read this when:** you implement any operation that changes a playbook, a version, a review or a host group; when you compute `allowedActions`; when you write audit events.
> **This file is the single source of the permission matrix (§4) and the state machine (§2).** Other documents link here instead of copying.
> **Related:** [database.md §4](database.md#4-invariants-where-each-one-is-enforced) (how invariants are enforced) · [api.md](api.md)

## 1. Concepts

- A **playbook** is a named container with a history of numbered **versions** (1, 2, 3, …).
- A **version** holds everything that becomes the YAML: target host groups, play settings (`become`, `gather_facts`) and ordered tasks.
- At any time a playbook has **at most one Draft**. All other versions are immutable.
- An approval applies to one version – to the exact YAML frozen at submission.
- The **latest approved version** = the Approved version with the highest number. It is what users normally download.

## 2. Version state machine

```mermaid
stateDiagram-v2
    [*] --> Draft: create playbook (v1)<br/>or create draft (copy of latest version)
    Draft --> Draft: save / validate
    Draft --> [*]: discard (not v1)
    Draft --> InReview: submit<br/>[author ∧ validation Passed ∧ ≥1 task ∧ ≥1 group]
    InReview --> Approved: review Approved<br/>[Reviewer ∧ not author]
    InReview --> Rejected: review Rejected + comment<br/>[Reviewer ∧ not author]
    Approved --> [*]
    Rejected --> [*]
    note right of InReview
        Immutable from here on.
        YAML frozen at submit.
    end note
```

| Transition | Who | Preconditions | Effects | Audit |
|---|---|---|---|---|
| create playbook → v1 Draft | Author | target groups valid | playbook + version 1 | `playbook.created`, `version.draft_created` |
| create draft → vN Draft | Author | playbook not archived; no Draft exists | copy of latest version (any status): settings, non-archived target groups (positions renumbered `1..n`), tasks; `parent_version_id` = source; N = max(existing numbers) + 1, so a discarded Draft's number may be used again | `version.draft_created` |
| save | version author (with Author role) | Draft; `rowVersion` matches; level 1 ok | replace settings, groups, tasks; `updated_at` = now | `version.draft_saved` (details: task count) |
| validate | version author (with Author role) | Draft; playbook not archived; level 1 ok (incl. ≥ 1 target group); tooling available | 1–2 validation runs stored | `version.validated` |
| discard | version author or Admin | Draft; version number > 1; playbook not archived | version row and its children deleted | `version.draft_deleted` |
| submit | version author (with Author role) | Draft; level 1 ok; `ValidationState = Passed` for the current YAML; ≥1 task; ≥1 target group; no archived target group; playbook not archived | status `InReview`, `generated_yaml` frozen, `submitted_at` | `version.submitted` (details: hash) |
| approve | Reviewer ≠ version author | InReview | review row; status `Approved` | `version.approved` (details: `reviewId`) |
| reject | Reviewer ≠ version author | InReview; non-blank comment | review row; status `Rejected` | `version.rejected` (details: `reviewId`; the comment text is never copied into the audit log) |

Not allowed (by design): editing or deleting any non-Draft version; changing a review; re-opening a Rejected version (create a new Draft instead); deleting version 1 (archive the playbook instead); a second review.

## 3. Playbook lifecycle

```mermaid
stateDiagram-v2
    [*] --> Active: create
    Active --> Active: rename / new versions
    Active --> Archived: archive<br/>[owner or Admin ∧ no version InReview]
    Archived --> [*]
    note right of Archived
        Read-only, irreversible.
        All versions stay readable and downloadable.
    end note
```

- Archived playbooks are hidden from the default list (`includeArchived=true` shows them). No new versions, no edits, no submits; a Draft left in an archived playbook stays read-only.
- Playbooks are never deleted.

### Answers to the open business questions
| Question | Rule |
|---|---|
| What happens when an approved playbook needs a change? | An Author creates a **new Draft** (copy of the latest version). The approved version is not touched. |
| Does the previous approved version stay available? | **Yes.** Every Approved version stays readable and downloadable forever (also after the playbook is archived). |
| Can the approved version be downloaded while a newer version is in review? | **Yes.** `latestApprovedVersion` keeps pointing to it until a newer version is approved. |
| What if the newer version is rejected? | Nothing changes for the approved one. The author creates another Draft (copied from the rejected version, so the reviewer's requested changes can be applied). |
| Can a new Draft be started while a version is in review? | Yes (one Draft at a time). It copies the latest version, i.e. the one in review. |
| Who may continue someone else's work? | Any Author may create the next Draft of a playbook. The Draft then belongs to its creator; only they edit, validate and submit it. |
| Can a Draft be validated by someone else or submitted unvalidated? | No and no. |

## 4. Permissions

Roles: **Author**, **Reviewer**, **Admin** – independent; a user can hold several. "Owner" = creator of the playbook. "Version author" = creator of that version. All authenticated users can **read** all playbooks, versions, validation results, reviews and the audit history of a playbook.

| Operation | Author | Reviewer | Admin | Additional conditions |
|---|:-:|:-:|:-:|---|
| View playbooks, versions, YAML, validations, reviews | ✓ | ✓ | ✓ | – |
| Download any version | ✓ | ✓ | ✓ | – |
| Create playbook (with v1) | ✓ | – | – | – |
| Rename / edit description | owner | – | ✓ | not archived |
| Archive playbook | owner | – | ✓ | no version InReview |
| Create Draft | ✓ | – | – | not archived; no Draft exists |
| Edit / validate / submit Draft | version author | – | – | Draft; playbook not archived; submit needs Passed validation |
| Discard Draft | version author | – | ✓ | Draft; not version 1; playbook not archived |
| Review (approve / reject) | – | ✓ | – | InReview; **user ≠ version author** |
| Pending reviews list | – | ✓ | – | own versions excluded |
| Manage host groups | – | – | ✓ | names immutable |
| Enable/disable modules, import modules | – | – | ✓ | – |
| Audit log of one playbook | ✓ | ✓ | ✓ | – |
| Full audit log (all filters) | – | – | ✓ | – |

Notes:
- A "–" in the Author/Reviewer column for Admin-only rows means the role alone does not grant it. A user who is both Admin and Author can do both columns' operations, but rules like *user ≠ version author* still apply.
- Editing, validating and submitting a Draft need **both** the Author role and being the version author: a version author who lost the Author role in Keycloak can no longer change their Draft (an Admin can still discard it).
- **Admin cannot** edit another user's Draft, review own versions, submit without validation, un-archive a playbook or change history.
- `allowedActions` ([api.md §5](api.md#5-allowedactions)) is computed from exactly this table and the state machine.

## 5. Host groups and modules in the workflow

- Host groups are selected per version (1..10, union in `hosts:`). An Admin can archive a group: it can no longer be **added** to a Draft; versions that already use it keep it. A Draft that still targets an archived group cannot be submitted until the author removes it. Creating a Draft skips archived groups of the source version.
- A disabled module cannot be used in Drafts (level-1 error); submitted versions that use it are unaffected.
- Re-importing modules after an Ansible upgrade can make existing Drafts invalid (renamed/removed options) – authors fix them; frozen versions are unaffected.
- A module removed from `modules.json` is not deleted: the next import disables it ([ansible-integration.md §3.3](ansible-integration.md#33-import-pipeline-post-apiv1modulesimport-admin)), with the same effect as disabling it by hand.

## 6. Validation in the workflow

- Validation is explicit (button), not automatic on save. The live preview shows level-1 problems while typing.
- Any change to a Draft that changes its YAML makes the validation `Outdated` (detected by hash, nothing is reset in the database).
- Warnings from ansible-lint are shown but do not block submission.
- See [ansible-integration.md §6](ansible-integration.md#6-validation-pipeline) for the pipeline and `ValidationState`.

## 7. Audit log

Append-only; written in the same transaction as the change. `actor_id` = current user (`NULL` for system actions such as startup seeding). `details` holds small JSON facts, never secrets, never full YAML or comments.

| `action` | `entity_type` / `entity_id` | `details` |
|---|---|---|
| `playbook.created` | playbook / id | `{name}` |
| `playbook.updated` | playbook / id | `{changed: ["name", "description"]}` – only the changed fields; an update that changes nothing writes no event |
| `playbook.archived` | playbook / id | `{}` |
| `version.draft_created` | version / id | `{versionNumber, parentVersionId}` |
| `version.draft_saved` | version / id | `{taskCount}` |
| `version.draft_deleted` | version / id | `{versionNumber}` |
| `version.validated` | version / id | `{yamlSha256, syntaxCheck: true/false, ansibleLint: true/false/null}` |
| `version.submitted` | version / id | `{yamlSha256}` |
| `version.approved` | version / id | `{reviewId}` |
| `version.rejected` | version / id | `{reviewId}` |
| `version.downloaded` | version / id | `{}` (Approved versions only) |
| `host_group.created` / `updated` / `archived` | host_group / id | `{name}` (updating or archiving an archived group → 409 `host_group_archived`; an update with the current description writes nothing and no event). Development seeding writes one `host_group.created` per group it inserts, with `actor_id = NULL` ([database.md §9](database.md#9-seed-data)). |
| `module.imported` | module / `*` | `{imported, ansibleCore}` (only on success – a failed import changes nothing and writes no event). An import started by Development seeding has `actor_id = NULL`. |
| `module.enabled` / `module.disabled` | module / fqcn | `{}`. Written by a PATCH that changes `isEnabled` (a PATCH with the current value writes nothing), and `module.disabled` also by an import for each enabled module that is no longer in `modules.json`. |

`playbook_id` and `version_id` columns are filled whenever the event concerns a playbook/version, so the history of one playbook is a single indexed query.

## 8. Typical end-to-end scenario (acceptance test)

Five test users, all roles as in the dev realm ([authentication.md](authentication.md)): `author` and `author2` (Author), `reviewer` (Reviewer), `lead` (Author, Reviewer), `admin` (Author, Reviewer, Admin).

1. `author` creates "Install nginx" targeting `web` → v1 Draft. `author2` tries to save v1 → 403 `forbidden`.
2. Adds 3 tasks, saves, validates → lint reports `no-changed-when` on the command task → adds `changedWhen: false` → validates → Passed → submits.
3. `author` tries to review v1 → 403 `forbidden`: they have no Reviewer role, and the role policy is checked before the self-review rule ([api.md §3](api.md#3-order-of-checks-determines-which-error-wins)).
4. `reviewer` sees v1 in the pending list and rejects it with a comment.
5. `author` creates v2 (copy of v1). While v2 is a Draft, `lead` tries to create another Draft → 409 `draft_already_exists`. `author` fixes v2, validates, submits.
6. `lead` approves v2 → `latestApprovedVersion = v2`; v2 is downloadable; the audit log shows the whole story.
7. `lead` creates v3 (Draft), validates and submits it. `lead` tries to review v3 → 403 `self_review_forbidden`, and v3 is not in their own pending list. While v3 is InReview, v2 is still downloadable and `author` (the owner) archiving the playbook gets 409 `playbook_has_version_in_review`.
8. `admin` creates, validates and submits a playbook of their own and tries to review it → 403 `self_review_forbidden` (Admin does not bypass separation of duties).
9. `author2` reads the audit log of the first playbook (`playbookId`), which shows the whole story; without `playbookId` → 403 `forbidden`. `admin` reads the full audit log.
