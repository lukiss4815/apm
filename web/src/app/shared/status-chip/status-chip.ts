import { Component, computed, input } from '@angular/core';
import { VersionStatus } from '../../api/generated/models/version-status';

const LABELS: Record<VersionStatus, string> = {
  Draft: 'Draft',
  InReview: 'In review',
  Approved: 'Approved',
  Rejected: 'Rejected',
};

/** Label for a version status. */
@Component({
  selector: 'app-status-chip',
  template: `<span class="chip" [class]="status()" data-testid="status-chip">{{ label() }}</span>`,
  styles: `
    .chip {
      display: inline-block;
      padding: 2px 10px;
      border-radius: 12px;
      font: var(--mat-sys-label-medium);
      background: var(--mat-sys-surface-container-high);
      color: var(--mat-sys-on-surface);
      white-space: nowrap;
    }
    .InReview {
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
    }
    .Approved {
      background: var(--mat-sys-primary-container);
      color: var(--mat-sys-on-primary-container);
    }
    .Rejected {
      background: var(--mat-sys-error-container);
      color: var(--mat-sys-on-error-container);
    }
  `,
})
export class StatusChip {
  readonly status = input.required<VersionStatus>();
  protected readonly label = computed(() => LABELS[this.status()]);
}
