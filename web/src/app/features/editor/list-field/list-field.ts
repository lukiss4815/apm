import { Component, computed, effect, ElementRef, input, signal, viewChild } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { FieldControl } from '../params-form';

/**
 * A list of texts as removable tags. Enter or leaving the input makes a tag of the typed text; the
 * control has it as its last item from the first character, so leaving the page (which does not blur
 * the input) asks about it. Text is taken as typed (no trimming); duplicates are allowed
 * (`command.argv`).
 */
@Component({
  selector: 'app-list-field',
  imports: [MatButton, MatFormField, MatLabel, MatHint, MatInput],
  template: `
    <mat-form-field subscriptSizing="dynamic">
      <mat-label>{{ label() }}</mat-label>
      <input
        matInput
        #entry
        [required]="required()"
        [attr.aria-describedby]="describedBy()"
        (input)="write(entry.value)"
        (keydown.enter)="$event.preventDefault(); add(entry)"
        (blur)="add(entry); control().markAsTouched()"
        data-testid="list-input"
      />
      <mat-hint>Press Enter to add an item.</mat-hint>
    </mat-form-field>
    @if (items().length) {
      <ul [attr.aria-label]="label()">
        @for (item of items(); track $index) {
          <li data-testid="list-item">
            <span class="text">{{ item || '(empty)' }}</span>
            <button
              mat-button
              type="button"
              [attr.aria-label]="'Remove ' + item"
              (click)="remove($index)"
              data-testid="list-remove"
            >
              ×
            </button>
          </li>
        }
      </ul>
    }
  `,
  styles: `
    mat-form-field {
      width: 100%;
    }
    ul {
      display: flex;
      flex-wrap: wrap;
      gap: 4px 8px;
      margin: 8px 0 0;
      padding: 0;
      list-style: none;
    }
    li {
      display: flex;
      align-items: center;
      max-width: 100%;
      padding-left: 12px;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 8px;
    }
    .text {
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }
    button {
      min-width: 32px;
      padding: 0 8px;
    }
  `,
})
export class ListField {
  readonly control = input.required<FieldControl>();
  readonly label = input.required<string>();
  readonly required = input(false);
  readonly describedBy = input<string>();

  private readonly entry = viewChild.required<ElementRef<HTMLInputElement>>('entry');
  private readonly value = signal<string[]>([]);
  /** The last item of the control is still being typed. */
  private readonly pending = signal(false);

  protected readonly items = computed(() =>
    this.pending() ? this.value().slice(0, -1) : this.value(),
  );

  constructor() {
    effect((onCleanup) => {
      const control = this.control();
      this.value.set(control.value as string[]);
      const changes = control.valueChanges.subscribe((value) => this.value.set(value as string[]));
      onCleanup(() => {
        changes.unsubscribe();
        // The typed text belongs to the control that was left.
        this.pending.set(false);
        this.entry().nativeElement.value = '';
      });
    });
  }

  protected write(text: string): void {
    const items = this.items();
    const pending = text.trim() !== '';
    if (pending || this.pending()) {
      this.pending.set(pending);
      this.control().setValue(pending ? [...items, text] : items);
    }
  }

  protected add(entry: HTMLInputElement): void {
    this.write(entry.value);
    this.pending.set(false);
    entry.value = '';
  }

  protected remove(index: number): void {
    this.control().setValue(this.value().filter((_, i) => i !== index));
  }
}
