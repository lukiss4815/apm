import { HttpClient, HttpContext, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, EMPTY, map, Observable } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { downloadVersionYaml } from '../../api/generated/fn/versions/download-version-yaml';
import { SKIP_NOT_FOUND_PAGE } from '../../core/http/error.interceptor';
import { NotificationService } from '../../core/http/notification.service';

/** A loaded YAML response: the bytes as returned and the file name to save them under. */
export interface VersionYamlFile {
  blob: Blob;
  fileName: string;
}

/**
 * File name from `Content-Disposition` (`filename*=UTF-8''…` or `filename="…"`), reduced to a
 * plain file name; `playbook-v<n>.yml` when the header is missing or unusable (frontend.md §5).
 */
export function fileNameFromContentDisposition(
  header: string | null | undefined,
  versionNumber: number,
): string {
  const fallback = `playbook-v${versionNumber}.yml`;
  if (!header) {
    return fallback;
  }
  let name: string | null = null;
  const extended = /filename\*\s*=\s*UTF-8''([^;]+)/i.exec(header);
  if (extended) {
    try {
      name = decodeURIComponent(extended[1].trim());
    } catch {
      name = null;
    }
  }
  if (name === null) {
    const plain = /filename\s*=\s*(?:"([^"]*)"|([^;]+))/i.exec(header);
    name = plain ? (plain[1] ?? plain[2]).trim() : null;
  }
  // No paths, no control characters.
  const cleaned = name
    ?.split(/[/\\]/)
    .pop()
    ?.split('')
    .filter((ch) => ch.charCodeAt(0) > 0x1f && ch.charCodeAt(0) !== 0x7f)
    .join('')
    .trim();
  return cleaned && cleaned !== '.' && cleaned !== '..' ? cleaned : fallback;
}

/**
 * The YAML of a version from `downloadVersionYaml` (frontend.md §5 "Downloads"). The body is a
 * `Blob` although the generated type says `string`. The request opts out of the not-found page:
 * callers handle a 404 themselves. Downloading an Approved version writes `version.downloaded`
 * on the server, so every call of `fetch` for an Approved version is one audited download.
 */
@Injectable({ providedIn: 'root' })
export class VersionYamlService {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly notifications = inject(NotificationService);

  fetch(versionId: string, versionNumber: number): Observable<VersionYamlFile> {
    return downloadVersionYaml(
      this.http,
      this.config.rootUrl,
      { versionId },
      new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
    ).pipe(
      map((response) => ({
        blob: response.body as unknown as Blob,
        fileName: fileNameFromContentDisposition(
          response.headers.get('Content-Disposition'),
          versionNumber,
        ),
      })),
    );
  }

  /**
   * Fetches and saves the file. A 404 (the version is gone) gets its own message; other errors
   * were already shown by the error interceptor. Completes in every case.
   */
  download(versionId: string, versionNumber: number): Observable<void> {
    return this.fetch(versionId, versionNumber).pipe(
      map((file) => this.save(file)),
      catchError((err: unknown) => {
        this.notifyIfNotFound(err);
        return EMPTY;
      }),
    );
  }

  /** Message for a 404 of a YAML request (the request opts out of the not-found page). */
  notifyIfNotFound(err: unknown): void {
    if (err instanceof HttpErrorResponse && err.status === 404) {
      this.notifications.error('The version no longer exists.');
    }
  }

  /** Lets the browser save an already loaded response (no further request). */
  save(file: VersionYamlFile): void {
    const url = URL.createObjectURL(file.blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = file.fileName;
    link.rel = 'noopener';
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }
}
