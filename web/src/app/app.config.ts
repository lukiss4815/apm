import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding, withRouterConfig } from '@angular/router';
import { environment } from '../environments/environment';
import { provideApiConfiguration } from './api/generated/api-configuration';
import { routes } from './app.routes';
import { authHttpInterceptors, provideAppAuth } from './core/auth/auth.providers';
import { errorInterceptor } from './core/http/error.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(
      routes,
      withComponentInputBinding(),
      // The editor's canDeactivate guard can refuse browser Back: go back to the entry of the editor
      // instead of overwriting the entry the browser has already moved to (default 'replace').
      withRouterConfig({ canceledNavigationResolution: 'computed' }),
    ),
    // errorInterceptor first (outermost): its 401 retry passes the token interceptor again.
    provideHttpClient(withInterceptors([errorInterceptor, ...authHttpInterceptors])),
    provideApiConfiguration(environment.apiBaseUrl),
    ...provideAppAuth(),
  ],
};
