import { inject, Injectable } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';

/** Short messages for the user (snackbar). */
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly snackBar = inject(MatSnackBar);

  info(message: string): void {
    this.snackBar.open(message, 'Close', { duration: 5000 });
  }

  error(message: string): void {
    this.snackBar.open(message, 'Close', { duration: 8000 });
  }
}
