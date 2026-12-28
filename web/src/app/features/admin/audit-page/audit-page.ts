import { DatePipe } from '@angular/common';
import { HttpClient, HttpContext } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButton } from '@angular/material/button';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { MatPaginator, PageEvent } from '@angular/material/paginator';
import { MatOption, MatSelect } from '@angular/material/select';
import {
  MatCell,
  MatCellDef,
  MatColumnDef,
  MatHeaderCell,
  MatHeaderCellDef,
  MatHeaderRow,
  MatHeaderRowDef,
  MatRow,
  MatRowDef,
  MatTable,
} from '@angular/material/table';
import { ActivatedRoute, Params, Router, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, combineLatest, EMPTY, map, switchMap, tap } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listAuditEvents } from '../../../api/generated/fn/audit/list-audit-events';
import { getPlaybook } from '../../../api/generated/fn/playbooks/get-playbook';
import { getVersion } from '../../../api/generated/fn/versions/get-version';
import { AuditEventPage } from '../../../api/generated/models/audit-event-page';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { SKIP_ERROR_NOTIFICATION, SKIP_NOT_FOUND_PAGE } from '../../../core/http/error.interceptor';
import { statusOf } from '../../../core/http/request-result';
import { applyServerErrors } from '../../../shared/form-validators/server-errors';
import { lastPageInstead, nextPaging } from '../../../shared/paging/paging';
import {
  AUDIT_ACTIONS,
  AuditQuery,
  DEFAULT_AUDIT_QUERY,
  detailsOf,
  instantToLocal,
  localToInstant,
  parseAuditQuery,
  subjectsOf,
  toAuditApiParams,
  toAuditQueryParams,
} from './audit-query';

