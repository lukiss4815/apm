import { Component, computed, input, output } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { KeptParam } from '../params-form';

const REASONS: Record<KeptParam['reason'], string> = {
  unknown: 'no longer exists. Remove it, or the draft cannot be saved.',
  unsupported: 'is not supported in APM. Remove it, or the draft cannot be saved.',
  misfit:
    'has a stored value that does not fit its current definition. Remove it to set a new one.',
};

/** A stored param that has no control: read-only, kept until it is removed (frontend.md §6). */
@Component({
  selector: 'app-kept-value',
  imports: [MatButton],
  template: `
    <div class="kept" [attr.data-kept]="param().name" data-testid="kept-param">
      <p [class.error]="param().inexact">
        Option <code>{{ param().name }}</code> {{ reason() }}
      </p>
      <pre data-testid="kept-text">{{ param().text }}</pre>
      <button
        mat-stroked-button
        type="button"
        [attr.aria-label]="'Remove option ' + param().name"
        (click)="removed.emit(param().name)"
        data-testid="kept-remove"
      >
        Remove
      </button>
    </div>
  `,
  styles: `
    .kept {
      margin-bottom: 16px;
      padding: 8px 12px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 8px;
    }
    p {
      margin: 0;
    }
    pre {
      max-height: 160px;
      overflow: auto;
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }
    .error {
      color: var(--mat-sys-error);
    }
  `,
})
export class KeptValue {
  readonly param = input.required<KeptParam>();
  readonly removed = output<string>();
  protected readonly reason = computed(() =>
    this.param().inexact
      ? 'has a stored number that is too large to be shown exactly. Save is blocked until you remove it.'
      : REASONS[this.param().reason],
  );
}
