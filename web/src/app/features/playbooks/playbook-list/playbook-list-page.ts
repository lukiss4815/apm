import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { MatButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormField, MatLabel } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInput } from '@angular/material/input';
import { MatPaginator, PageEvent } from '@angular/material/paginator';
import { MatOption, MatSelect } from '@angular/material/select';
import { MatSlideToggle } from '@angular/material/slide-toggle';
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
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, debounceTime, EMPTY, map, switchMap, tap } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listPlaybooks } from '../../../api/generated/fn/playbooks/list-playbooks';
import { Playbook } from '../../../api/generated/models/playbook';
import { PlaybookPage } from '../../../api/generated/models/playbook-page';
import { VersionStatus } from '../../../api/generated/models/version-status';
import { CurrentUserService } from '../../../core/auth/current-user.service';
import { StatusChip } from '../../../shared/status-chip/status-chip';
import { NewPlaybookDialog } from '../new-playbook-dialog/new-playbook-dialog';
import {
  DEFAULT_QUERY,
  ListQuery,
  parseListQuery,
  PlaybookSort,
  SEARCH_MAX_LENGTH,
  SORTS,
  toApiParams,
  toQueryParams,
  VERSION_STATUSES,
} from './list-query';

const SORT_LABELS: Record<PlaybookSort, string> = {
  updatedAt_desc: 'Last updated (newest first)',
  updatedAt_asc: 'Last updated (oldest first)',
  name_asc: 'Name (A–Z)',
  name_desc: 'Name (Z–A)',
};

/** `/playbooks`: server-side search, status filter, sort and paging; state in the URL. */
@Component({
  selector: 'app-playbook-list-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    DatePipe,
    MatButton,
    MatIcon,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
    MatSlideToggle,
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
    StatusChip,
  ],
  templateUrl: './playbook-list-page.html',
  styleUrl: './playbook-list-page.scss',
})
export class PlaybookListPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly currentUser = inject(CurrentUserService);

  protected readonly statuses = VERSION_STATUSES;
  protected readonly sorts = SORTS;
  protected readonly sortLabels = SORT_LABELS;
  protected readonly searchMaxLength = SEARCH_MAX_LENGTH;
  protected readonly columns = ['name', 'latest', 'approved', 'owner', 'groups', 'updated'];

  protected readonly query = signal<ListQuery>(DEFAULT_QUERY);
  protected readonly result = signal<PlaybookPage | null>(null);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);

  protected readonly searchControl = new FormControl('', { nonNullable: true });

  ngOnInit(): void {
    this.route.queryParamMap
      .pipe(
        map(parseListQuery),
        tap((query) => {
          this.query.set(query);
          if (this.searchControl.value !== query.search) {
            this.searchControl.setValue(query.search, { emitEvent: false });
          }
          this.loading.set(true);
          this.failed.set(false);
        }),
        switchMap((query) =>
          listPlaybooks(this.http, this.config.rootUrl, toApiParams(query)).pipe(
            // Errors are shown by the error interceptor.
            catchError(() => {
              this.failed.set(true);
              this.loading.set(false);
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((response) => {
        const page = response.body;
        this.result.set(page);
        this.loading.set(false);
        this.leaveOutOfRangePage(page);
      });

    // No distinctUntilChanged: the URL can reset the search without the box emitting
    // (setValue with emitEvent: false), so compare with the current state instead.
    this.searchControl.valueChanges
      .pipe(
        debounceTime(300),
        map((value) => value.slice(0, SEARCH_MAX_LENGTH)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((search) => {
        if (search !== this.query().search) {
          this.update({ search, page: 1 });
        }
      });
  }

  protected onStatus(status: VersionStatus | null): void {
    this.update({ status, page: 1 });
  }

  protected onIncludeArchived(includeArchived: boolean): void {
    this.update({ includeArchived, page: 1 });
  }

  protected onSort(sort: PlaybookSort): void {
    this.update({ sort, page: 1 });
  }

  protected onPage(event: PageEvent): void {
    const pageSizeChanged = event.pageSize !== this.query().pageSize;
    this.update({
      page: pageSizeChanged ? 1 : event.pageIndex + 1,
      pageSize: event.pageSize,
    });
  }

  protected newPlaybook(): void {
    this.dialog
      .open<NewPlaybookDialog, unknown, Playbook>(NewPlaybookDialog, { width: '560px' })
      .afterClosed()
      .subscribe((created) => {
        if (created) {
          void this.router.navigate(['/playbooks', created.id]);
        }
      });
  }

  /**
   * An out-of-range page (e.g. an old bookmark after the list shrank) returns no items although
   * playbooks exist: go to the last page, replacing the URL so Back does not return to it.
   */
  private leaveOutOfRangePage(page: PlaybookPage): void {
    if (page.items.length > 0 || page.totalCount === 0 || page.page <= 1) {
      return;
    }
    const lastPage = Math.max(1, Math.ceil(page.totalCount / page.pageSize));
    if (lastPage < page.page) {
      this.update({ page: lastPage }, true);
    }
  }

  private update(patch: Partial<ListQuery>, replaceUrl = false): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: toQueryParams(patch),
      queryParamsHandling: 'merge',
      replaceUrl,
    });
  }
}
