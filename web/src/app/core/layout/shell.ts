import { Component, inject, OnInit } from '@angular/core';
import { MatAnchor, MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatMenu, MatMenuItem, MatMenuTrigger } from '@angular/material/menu';
import { MatToolbar } from '@angular/material/toolbar';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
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
  protected readonly currentUser = inject(CurrentUserService);

  ngOnInit(): void {
    // Errors are handled by the error interceptor.
    this.currentUser.load().subscribe({ error: () => undefined });
  }

  protected logout(): void {
    this.auth.logout();
  }
}
