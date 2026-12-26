import { DatePipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ValidationState } from '../../../api/generated/models/validation-state';
import { ValidationBadge } from '../../../shared/validation-badge/validation-badge';
import { countText, isWarning } from '../../../shared/validation-run/issues';
import { ValidationRunView } from '../../../shared/validation-run/validation-run';
import { groupIssues, ValidationResults } from '../validation-issues';

/** The task, and the option if one is known, that an issue belongs to. */
export interface IssueTarget {
  taskKey: string;
  field: string | null;
}

/**
 * State of the **saved** draft and the results of the last validation in this editor (frontend.md
 * §6). Lists every issue, also those without a task or a control.
 */
@Component({
  selector: 'app-validation-panel',
  imports: [DatePipe, RouterLink, ValidationBadge, ValidationRunView],
  templateUrl: './validation-panel.html',
  styleUrl: './validation-panel.scss',
})
export class ValidationPanel {
  readonly versionId = input.required<string>();
  readonly state = input.required<ValidationState>();
  readonly results = input<ValidationResults | null>(null);
  /** The tasks of the form in their current order. */
  readonly tasks = input.required<readonly { key: string; name: string }[]>();
  readonly dirty = input(false);
  readonly issueSelected = output<IssueTarget>();

  protected readonly isWarning = isWarning;
  protected readonly groups = computed(() => {
    const results = this.results();
    return results ? groupIssues(results, this.tasks()) : [];
  });
  protected readonly counts = computed(() =>
    countText(this.results()?.runs.flatMap((run) => run.issues) ?? []),
  );
  protected readonly newer = computed(() => {
    const results = this.results();
    return results !== null && results.checkedAt !== this.state().checkedAt;
  });
  /** The backend decides what is outdated; the client never derives it. */
  protected readonly outdated = computed(
    () => !this.newer() && !['Passed', 'Failed'].includes(this.state().status),
  );
  protected readonly lintSkipped = computed(() => {
    const runs = this.results()?.runs ?? [];
    return runs.some((r) => !r.success) && !runs.some((r) => r.tool === 'ansible-lint');
  });
}
