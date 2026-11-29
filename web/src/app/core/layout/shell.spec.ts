import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { ApiConfiguration } from '../../api/generated/api-configuration';
import { Me } from '../../api/generated/models/me';
import { AuthService } from '../auth/auth.service';
import { Shell } from './shell';

const API = 'http://localhost:5080';

describe('Shell', () => {
  let logout: ReturnType<typeof vi.fn>;

  async function render(me: Me) {
    logout = vi.fn();
    TestBed.configureTestingModule({
      imports: [Shell],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ApiConfiguration, useValue: { rootUrl: API } },
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: () => of(true),
            login: vi.fn(),
            logout,
            forceRefresh: vi.fn(),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Shell);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(`${API}/api/v1/me`).flush(me);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  const author: Me = { id: 'a', displayName: 'Anna Author', email: null, roles: ['Author'] };
  const reviewer: Me = { id: 'r', displayName: 'Rita Reviewer', email: null, roles: ['Reviewer'] };
  const admin: Me = {
    id: 'ad',
    displayName: 'Adam Admin',
    email: null,
    roles: ['Author', 'Reviewer', 'Admin'],
  };

  it('shows the Admin menu for Admin', async () => {
    const el = await render(admin);
    expect(el.querySelector('[data-testid="nav-admin"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="user-name"]')?.textContent).toBe('Adam Admin');
  });

  it('hides the Admin menu and Reviews for Author', async () => {
    const el = await render(author);
    expect(el.querySelector('[data-testid="nav-admin"]')).toBeNull();
    expect(el.querySelector('[data-testid="nav-reviews"]')).toBeNull();
    expect(el.querySelector('[data-testid="user-name"]')?.textContent).toBe('Anna Author');
  });

  it('shows Reviews but no Admin menu for Reviewer', async () => {
    const el = await render(reviewer);
    expect(el.querySelector('[data-testid="nav-reviews"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="nav-admin"]')).toBeNull();
  });

  it('logs out', async () => {
    const el = await render(author);
    (el.querySelector('[data-testid="logout"]') as HTMLButtonElement).click();
    expect(logout).toHaveBeenCalledTimes(1);
  });
});
