import { HttpHeaders, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { DataExportComponent } from './data-export';

describe('DataExportComponent', () => {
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

  const button = (el: HTMLElement) => el.querySelector<HTMLButtonElement>('button')!;

  it('downloads the centre’s file under the name the server gives it', async () => {
    const created = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => undefined);
    const clicked = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      expect(this.download).toBe('alnoor-2026-12-24.zip');
    });
    const fixture = TestBed.createComponent(DataExportComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;

    button(el).click();
    fixture.detectChanges();
    expect(button(el).disabled).toBe(true);
    expect(button(el).textContent!.trim()).toBe('جاري تجهيز النسخة…');

    const request = http.expectOne('/api/export');
    expect(request.request.method).toBe('POST');
    request.flush(new Blob(['zip']), {
      headers: new HttpHeaders({
        'Content-Disposition': 'attachment; filename="alnoor-2026-12-24.zip"',
      }),
    });
    await fixture.whenStable();

    expect(created).toHaveBeenCalled();
    expect(clicked).toHaveBeenCalled();
    expect(el.querySelector('[role=status]')!.textContent!.trim()).toBe('تم تنزيل النسخة.');
    expect(button(el).disabled).toBe(false);
  });

  it('says when too many copies were downloaded this hour', async () => {
    const fixture = TestBed.createComponent(DataExportComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    button(el).click();
    http
      .expectOne('/api/export')
      .flush(new Blob(), { status: 429, statusText: 'Too Many Requests' });
    await fixture.whenStable();
    expect(el.querySelector('[role=alert]')!.textContent).toContain('خلال هذه الساعة');
  });
});
