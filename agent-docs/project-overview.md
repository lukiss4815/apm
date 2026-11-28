# Project Overview

## 1. Project Purpose

APM (Ansible Playbook Manager) is an application designed to simplify the creation, validation, review, and management of Ansible Playbooks.

Traditionally, playbooks are written manually in YAML. This requires users to understand YAML syntax, remember module parameters, and manually maintain the structure of their automation tasks. Mistakes can remain unnoticed until a playbook is executed against the target infrastructure.

APM addresses these problems by providing a structured, form-based playbook authoring experience, automated static validation, and a controlled review and approval workflow.

The application also introduces version history and auditability, ensuring that changes to automation definitions are traceable and that approved versions cannot be silently modified.

APM is intended to complement existing Ansible workflows, not replace Ansible itself.

## 2. Target Audience and User Roles

APM is primarily intended for IT and infrastructure teams that use Ansible to manage and automate their environments.

The application supports three primary user roles:

- **Author** – Creates and maintains playbooks, validates them, and submits versions for review.
    
- **Reviewer** – Reviews submitted playbook versions and either approves them or rejects them with feedback.
    
- **Admin** – Manages the application: host groups, the module catalog and the audit log; can archive playbooks and discard drafts. Admin does not bypass the review workflow – an Admin cannot edit another user's draft or review a version they authored.
    

The application is designed to support collaboration between authors and reviewers, including situations where these users have different levels of technical experience.

## 3. Core Capabilities

APM provides the following core capabilities:

### 3.1. Playbook Authoring

- Create and manage Ansible Playbooks through a structured graphical editor.
    
- Select the target host groups for which the playbook is intended. Host groups are names of Ansible inventory groups (e.g. `web`, `database`) maintained by an Admin; a playbook can target several groups.
    
- Build playbooks by adding tasks based on modules from the supported module catalog.
    
- Configure individual tasks through dedicated editing views.
    
- Define task names, select Ansible modules, and configure their parameters using dynamically generated input forms.
    
- Reorder and manage tasks within the playbook.
    
- Preview the complete generated YAML representation while editing.
    

The editor separates playbook-level configuration from individual task configuration. Users construct a playbook by combining configured tasks rather than manually writing its YAML representation.

Values entered in the forms are literal. The MVP does not support Ansible variables or Jinja templates; a task can only have a simple structured condition based on the target host's operating system (e.g. OS family equals `Debian`).

### 3.2. Static Validation

- Validate the complete generated playbook rather than individual tasks in isolation.
    
- Check entered values against the module definitions (required options, types, allowed values) already while editing.
    
- Perform syntax and structural validation using actual Ansible tooling.
    
- Perform static analysis using Ansible Lint.
    
- Present validation results and errors to the user.
    
- Require successful validation before allowing a playbook version to be submitted for review.
    

Validation is static and does not guarantee that a playbook will execute successfully in a real environment.

### 3.3. Review and Approval

- Submit playbook versions for review.
    
- Prevent modifications to versions while they are under review.
    
- Allow reviewers to approve or reject submitted versions.
    
- Require feedback when a version is rejected.
    
- Preserve the complete review history.
    

An approval applies to a specific immutable playbook version, not to an editable playbook as a whole.

### 3.4. Version History and Auditability

- Maintain version history for each playbook.
    
- Preserve previously approved and rejected versions.
    
- Record authorship, review decisions, timestamps, and relevant user actions.
    
- Allow users to access and download approved playbook versions.
    
- Preserve approved versions when newer versions are being developed or reviewed.
    

### 3.5. Playbook Export

- Generate downloadable YAML files from playbook definitions.
    
- Allow users to retrieve approved playbook versions for use in their existing Ansible environments.
    

APM does not execute exported playbooks.

## 4. MVP Scope

The MVP focuses on delivering a complete workflow for creating, validating, reviewing, approving, and exporting individual Ansible Playbooks.

The initial scope includes:

- Form-based playbook authoring.
    
