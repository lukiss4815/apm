import { Component, effect, input, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatFormField, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { DictRow, FieldControl } from '../params-form';

/** Text values by key, one row per entry (ansible-integration.md §4.1). */
@Component({
  selector: 'app-dict-field',
  imports: [MatButton, MatFormField, MatLabel, MatInput],
  template: `
    <fieldset [attr.aria-describedby]="describedBy()">
      <legend>{{ label() }}{{ required() ? ' *' : '' }}</legend>
      @for (row of rows(); track $index) {
        <div class="row" data-testid="dict-row">
          <mat-form-field subscriptSizing="dynamic">
            <mat-label>Key</mat-label>
            <input matInput [value]="row.key" (input)="update($index, 'key', $event)" />
          </mat-form-field>
          <mat-form-field subscriptSizing="dynamic">
            <mat-label>Value</mat-label>
            <input matInput [value]="row.value" (input)="update($index, 'value', $event)" />
          </mat-form-field>
          <button
            mat-button
            type="button"
            [attr.aria-label]="'Remove ' + (row.key || 'row')"
            (click)="remove($index)"
          >
            ×
          </button>
        </div>
      }
      <button mat-stroked-button type="button" (click)="add()" data-testid="dict-add">
        Add row
      </button>
    </fieldset>
  `,
  styles: `
    fieldset {
      margin: 0;
      padding: 8px 12px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 4px;
    }
    .row {
      display: flex;
      align-items: center;
      gap: 8px;
      margin-bottom: 8px;
    }
    mat-form-field {
      flex: 1;
      min-width: 0;
    }
  `,
})
export class DictField {
  readonly control = input.required<FieldControl>();
  readonly label = input.required<string>();
  readonly required = input(false);
  readonly describedBy = input<string>();

  protected readonly rows = signal<DictRow[]>([]);

  constructor() {
    effect((onCleanup) => {
      const control = this.control();
      this.rows.set(control.value as DictRow[]);
      const changes = control.valueChanges.subscribe((value) => this.rows.set(value as DictRow[]));
      onCleanup(() => changes.unsubscribe());
    });
  }

  protected add(): void {
    this.control().setValue([...this.rows(), { key: '', value: '' }]);
  }

  protected update(index: number, part: keyof DictRow, event: Event): void {
    const text = (event.target as HTMLInputElement).value;
    this.control().setValue(
      this.rows().map((row, i) => (i === index ? { ...row, [part]: text } : row)),
    );
  }

  protected remove(index: number): void {
    this.control().setValue(this.rows().filter((_, i) => i !== index));
  }
}
