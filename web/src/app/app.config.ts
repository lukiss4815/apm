import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { environment } from '../environments/environment';
import { provideApiConfiguration } from './api/generated/api-configuration';
import { routes } from './app.routes';
import { authHttpInterceptors, provideAppAuth } from './core/auth/auth.providers';
import { errorInterceptor } from './core/http/error.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    // errorInterceptor first (outermost): its 401 retry passes the token interceptor again.
    provideHttpClient(withInterceptors([errorInterceptor, ...authHttpInterceptors])),
    provideApiConfiguration(environment.apiBaseUrl),
    ...provideAppAuth(),
  ],
};
