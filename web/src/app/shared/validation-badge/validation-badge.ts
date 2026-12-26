import { Component, computed, input } from '@angular/core';
import { ValidationState } from '../../api/generated/models/validation-state';

type Status = ValidationState['status'];

const LABELS: Record<Status, string> = {
  NotRun: 'Not run',
  Passed: 'Passed',
  Failed: 'Failed',
  Outdated: 'Outdated',
};

/** `ValidationState` of the saved version, exactly as the backend computed it. */
@Component({
  selector: 'app-validation-badge',
  template: `<span class="badge" [class]="status()" data-testid="validation-badge">{{
    label()
  }}</span>`,
  styles: `
    .badge {
      display: inline-block;
      padding: 2px 10px;
      border-radius: 12px;
      font: var(--mat-sys-label-medium);
      background: var(--mat-sys-surface-container-high);
      color: var(--mat-sys-on-surface);
      white-space: nowrap;
    }
    .Passed {
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
    }
    .Failed {
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
    .Outdated {
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
  `,
})
export class ValidationBadge {
  readonly status = input.required<Status>();
  /** An unknown value (api.md §1) is shown as it is. */
  protected readonly label = computed(() => LABELS[this.status()] ?? this.status());
}
