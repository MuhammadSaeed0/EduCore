import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { workerBypassInterceptor } from './worker-bypass.interceptor';

describe('workerBypassInterceptor', () => {
  it('keeps the service worker away from every API request, and only those', () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([workerBypassInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    const http = TestBed.inject(HttpClient);
    const sent = TestBed.inject(HttpTestingController);
    http.get('/api/students').subscribe();
    http.post('/api/payments', {}).subscribe();
    http.get('/fonts/list.json').subscribe();
    expect(sent.expectOne('/api/students').request.headers.has('ngsw-bypass')).toBe(true);
    expect(sent.expectOne('/api/payments').request.headers.has('ngsw-bypass')).toBe(true);
    expect(sent.expectOne('/fonts/list.json').request.headers.has('ngsw-bypass')).toBe(false);
  });
});
