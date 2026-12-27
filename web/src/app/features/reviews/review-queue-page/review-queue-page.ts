import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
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
import { RouterLink } from '@angular/router';
import { finalize, Subscription } from 'rxjs';
import { ApiConfiguration } from '../../../api/generated/api-configuration';
import { listPendingReviews } from '../../../api/generated/fn/reviews/list-pending-reviews';
import { PendingReview } from '../../../api/generated/models/pending-review';
import { statusOf } from '../../../core/http/request-result';

/**
 * `/reviews`: the versions that wait for the user's review, in the order of the API (oldest first,
 * without their own). There is no guard for the role: the 403 of the API is explained here.
 */
@Component({
  selector: 'app-review-queue-page',
  imports: [
    DatePipe,
    RouterLink,
    MatButton,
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
  templateUrl: './review-queue-page.html',
  styleUrl: './review-queue-page.scss',
})
export class ReviewQueuePage {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);

  protected readonly columns = ['playbook', 'version', 'author', 'groups', 'submitted'];
  protected readonly reviews = signal<PendingReview[] | null>(null);
  protected readonly loading = signal(false);
  protected readonly failure = signal<'forbidden' | 'failed' | null>(null);
  private request: Subscription | null = null;

  constructor() {
    this.load();
    inject(DestroyRef).onDestroy(() => this.request?.unsubscribe());
  }

  protected load(): void {
    this.request?.unsubscribe();
    this.loading.set(true);
    this.failure.set(null);
    this.request = listPendingReviews(this.http, this.config.rootUrl)
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (r) => this.reviews.set(r.body),
        error: (err: unknown) => {
          this.reviews.set(null);
          this.failure.set(statusOf(err) === 403 ? 'forbidden' : 'failed');
        },
      });
  }
}
