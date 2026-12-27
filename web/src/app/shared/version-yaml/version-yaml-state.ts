import { DestroyRef, inject, Injectable, signal } from '@angular/core';
import { finalize, from, map, Subscription, switchMap } from 'rxjs';
import { PlaybookVersion } from '../../api/generated/models/playbook-version';
import { VersionYamlFile, VersionYamlService } from './version-yaml';

interface LoadedYaml {
  file: VersionYamlFile;
  text: string;
}

/**
 * The YAML of the version that a read-only page shows (frontend.md §5, D-15). Provided by the page
 * and used by `VersionDetails`. `open()` is the only place that loads it without a click of the
 * user, and never for an Approved version: that would write `version.downloaded`.
 */
@Injectable()
export class VersionYamlState {
  private readonly service = inject(VersionYamlService);

  readonly loaded = signal<LoadedYaml | null>(null);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly downloading = signal(false);
  /** See `pause()`. */
  readonly paused = signal(false);

  private version: PlaybookVersion | null = null;
  private request: Subscription | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.request?.unsubscribe());
  }

  /**
   * Call it for every answer of `getVersion`, also when the same version is read again: it may have
   * been approved meanwhile. The copy of the earlier state is dropped, so a download of the
   * Approved version is always recorded.
   */
  open(version: PlaybookVersion): void {
    this.close();
    this.version = version;
    // The YAML comes from downloadVersionYaml, so it follows `Download` in allowedActions. The
    // status decides only *when* it loads: Draft, InReview, Rejected – automatically (no audit
    // event); Approved – after "Show YAML" (audited download).
    if (version.allowedActions.includes('Download') && version.status !== 'Approved') {
      this.load();
    }
  }

  close(): void {
    this.request?.unsubscribe();
    this.paused.set(false);
    this.version = null;
    this.loaded.set(null);
    this.failed.set(false);
  }

  /**
   * While a decision about the version is sent or its result is unknown, the version may already be
   * Approved, and any request would be recorded as a download. Stops a running request and refuses
   * new ones until `resume()` or `open()`; what is already loaded stays.
   */
  pause(): void {
    this.request?.unsubscribe();
    this.paused.set(true);
  }

  resume(): void {
    this.paused.set(false);
  }

  /** "Show YAML" of an Approved version (counts as a download), or another try after an error. */
  load(): void {
    const version = this.version;
    if (this.paused() || !version?.allowedActions.includes('Download')) {
      return;
    }
    this.request?.unsubscribe();
    this.loading.set(true);
    this.failed.set(false);
    this.request = this.service
      .fetch(version.id, version.versionNumber)
      .pipe(
        switchMap((file) => from(file.blob.text()).pipe(map((text) => ({ file, text })))),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (loaded) => this.loaded.set(loaded),
        error: (err: unknown) => {
          this.failed.set(true);
          this.service.notifyIfNotFound(err);
        },
      });
  }

  download(): void {
    const version = this.version;
    const loaded = this.loaded();
    if (!version) {
      return;
    }
    if (loaded && version.status !== 'Draft') {
      // A submitted version is immutable and its YAML is already loaded (for Approved via
      // "Show YAML", already audited): save it without a new request – one user action, one
      // `version.downloaded`. A Draft may have changed since the page loaded: fetch again.
      this.service.save(loaded.file);
      return;
    }
    this.downloading.set(true);
    this.service
      .download(version.id, version.versionNumber)
      .pipe(finalize(() => this.downloading.set(false)))
      .subscribe();
  }
}
