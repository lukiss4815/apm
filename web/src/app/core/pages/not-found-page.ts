import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-not-found-page',
  imports: [RouterLink],
  template: `
    <h1>Not found</h1>
    <p>The page or resource does not exist.</p>
    <a routerLink="/playbooks">Back to playbooks</a>
  `,
})
export class NotFoundPage {}
