import { Component, computed, input } from '@angular/core';
import { parseMarkup } from './parse-markup';

/**
 * Shows a description from the module catalog. Tokens are rendered with interpolation only (no
 * `innerHTML`), so HTML in a description is text by construction (frontend.md §6).
 */
@Component({
  selector: 'app-ansible-markup',
  template: `@for (token of tokens(); track $index) {
    @switch (token.type) {
      @case ('code') {
        <code>{{ token.text }}</code>
      }
      @case ('italic') {
        <em>{{ token.text }}</em>
      }
      @case ('bold') {
        <strong>{{ token.text }}</strong>
      }
      @case ('link') {
        <a [href]="token.href" target="_blank" rel="noopener">{{ token.text }}</a>
      }
      @default {
        <span>{{ token.text }}</span>
      }
    }
  }`,
  styles: `
    a {
      color: var(--mat-sys-primary);
    }
  `,
})
export class AnsibleMarkup {
  readonly text = input.required<string>();
  protected readonly tokens = computed(() => parseMarkup(this.text()));
}
