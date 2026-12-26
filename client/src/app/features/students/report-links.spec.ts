import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ConfirmService } from '../../shared/confirm';
import { auditActionName, describeAudit } from '../../shared/audit';
import { ReportLinksComponent } from './report-links';

const links = [
  {
    id: 12,
    month: '2026-11-01',
    createdByName: 'أحمد سعيد',
    createdAtUtc: '2026-12-02T10:00:00Z',
    expiresAtUtc: '2027-01-01T10:00:00Z',
  },
  {
    id: 11,
    month: '2026-10-01',
    createdByName: 'المدير',
    createdAtUtc: '2026-12-01T10:00:00Z',
    expiresAtUtc: '2026-12-31T10:00:00Z',
  },
];

describe('the report links of a student', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(answer: unknown[] = links) {
    const fixture = TestBed.createComponent(ReportLinksComponent);
    fixture.componentRef.setInput('studentId', 7);
    fixture.detectChanges();
    http.expectOne('/api/students/7/report-links').flush(answer);
    await fixture.whenStable();
    return {
      el: fixture.nativeElement as HTMLElement,
      settle: () => fixture.whenStable(),
      fixture,
    };
  }

  const rows = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td'))
        .slice(0, 4)
        .map((c) => c.textContent!.trim()),
    );

  it('lists the links that still open, and shows nothing without any', async () => {
    const { el } = await render();
    expect(rows(el)).toEqual([
      ['نوفمبر 2026', 'أحمد سعيد', '02/12/2026', '01/01/2027'],
      ['أكتوبر 2026', 'المدير', '01/12/2026', '31/12/2026'],
    ]);
  });

  it('is not there when no link opens', async () => {
    const { el } = await render([]);
    expect(el.textContent!.trim()).toBe('');
  });

  it('stops a link after asking', async () => {
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    const { el, settle } = await render();
    el.querySelector<HTMLButtonElement>('tbody tr button')!.click();
    await settle();
    expect(ask.mock.calls[0][0]).toContain('نوفمبر 2026');
    const request = http.expectOne('/api/students/7/report-links/12');
    expect(request.request.method).toBe('DELETE');
    request.flush(null);
    await settle();
    expect(rows(el).map((r) => r[0])).toEqual(['أكتوبر 2026']);
  });

  it('keeps the link when the manager changes their mind, and says why when it fails', async () => {
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    const { el, settle } = await render();
    el.querySelector<HTMLButtonElement>('tbody tr button')!.click();
    await settle();
    ask.mockResolvedValue(true);
    el.querySelector<HTMLButtonElement>('tbody tr button')!.click();
    await settle();
    http
      .expectOne('/api/students/7/report-links/12')
      .flush(null, { status: 500, statusText: 'Error' });
    await settle();
    expect(el.querySelector('[role=alert]')).not.toBeNull();
    expect(rows(el)).toHaveLength(2);
  });

  it('is described in the audit trail', () => {
    const entry = {
      id: 1,
      createdAtUtc: '2026-12-26T10:00:00Z',
      actorName: 'المدير',
      byPlatform: false,
      entityType: 'ReportLink',
      entityRef: '12',
      details: JSON.stringify({ fullName: 'سارة محمود', month: '2026-11' }),
    };
    for (const [action, name] of [
      ['students.report_link_created', 'إرسال رابط تقرير شهري'],
      ['students.report_link_revoked', 'إيقاف رابط تقرير شهري'],
    ]) {
      expect(auditActionName(action)).toBe(name);
      expect(describeAudit({ ...entry, action })).toBe('سارة محمود، نوفمبر 2026');
    }
  });
});
