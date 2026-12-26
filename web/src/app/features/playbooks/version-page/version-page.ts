import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Router, RouterLink } from '@angular/router';
import { finalize, from, map, Subscription, switchMap } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { PlaybookTask } from '../../../api/generated/models/playbook-task';
import { PlaybookVersion } from '../../../api/generated/models/playbook-version';
import { ValidationState } from '../../../api/generated/models/validation-state';
import { VersionAction } from '../../../api/generated/models/version-action';
import { DraftDiscard } from '../../../shared/draft-discard/draft-discard';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { VersionYamlFile, VersionYamlService } from '../../../shared/version-yaml/version-yaml';
import { YamlViewer } from '../../../shared/yaml-viewer/yaml-viewer';

interface LoadedYaml {
  file: VersionYamlFile;
  text: string;
}

/**
 * `/versions/:id` (read-only): tasks, YAML, validation state, review. No validation runs list
 * (F4, D-15). YAML rules (frontend.md §5, D-15): Draft/InReview/Rejected load it automatically;
 * an Approved version loads it only after "Show YAML", which is an audited download. For submitted
 * (immutable) versions the loaded response is kept, so a later Download saves it without a second
 * request; a Draft always fetches again.
 */
@Component({
  selector: 'app-version-page',
  imports: [RouterLink, DatePipe, MatButton, MatIcon, StatusChip, YamlViewer],
  templateUrl: './version-page.html',
  styleUrl: './version-page.scss',
})
export class VersionPage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly draftDiscard = inject(DraftDiscard);
  private readonly yamlService = inject(VersionYamlService);

  /** Route parameter `:id`. */
  readonly id = input.required<string>();

  protected readonly version = signal<PlaybookVersion | null>(null);
  protected readonly yaml = signal<LoadedYaml | null>(null);
  protected readonly yamlLoading = signal(false);
  protected readonly yamlFailed = signal(false);
  protected readonly downloading = signal(false);
  protected readonly discarding = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly validationLabels: Record<ValidationState['status'], string> = {
    NotRun: 'Not run',
    Passed: 'Passed',
    Failed: 'Failed',
    Outdated: 'Outdated',
  };
  private versionRequest: Subscription | null = null;
  private yamlRequest: Subscription | null = null;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    this.destroyRef.onDestroy(() => {
      this.versionRequest?.unsubscribe();
      this.yamlRequest?.unsubscribe();
    });
  }

  protected retry(): void {
    this.load(this.id());
  }

  protected can(action: VersionAction): boolean {
    return this.version()?.allowedActions.includes(action) ?? false;
  }

  protected canDownload(): boolean {
    return this.can('Download');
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

  /** Approved: explicit "Show YAML" (counts as a download). */
  protected showYaml(): void {
    const version = this.version();
    if (version && this.canDownload()) {
      this.loadYaml(version);
    }
  }

  protected download(): void {
    const version = this.version();
    const loaded = this.yaml();
    if (!version) {
      return;
    }
    if (loaded && version.status !== 'Draft') {
      // A submitted version is immutable and its YAML is already loaded (for Approved via
      // "Show YAML", already audited): save it without a new request – one user action, one
      // `version.downloaded`. A Draft may have changed since the page loaded: fetch again.
      this.yamlService.save(loaded.file);
      return;
    }
    this.downloading.set(true);
    this.yamlService
      .download(version.id, version.versionNumber)
      .pipe(finalize(() => this.downloading.set(false)))
      .subscribe();
  }

  protected params(task: PlaybookTask): { key: string; value: string }[] {
    return Object.entries(task.params).map(([key, value]) => ({
      key,
      value: typeof value === 'string' ? value : JSON.stringify(value),
    }));
  }

  protected tristate(value: boolean | null | undefined, unset: string): string {
    return value === true ? 'yes' : value === false ? 'no' : unset;
  }

  private load(id: string): void {
    // A late response of an earlier id must not overwrite this one.
    this.versionRequest?.unsubscribe();
    this.yamlRequest?.unsubscribe();
    this.version.set(null);
    this.yaml.set(null);
    this.yamlFailed.set(false);
    this.loadFailed.set(false);
    // Main resource of the route: a 404 opens the not-found page (error interceptor);
    // any other error is shown here with a Retry (the interceptor shows the message).
    this.versionRequest = getVersion(this.http, this.config.rootUrl, { versionId: id }).subscribe({
      next: (r) => {
        this.version.set(r.body);
        // The YAML comes from downloadVersionYaml, so it follows `Download` in allowedActions.
        // Status decides only *when* it loads (D-15): Draft, InReview, Rejected – automatically
        // (no audit event); Approved – after "Show YAML" (audited download).
        if (this.canDownload() && r.body.status !== 'Approved') {
          this.loadYaml(r.body);
        }
      },
      error: () => this.loadFailed.set(true),
    });
  }

  private loadYaml(version: PlaybookVersion): void {
    this.yamlRequest?.unsubscribe();
    this.yamlLoading.set(true);
    this.yamlFailed.set(false);
    this.yamlRequest = this.yamlService
      .fetch(version.id, version.versionNumber)
      .pipe(
        switchMap((file) => from(file.blob.text()).pipe(map((text) => ({ file, text })))),
        finalize(() => this.yamlLoading.set(false)),
      )
      .subscribe({
        next: (loaded) => this.yaml.set(loaded),
        error: (err: unknown) => {
          this.yamlFailed.set(true);
          this.yamlService.notifyIfNotFound(err);
        },
      });
  }
}
