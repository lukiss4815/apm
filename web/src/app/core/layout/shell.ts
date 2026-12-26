import { Component, inject, OnInit } from '@angular/core';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatMenu, MatMenuItem, MatMenuTrigger } from '@angular/material/menu';
import { MatToolbar } from '@angular/material/toolbar';
import {
  NavigationCancel,
  NavigationCancellationCode,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { AuthService } from '../auth/auth.service';
import { CurrentUserService } from '../auth/current-user.service';

/** Application frame: toolbar with navigation (by `/me` roles), user name and logout. */
@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatToolbar,
    MatButton,
    MatAnchor,
    MatIcon,
    MatMenu,
    MatMenuItem,
    MatMenuTrigger,
  ],
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class Shell implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly currentUser = inject(CurrentUserService);

  ngOnInit(): void {
    // Errors are handled by the error interceptor.
    this.currentUser.load().subscribe({ error: () => undefined });
  }

  /**
   * Leaves the current page first, so the editor can ask about unsaved changes: the logout redirect
   * itself runs no guard, and the tokens are cleared even if the user cancels it in the browser
   * prompt. Only a guard that refused the navigation ("stay") stops the logout. The result of
   * `navigateByUrl` cannot tell: it is also `false` for a skipped navigation to the same URL.
   */
  protected async logout(): Promise<void> {
    let stay = false;
    const events = this.router.events.subscribe((event) => {
      if (event instanceof NavigationCancel) {
        stay = event.code === NavigationCancellationCode.GuardRejected;
      }
    });
    try {
      await this.router.navigateByUrl('/playbooks');
    } catch {
      // A failed navigation (e.g. a chunk that cannot be loaded) must not prevent the logout.
    } finally {
      events.unsubscribe();
    }
    if (!stay) {
      this.auth.logout();
    }
  }
}
