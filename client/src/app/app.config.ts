import { ApplicationConfig, isDevMode, provideBrowserGlobalErrorListeners } from '@angular/core';
import {
  provideHttpClient,
  withFetch,
  withInterceptors,
  withXsrfConfiguration,
} from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth.interceptor';
import { isPrivateLink } from './core/site';
import { workerBypassInterceptor } from './core/worker-bypass.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    provideHttpClient(
      withFetch(),
      withInterceptors([authInterceptor, workerBypassInterceptor]),
      // The API issues XSRF-TOKEN and expects it back in X-XSRF-TOKEN on unsafe requests.
      withXsrfConfiguration({ cookieName: 'XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' }),
    ),
    // Keeps the app's own files on the device, never the centre's data (see ngsw-config.json).
    provideServiceWorker('ngsw-worker.js', {
      enabled: !isDevMode() && !isPrivateLink(location.pathname),
      registrationStrategy: 'registerWhenStable:30000',
    }),
  ],
};
