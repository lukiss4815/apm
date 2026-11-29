import { Component, input } from '@angular/core';

/** Stand-in for screens of later stages; the title comes from the route `data`. */
@Component({
  selector: 'app-placeholder-page',
  template: `
    <h1>{{ title() }}</h1>
    <p>Coming in a later stage.</p>
  `,
})
export class PlaceholderPage {
  readonly title = input('');
}
