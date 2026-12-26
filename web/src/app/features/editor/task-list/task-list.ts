import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList } from '@angular/cdk/drag-drop';
import {
  afterNextRender,
  Component,
  ElementRef,
  inject,
  Injector,
  input,
  output,
} from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';

export interface TaskRow {
  key: string;
  name: string;
  moduleFqcn: string;
  /** Number of messages of the server about this task. */
  problems: number;
}

export interface TaskMove {
  from: number;
  to: number;
}

/** Left panel: order, selection, add and remove. The parent owns the form and applies changes. */
@Component({
  selector: 'app-task-list',
  imports: [CdkDropList, CdkDrag, CdkDragHandle, MatButton, MatIcon],
  templateUrl: './task-list.html',
  styleUrl: './task-list.scss',
})
export class TaskList {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly tasks = input.required<TaskRow[]>();
  readonly selectedKey = input<string | null>(null);

  readonly taskSelected = output<string>();
  readonly taskMoved = output<TaskMove>();
  readonly taskRemoved = output<string>();
  readonly addRequested = output();

  protected drop(event: CdkDragDrop<unknown>): void {
    if (event.previousIndex !== event.currentIndex) {
      this.taskMoved.emit({ from: event.previousIndex, to: event.currentIndex });
    }
  }

  protected moveBy(key: string, from: number, action: 'up' | 'down'): void {
    this.taskMoved.emit({ from, to: action === 'up' ? from - 1 : from + 1 });
    // Moving the row in the DOM drops the focus. Give it back, so the button can be pressed again;
    // at the end of the list that button is disabled and the opposite one takes the focus.
    const opposite = action === 'up' ? 'down' : 'up';
    this.focusAfterRender(
      `[data-key="${key}"] [data-action="${action}"]:enabled`,
      `[data-key="${key}"] [data-action="${opposite}"]:enabled`,
    );
  }

  /** Focuses a task, or "Add task" when there is none (after a dialog changed the list). */
  focusTask(key: string | null): void {
    this.focusAfterRender(
      key === null ? '[data-action="add"]' : `[data-key="${key}"] [data-action="select"]`,
    );
  }

  private focusAfterRender(...selectors: string[]): void {
    afterNextRender(
      () => {
        for (const selector of selectors) {
          const element = this.host.nativeElement.querySelector<HTMLElement>(selector);
          if (element) {
            element.focus();
            return;
          }
        }
      },
      { injector: this.injector },
    );
  }
}
