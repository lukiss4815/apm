import { Routes } from '@angular/router';
import { EditorPage } from './editor-page/editor-page';
import { unsavedChangesGuard } from './unsaved-changes.guard';

/** Children of `/versions/:id/edit`; the empty path inherits the `:id` parameter. */
export const editorRoutes: Routes = [
  { path: '', component: EditorPage, canDeactivate: [unsavedChangesGuard] },
];