/** `/admin/audit`: the whole audit log; filters and page live only in the URL (frontend.md §5). */
@Component({
  selector: 'app-audit-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    DatePipe,
    MatButton,
    MatFormField,
    MatLabel,
    MatHint,
    MatError,
    MatInput,
    MatSelect,
    MatOption,
    MatPaginator,
    MatTable,
    MatColumnDef,
    MatHeaderCell,
    MatHeaderCellDef,
    MatCell,
    MatCellDef,
    MatHeaderRow,
    MatHeaderRowDef,
    MatRow,
    MatRowDef,
  ],
  templateUrl: './audit-page.html',
  styleUrls: ['../admin-page.scss', './audit-page.scss'],
})
export class AuditPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly currentUser = inject(CurrentUserService);
  private readonly fromInput = viewChild<ElementRef<HTMLInputElement>>('fromInput');
  private readonly toInput = viewChild<ElementRef<HTMLInputElement>>('toInput');

  protected readonly actions = AUDIT_ACTIONS;
  protected readonly columns = ['time', 'actor', 'action', 'subject', 'details'];
  protected readonly timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  protected readonly query = signal<AuditQuery>(DEFAULT_AUDIT_QUERY);
  protected readonly result = signal<AuditEventPage | null>(null);
  protected readonly rows = computed(() =>
    (this.result()?.items ?? []).map((event) => ({
      event,
      subjects: subjectsOf(event, this.deletedVersions()),
      details: detailsOf(event),
    })),
  );
  protected readonly loading = signal(false);
  protected readonly failure = signal<'forbidden' | 'invalid' | 'failed' | null>(null);
  protected readonly otherErrors = signal<string[]>([]);

  /** Local time, applied with the button: a half-typed year is a valid date for the browser. */
  protected readonly dates = new FormGroup({
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });

  /** Names for the active filters, by id: events carry no names of playbooks and versions. */
  private readonly names = signal<Readonly<Record<string, string>>>({});
  /** Discarded drafts seen so far; the API does not say it in the older events of a draft. */
  private readonly deletedVersions = signal<ReadonlySet<string>>(new Set());
  private readonly requestedNames = new Set<string>();
  private readonly reload$ = new BehaviorSubject<void>(undefined);

  /** The filters by id; nobody types them, so they are shown with a name and a Remove button. */
  protected readonly activeFilters = computed(() => {
    const query = this.query();
    const names = this.names();
    const me = this.currentUser.me();
    const nameOf = (id: string) => names[id] ?? (me?.id === id ? me.displayName : id);
    return (
      [
        { key: 'playbookId', label: 'Playbook', id: query.playbookId },
        { key: 'versionId', label: 'Version', id: query.versionId },
        { key: 'actorId', label: 'Actor', id: query.actorId },
      ] as const
    ).flatMap(({ key, label, id }) => (id ? [{ key, label, text: nameOf(id) }] : []));
  });

  ngOnInit(): void {
    combineLatest([this.route.queryParamMap.pipe(map(parseAuditQuery)), this.reload$])
      .pipe(
        map(([query]) => query),
        tap((query) => this.show(query)),
        switchMap((query) =>
          listAuditEvents(this.http, this.config.rootUrl, toAuditApiParams(query)).pipe(
            catchError((err: unknown) => {
              this.failed(err);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ body: page }) => {
        this.loading.set(false);
        const lastPage = lastPageInstead(page);
        if (lastPage !== null) {
          // Back must not return to the page behind the last one.
          this.navigate({ page: lastPage }, true);
          return;
        }
        this.addDeleted(
          page.items.flatMap((e) =>
            e.action === 'version.draft_deleted' && e.versionId ? [e.versionId] : [],
          ),
        );
        this.result.set(page);
        this.addNames(
          page.items.flatMap(({ actor }) => (actor ? [[actor.id, actor.displayName]] : [])),
        );
      });
  }

  protected refresh(): void {
    this.reload$.next();
  }

  /** Another filter starts again at page 1. */
  protected update(patch: Partial<AuditQuery>): void {
    this.navigate({ ...patch, page: 1 });
  }

  protected remove(filter: 'playbookId' | 'versionId' | 'actorId'): void {
    this.update({ [filter]: null });
  }

  protected filterParams(patch: Partial<AuditQuery>): Params {
    return toAuditQueryParams({ ...patch, page: 1 });
  }

  protected clear(): void {
    this.dates.reset();
    this.navigate({ ...DEFAULT_AUDIT_QUERY, pageSize: this.query().pageSize });
  }

  protected onPage(event: PageEvent): void {
    this.navigate(nextPaging(this.query(), event));
  }

  protected applyDates(): void {
    const { from, to } = this.dates.controls;
    // Removes the errors of the last attempt.
    from.updateValueAndValidity();
    to.updateValueAndValidity();
    const query = this.query();
    const values = {
      from: this.readDate(from, this.fromInput(), query.from),
      to: this.readDate(to, this.toInput(), query.to),
    };
    if (values.from && values.to && Date.parse(values.from) > Date.parse(values.to)) {
      setError(to, '"To" must not be earlier than "From".');
    }
    if (this.dates.valid) {
      this.update(values);
    }
  }

  /** A date the user did not change keeps its exact instant (seconds, the repeated hour). */
  private readDate(
    control: FormControl<string>,
    input: ElementRef<HTMLInputElement> | undefined,
    current: string | null,
  ): string | null {
    // The browser reports a half-typed date as an empty value.
    const incomplete = input?.nativeElement.validity?.badInput ?? false;
    if (!control.value && !incomplete) {
      return null;
    }
    const value =
      control.value === instantToLocal(current) ? current : localToInstant(control.value);
    if (incomplete || value === null) {
      setError(control, 'Enter a complete date and time.');
      return null;
    }
    return value;
  }

  private show(query: AuditQuery): void {
    const previous = this.query();
    this.query.set(query);
    this.loading.set(true);
    this.failure.set(null);
    this.otherErrors.set([]);
    for (const key of ['from', 'to'] as const) {
      const control = this.dates.controls[key];
      // Keeps a date that was typed but not applied when only another filter has changed.
      if (query[key] !== previous[key]) {
        control.setValue(instantToLocal(query[key]));
      } else {
        control.updateValueAndValidity();
      }
    }
    this.loadNames(query);
  }

  private failed(err: unknown): void {
    this.loading.set(false);
    this.result.set(null);
    const messages = applyServerErrors(this.dates, err);
    if (messages) {
      this.otherErrors.set(messages);
      this.failure.set('invalid');
      return;
    }
    // Other errors are shown by the interceptor too.
    this.failure.set(statusOf(err) === 403 ? 'forbidden' : 'failed');
  }

  /** Reading a playbook or a version writes no audit event. Without an answer the id stays. */
  private loadNames({ playbookId, versionId }: AuditQuery): void {
    const context = new HttpContext()
      .set(SKIP_NOT_FOUND_PAGE, true)
      .set(SKIP_ERROR_NOTIFICATION, true);
    if (playbookId && !this.requestedNames.has(playbookId)) {
      this.requestedNames.add(playbookId);
      getPlaybook(this.http, this.config.rootUrl, { playbookId }, context)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: ({ body }) => this.addNames([[playbookId, body.name]]),
          error: () => this.requestedNames.delete(playbookId),
        });
    }
    if (versionId && !this.requestedNames.has(versionId)) {
      this.requestedNames.add(versionId);
      getVersion(this.http, this.config.rootUrl, { versionId }, context)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: ({ body }) =>
            this.addNames([[versionId, `v${body.versionNumber} of ${body.playbookName}`]]),
          error: (err: unknown) => {
            this.requestedNames.delete(versionId);
            if (statusOf(err) === 404) {
              this.addDeleted([versionId]);
            }
          },
        });
    }
  }

  private addDeleted(versionIds: string[]): void {
    if (versionIds.length) {
      this.deletedVersions.update((known) => new Set([...known, ...versionIds]));
    }
  }

  private addNames(entries: string[][]): void {
    if (entries.length) {
      this.names.update((names) => ({
        ...names,
        ...(Object.fromEntries(entries) as Record<string, string>),
      }));
    }
  }

  private navigate(patch: Partial<AuditQuery>, replaceUrl = false): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: toAuditQueryParams(patch),
      queryParamsHandling: 'merge',
      replaceUrl,
    });
  }
}

function setError(control: FormControl<string>, message: string): void {
  control.setErrors({ server: message });
  control.markAsTouched();
}
