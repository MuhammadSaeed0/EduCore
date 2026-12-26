import { HttpInterceptorFn } from '@angular/common/http';

/**
 * Keeps the service worker out of every API request: it only looks after the app's own files. So
 * no answer of the API is ever stored on the device, and a request without a connection fails
 * here at once, as it would without a worker.
 */
export const workerBypassInterceptor: HttpInterceptorFn = (req, next) =>
  next(req.url.startsWith('/api/') ? req.clone({ setHeaders: { 'ngsw-bypass': 'true' } }) : req);
