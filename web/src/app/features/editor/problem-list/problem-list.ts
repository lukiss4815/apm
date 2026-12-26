import { Component, input, output } from '@angular/core';

export interface ProblemEntry {
  taskKey: string | null;
  text: string;
}

/** Messages of the server; an entry of a task selects that task. */
@Component({
  selector: 'app-problem-list',
  template: `
    <ul>
      @for (problem of problems(); track $index) {
        <li data-testid="problem">
          @if (problem.taskKey; as key) {
            <button type="button" (click)="taskSelected.emit(key)">{{ problem.text }}</button>
          } @else {
            {{ problem.text }}
          }
        </li>
      }
    </ul>
  `,
  styles: `
    ul {
      margin: 8px 0;
      padding-left: 20px;
      overflow-wrap: anywhere;
    }
    button {
      padding: 0;
      border: 0;
      background: none;
      color: inherit;
      font: inherit;
      text-align: left;
      text-decoration: underline;
      cursor: pointer;
    }
  `,
})
export class ProblemList {
  readonly problems = input.required<ProblemEntry[]>();
  readonly taskSelected = output<string>();
}