- Dynamic forms for a defined set of supported Ansible modules (21 modules from `ansible.builtin`).
    
- Host groups (names of Ansible inventory groups) managed by Admins and selectable as playbook targets.
    
- Live YAML generation and preview.
    
- Task configuration and reordering.
    
- Static validation using Ansible syntax checking and Ansible Lint.
    
- A controlled review and approval workflow.
    
- Immutable submitted and approved versions.
    
- Version history and basic audit records.
    
- Downloading approved playbook versions.
    
- Web application support for the main authoring and management workflows.
    
- Mobile application support for reviewing pending submissions and performing review actions.
    

The MVP deliberately limits the supported Ansible feature set to keep the initial implementation manageable and predictable.

In particular, the initial authoring scope excludes:

- Ansible Roles.
    
- `include` and `import` mechanisms.
    
- Ansible Vault and encrypted content management.
    
- Multiple plays within a single playbook.
    
- Inventory management (hosts and their variables).
    
- Variables, Jinja templates, loops and handlers in authored playbooks.
    
- Modules outside the supported module catalog.
    

These limitations apply to the initial authoring capabilities and should not be interpreted as restrictions on Ansible itself.

## 5. Future Product Direction

The architecture should allow APM to evolve beyond the initial MVP without requiring fundamental changes to its core design.

Potential future enhancements include:

- Broader Ansible module coverage and support for more complex module parameters.
    
- Advanced playbook editing and additional Ansible features.
    
- Playbook version comparisons and visual diffs.
    
- More advanced review policies and configurable approval workflows.
    
- Expanded auditing, reporting, and administrative capabilities.
    
- Additional identity providers and enterprise identity integration options (e.g. Microsoft Entra ID through Keycloak – deferred from the MVP).
    
- Further improvements to the mobile application.
    

These are potential directions, not commitments within the current MVP.

## 6. Supported Platforms

APM is intended to be available through two client applications:

- **Web application** – The primary interface for playbook creation, editing, validation, management, and review.
- **Mobile application** – Primarily intended to support reviewing submissions, viewing playbook information, and performing approval-related actions.
    

Both clients interact with the same backend and operate on the same underlying application data.

The mobile application does not need to provide full feature parity with the web application.

## 7. Product Boundaries and Non-Goals

APM is a playbook management and governance tool. It is not an infrastructure automation execution platform.

The application is responsible for preparing, validating, reviewing, approving, storing, and distributing Ansible Playbook definitions.

The following responsibilities explicitly remain outside APM's scope:
- Executing playbooks against remote hosts or infrastructure.
- Establishing SSH connections to managed hosts.
- Managing SSH keys or credentials used to access infrastructure.
- Managing infrastructure inventories or target environments.
- Replacing Ansible, Ansible Automation Platform, AWX, or existing execution pipelines.
- Guaranteeing successful playbook execution in a target environment.
    

Ansible tooling may be used internally for static validation and module documentation discovery. Such operations must not result in playbook execution against real infrastructure.

APM is intended to integrate into existing infrastructure automation workflows. Users export approved playbooks and execute them through their existing tools and processes.

## 8. Typical Usage Workflow

1. An Author creates a playbook and selects its target host groups.
    
2. The Author adds tasks by choosing modules from the supported module catalog.
    
3. The Author configures individual tasks through dedicated editing views, including module selection and parameter configuration.
    
4. APM generates the corresponding YAML representation and allows the Author to preview the complete playbook.
    
5. The Author initiates validation of the complete generated YAML file.
    
6. If validation succeeds, the Author can submit the playbook version for review. The submitted version becomes immutable.
    
7. A Reviewer inspects the submission, its generated YAML, and validation results.
    
8. The Reviewer either approves the version or rejects it with feedback.
    
9. If rejected, the Author creates a new version (a copy of the rejected one), applies the required changes, validates it and submits it for review again.
    
10. Once approved, the version becomes available for download and use in the team's existing Ansible execution environment.
    

All versions and relevant review decisions remain available in the playbook's history.