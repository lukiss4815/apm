import { CanDeactivateFn } from '@angular/router';
import type { EditorPage } from './editor-page/editor-page';

/** Asks before leaving the editor with unsaved changes (frontend.md §6); no permission checks. */
export const unsavedChangesGuard: CanDeactivateFn<EditorPage> = (editor) => editor.canLeave();
