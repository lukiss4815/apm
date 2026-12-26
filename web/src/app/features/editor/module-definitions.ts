import { HttpClient, HttpContext } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, map, Observable, shareReplay, throwError } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { getModule } from '../../api/generated/fn/modules/get-module';
import { ModuleDefinition } from '../../api/generated/models/module-definition';
import { SKIP_NOT_FOUND_PAGE } from '../../core/http/error.interceptor';

/** `GET /modules/{fqcn}`, one request per FQCN. Provided by the editor page and lives with it. */
@Injectable()
export class ModuleDefinitions {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly cache = new Map<string, Observable<ModuleDefinition>>();

  get(fqcn: string): Observable<ModuleDefinition> {
    let definition = this.cache.get(fqcn);
    if (!definition) {
      definition = getModule(
        this.http,
        this.config.rootUrl,
        { fqcn },
        new HttpContext().set(SKIP_NOT_FOUND_PAGE, true),
      ).pipe(
        map((r) => r.body),
        catchError((err: unknown) => {
          this.cache.delete(fqcn); // the next call (Retry) asks again
          return throwError(() => err);
        }),
        shareReplay(1),
      );
      this.cache.set(fqcn, definition);
    }
    return definition;
  }
}
