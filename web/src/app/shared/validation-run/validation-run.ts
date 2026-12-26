import { Component, computed, input, signal } from '@angular/core';
import { ValidationIssue } from '../../api/generated/models/validation-issue';
import { ValidationRun } from '../../api/generated/models/validation-run';
import { countText, isWarning, taskIndex } from './issues';

/** One run of a validation tool: result, optionally its issues, and the raw output as text. */
@Component({
  selector: 'app-validation-run',
  template: `
    <p data-testid="run-summary">
      <strong>{{ run().tool }}</strong>
      @if (run().toolVersion) {
        {{ run().toolVersion }}
      }
      – <span [class.error]="!run().success">{{ run().success ? 'passed' : 'failed' }}</span>{{
        details()
      }}
    </p>
    @if (!run().success && !run().issues.length) {
      <p data-testid="run-no-issues">
        The tool failed without naming a problem; see its raw output.
      </p>
    }
    @if (showIssues() && run().issues.length) {
      <ul>
        @for (issue of run().issues; track $index) {
          <li data-testid="run-issue">
            <span [class.error]="!isWarning(issue)">{{
              isWarning(issue) ? 'Warning' : 'Error'
            }}</span>
            – {{ placeOf(issue) }}: {{ issue.message }} (<code>{{ issue.rule }}</code
            >)
          </li>
        }
      </ul>
    }
    @if (run().output) {
      <details (toggle)="opened.set($any($event.target).open)" data-testid="run-output">
        <summary>Raw output of {{ run().tool }}</summary>
        @if (opened()) {
          <pre data-testid="run-output-text">{{ run().output }}</pre>
        }
      </details>
    }
  `,
  styles: `
    p,
    ul {
      margin: 4px 0;
      overflow-wrap: anywhere;
    }
    summary {
      cursor: pointer;
      color: var(--mat-sys-on-surface-variant);
    }
    pre {
      max-height: 40vh;
      margin: 4px 0;
      padding: 12px;
      overflow: auto;
      font-size: 13px;
      white-space: pre-wrap;
      overflow-wrap: anywhere;
      background: var(--mat-sys-surface-container);
      border-radius: 4px;
    }
    .error {
      color: var(--mat-sys-error);
    }
  `,
})
export class ValidationRunView {
  readonly run = input.required<ValidationRun>();
  readonly showIssues = input(false);
  /** Task names of the validated content in its order; empty when that content is not known. */
  readonly taskNames = input<readonly string[]>([]);

  protected readonly opened = signal(false);
  protected readonly isWarning = isWarning;
  protected readonly details = computed(() => {
    const { issues, durationMs } = this.run();
    const counts = countText(issues);
    const duration = durationMs === null ? '' : ` (${(durationMs / 1000).toFixed(1)} s)`;
    return (counts ? `, ${counts}` : '') + duration;
  });

  protected placeOf({ taskPosition, field }: ValidationIssue): string {
    if (taskPosition === null) {
      return 'Whole playbook';
    }
    const name = this.taskNames()[taskIndex(taskPosition)];
    return `Task ${taskPosition}${name ? ` "${name}"` : ''}${field ? `, ${field}` : ''}`;
  }
}
