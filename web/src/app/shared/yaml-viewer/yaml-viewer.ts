import { Component, input, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';

/**
 * Read-only YAML display (monospace) with a copy button. The text is bound by interpolation
 * only – never as HTML. YAML always comes from the API (frontend.md §1).
 */
@Component({
  selector: 'app-yaml-viewer',
  imports: [MatButton, MatIcon],
  template: `
    <div class="bar">
      <button mat-button type="button" (click)="copy()" data-testid="yaml-copy">
        <mat-icon>content_copy</mat-icon>
        {{ copied() ? 'Copied' : 'Copy' }}
      </button>
    </div>
    <pre class="yaml" data-testid="yaml-text">{{ yaml() }}</pre>
  `,
  styles: `
    :host {
      display: block;
    }
    .bar {
      display: flex;
      justify-content: flex-end;
    }
    .yaml {
      margin: 0;
      padding: 12px;
      overflow: auto;
      max-height: 60vh;
      font-family: 'Roboto Mono', ui-monospace, monospace;
      font-size: 13px;
      white-space: pre;
      background: var(--mat-sys-surface-container);
      border-radius: 4px;
    }
  `,
})
export class YamlViewer {
  readonly yaml = input.required<string>();
  protected readonly copied = signal(false);

  protected copy(): void {
    void navigator.clipboard?.writeText(this.yaml()).then(() => {
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), 2000);
    });
  }
}
