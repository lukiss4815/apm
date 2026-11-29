import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-forbidden-page',
  imports: [RouterLink],
  template: `
    <h1>Not allowed</h1>
    <p>You are not allowed to open this page.</p>
    <a routerLink="/playbooks">Back to playbooks</a>
  `,
})
export class ForbiddenPage {}
