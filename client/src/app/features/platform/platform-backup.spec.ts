import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { PlatformBackupComponent } from './platform-backup';

describe('PlatformBackupComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('shows when the last backup was taken, and refreshes it after a download', async () => {
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const fixture = TestBed.createComponent(PlatformBackupComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    http
      .expectOne('/api/platform/backup')
      .flush({ lastBackupAtUtc: null, lastBackupBy: null, overdue: true });
    await fixture.whenStable();
    expect(el.querySelector('.backup-last')!.textContent!.trim()).toBe(
      'لم تُؤخذ أي نسخة احتياطية بعد.',
    );
    expect(el.querySelector('.backup-last')!.classList).toContain('overdue');

    el.querySelector<HTMLButtonElement>('button')!.click();
    const download = http.expectOne((r) => r.method === 'POST' && r.url === '/api/platform/backup');
    download.flush(new Blob(['zip']));
    http
      .expectOne((r) => r.method === 'GET' && r.url === '/api/platform/backup')
      .flush({
        lastBackupAtUtc: '2026-12-24T09:30:00Z',
        lastBackupBy: 'مالك المنصة',
        overdue: false,
      });
    await fixture.whenStable();
    const last = el.querySelector('.backup-last')!;
    expect(last.textContent).toContain('آخر نسخة');
    expect(last.textContent).toContain('مالك المنصة');
    expect(last.classList).not.toContain('overdue');
  });

  it('explains a refusal', async () => {
    const fixture = TestBed.createComponent(PlatformBackupComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    http
      .expectOne('/api/platform/backup')
      .flush({ lastBackupAtUtc: null, lastBackupBy: null, overdue: true });
    el.querySelector<HTMLButtonElement>('button')!.click();
    http
      .expectOne((r) => r.method === 'POST')
      .flush(new Blob(), { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();
    expect(el.querySelector('[role=alert]')!.textContent).toContain('ليس لديك صلاحية');
  });
});
