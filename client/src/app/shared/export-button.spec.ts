import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { exportButton, exportList } from '../testing/test-helpers';
import { ExportButtonComponent, ExportParams, tooManyRowsText } from './export-button';

@Component({
  imports: [ExportButtonComponent],
  template: `<app-export-button url="/api/payments/export" [params]="params()" />`,
})
class Host {
  readonly params = signal<ExportParams>({});
}

describe('ExportButtonComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function render(params: ExportParams) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.params.set(params);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('posts the filters that are set and saves the file under the server’s name', async () => {
    const { el } = render({ from: '2026-12-01', to: '', method: null, includeVoided: false });
    expect(exportButton(el)!.textContent!.trim()).toBe('تصدير Excel');
    const name = await exportList(
      el,
      '/api/payments/export?from=2026-12-01&includeVoided=false',
      'payments-alnoor-2026-12-13.csv',
    );
    expect(name).toBe('payments-alnoor-2026-12-13.csv');
  });

  it('is busy while the file is prepared', () => {
    const { fixture, el } = render({});
    exportButton(el)!.click();
    fixture.detectChanges();
    expect(exportButton(el)!.disabled).toBe(true);
    expect(exportButton(el)!.textContent!.trim()).toBe('جاري التصدير…');
    http.expectOne('/api/payments/export').flush(new Blob(), { status: 500, statusText: 'Error' });
  });

  it('says how to narrow a list that is too long for one file', async () => {
    const { fixture, el } = render({});
    exportButton(el)!.click();
    http.expectOne('/api/payments/export').flush(
      new Blob([JSON.stringify({ errors: { rows: ['too_many'] } })], {
        type: 'application/problem+json',
      }),
      { status: 400, statusText: 'Bad Request' },
    );
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.querySelector('[role=alert]')?.textContent).toBe(tooManyRowsText);
    });
    expect(exportButton(el)!.disabled).toBe(false);
  });

  it('says when this hour’s exports are used up', async () => {
    const { fixture, el } = render({});
    exportButton(el)!.click();
    http
      .expectOne('/api/payments/export')
      .flush(new Blob(), { status: 429, statusText: 'Too Many' });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(el.querySelector('[role=alert]')?.textContent).toContain('خلال هذه الساعة');
    });
  });
});
