import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Router, RouterLink } from '@angular/router';
import { finalize, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { VersionAction } from '../../../api/generated/models/version-action';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { DraftDiscard } from '../../../shared/draft-discard/draft-discard';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { VersionDetails } from '../../../shared/version-details/version-details';
import { VersionYamlState } from '../../../shared/version-yaml/version-yaml-state';

/**
 * `/versions/:id` (read-only): the content of a version, its download and its other actions. When
 * the YAML is loaded is decided by `VersionYamlState` (frontend.md §5, D-15).
 */
@Component({
  selector: 'app-version-page',
  imports: [RouterLink, MatAnchor, MatButton, MatIcon, StatusChip, VersionDetails],
  providers: [VersionYamlState],
  templateUrl: './version-page.html',
  styleUrl: './version-page.scss',
})
export class VersionPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly draftDiscard = inject(DraftDiscard);
  protected readonly yaml = inject(VersionYamlState);
  /** Only for the link to the admin screen (navigation, frontend.md §1). */
  protected readonly currentUser = inject(CurrentUserService);

  /** Route parameter `:id`. */
  readonly id = input.required<string>();

  protected readonly version = signal<PlaybookVersion | null>(null);
  protected readonly discarding = signal(false);
  protected readonly loadFailed = signal(false);
  private versionRequest: Subscription | null = null;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    this.destroyRef.onDestroy(() => this.versionRequest?.unsubscribe());
  }

  protected retry(): void {
    this.load(this.id());
  }

  protected can(action: VersionAction): boolean {
    return this.version()?.allowedActions.includes(action) ?? false;
  }

  /** Also for an Admin who is not the author: `Delete` without `Edit` (frontend.md §5). */
  protected discard(): void {
    const version = this.version();
    if (!version) {
      return;
    }
    // The user may have gone to another page or version while the dialog or the request was open.
    const isShown = () => !this.destroyRef.destroyed && this.version()?.id === version.id;
    this.draftDiscard.confirm(version).subscribe((confirmed) => {
      if (!confirmed || !isShown()) {
        return;
      }
      this.discarding.set(true);
      this.draftDiscard
        .delete(version.id)
        .pipe(finalize(() => this.discarding.set(false)))
        .subscribe({
          // Back must not return to the deleted draft.
          next: () => {
            if (isShown()) {
              void this.router.navigate(['/playbooks', version.playbookId], { replaceUrl: true });
            }
          },
          // Shown by the interceptor; allowedActions may have changed.
          error: () => {
            if (isShown()) {
              this.load(version.id);
            }
          },
        });
    });
  }

  private load(id: string): void {
    // A late response of an earlier id must not overwrite this one.
    this.versionRequest?.unsubscribe();
    this.version.set(null);
    this.yaml.close();
    this.loadFailed.set(false);
    // Main resource of the route: a 404 opens the not-found page (error interceptor);
    // any other error is shown here with a Retry (the interceptor shows the message).
    this.versionRequest = getVersion(this.http, this.config.rootUrl, { versionId: id }).subscribe({
      next: (r) => {
        this.version.set(r.body);
        this.yaml.open(r.body);
      },
      error: () => this.loadFailed.set(true),
    });
  }
}
