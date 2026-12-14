import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuditItem, PagedResult } from '../../core/api/models';
import { describeAudit } from '../../shared/audit';
import { formatDateTime } from '../../shared/format';
import { AuditPage } from './audit.page';

function entry(overrides: Partial<AuditItem>): AuditItem {
  return {
    id: 1,
    createdAtUtc: '2026-12-14T08:05:00',
    actorName: 'أحمد المدير',
    byPlatform: false,
    action: 'payments.created',
    entityType: 'payment',
    entityRef: '12',
    details: JSON.stringify({ studentId: 7, amountPiasters: 25000, paidOn: '2026-12-14' }),
    ...overrides,
  };
}

const page = (items: AuditItem[], total = items.length, p = 1): PagedResult<AuditItem> => ({
  items,
  total,
  page: p,
  pageSize: 50,
});

describe('audit trail', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'audit', component: AuditPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const rows = (el: Element) =>
    Array.from(el.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((c) => c.textContent!.trim().replace(/\s+/g, ' ')),
    );

  async function open(result: PagedResult<AuditItem>) {
    const harness = await RouterTestingHarness.create('/audit');
    http.expectOne('/api/audit?page=1').flush(result);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  it('lists entries newest first with who, what and the details in Arabic', async () => {
    const { el } = await open(
      page([
        entry({
          id: 2,
          action: 'payments.voided',
          details: JSON.stringify({ amountPiasters: 25000, reason: 'خطأ في الطالب' }),
        }),
        entry({
          id: 1,
          actorName: 'مدير المنصة',
          byPlatform: true,
          action: 'platform.plan_set',
          entityType: 'centre',
          entityRef: 'alnoor',
          details: JSON.stringify({ plan: 'full' }),
        }),
      ]),
    );
    expect(rows(el)).toEqual([
      [
        '14/12/2026 10:05',
        'أحمد المدير',
        'إلغاء دفعة',
        'إيصال رقم 12 بمبلغ 250 ج.م، السبب: خطأ في الطالب',
      ],
      ['14/12/2026 10:05', 'مدير المنصة إدارة المنصة', 'تغيير الخطة', 'الكاملة'],
    ]);
    expect(el.querySelector('.pager')!.textContent).toContain('صفحة 1 من 1 · 2 عملية');
  });

  it('filters by area on the server and starts again from the first page', async () => {
    const { harness, el } = await open(page([entry({})], 120));
    el.querySelector<HTMLButtonElement>('.pager button:last-of-type')!.click();
    http.expectOne('/api/audit?page=2').flush(page([entry({ id: 9 })], 120, 2));
    await harness.fixture.whenStable();

    const select = el.querySelector('select')!;
    select.value = 'payments';
    select.dispatchEvent(new Event('change'));
    http.expectOne('/api/audit?page=1&area=payments').flush(page([]));
    await harness.fixture.whenStable();
    expect(rows(el)).toEqual([['لا توجد عمليات مسجلة.']]);
  });

  it('says why the trail could not be loaded', async () => {
    const harness = await RouterTestingHarness.create('/audit');
    http.expectOne('/api/audit?page=1').flush(null, { status: 403, statusText: 'Forbidden' });
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement!.querySelector('[role=alert]')).not.toBeNull();
  });
});

describe('audit descriptions', () => {
  it('describes each kind of change', () => {
    expect(
      describeAudit(
        entry({
          action: 'expenses.created',
          entityRef: '4',
          details: JSON.stringify({ category: 1, amountPiasters: 500000, description: 'إيجار' }),
        }),
      ),
    ).toBe('مصروف رقم 4، إيجار، بمبلغ 5,000 ج.م: إيجار');
    expect(
      describeAudit(
        entry({
          action: 'expenses.voided',
          entityRef: '4',
          details: JSON.stringify({ category: 1, amountPiasters: 500000, reason: 'مكرر' }),
        }),
      ),
    ).toBe('مصروف رقم 4 بمبلغ 5,000 ج.م، السبب: مكرر');
    expect(
      describeAudit(
        entry({
          action: 'charges.generated',
          entityRef: '2026-12',
          details: JSON.stringify({ created: 14, existing: 2 }),
        }),
      ),
    ).toBe('شهر ديسمبر 2026: 14 اشتراك جديد');
    expect(
      describeAudit(
        entry({
          action: 'charges.discount_set',
          entityRef: '33',
          details: JSON.stringify({ month: '2026-11', discountPiasters: 5000, reason: null }),
        }),
      ),
    ).toBe('خصم 50 ج.م على اشتراك شهر نوفمبر 2026');
    expect(
      describeAudit(
        entry({
          action: 'students.enrollment_ended',
          details: JSON.stringify({ studentName: 'سارة', leftOn: '2026-12-10' }),
        }),
      ),
    ).toBe('سارة، آخر يوم 10/12/2026');
    expect(
      describeAudit(
        entry({
          action: 'settings.feature_set',
          entityRef: 'attendance',
          details: JSON.stringify({ enabled: false }),
        }),
      ),
    ).toBe('الحضور والغياب: إيقاف');
    expect(
      describeAudit(
        entry({ action: 'platform.status_set', details: JSON.stringify({ status: 'Suspended' }) }),
      ),
    ).toBe('موقوف');
    expect(
      describeAudit(
        entry({ action: 'platform.domain_added', entityRef: 'alnoor.net', details: null }),
      ),
    ).toBe('alnoor.net');
    expect(
      describeAudit(
        entry({ action: 'settings.branding_set', details: JSON.stringify({ primaryColor: null }) }),
      ),
    ).toBe('اللون الافتراضي');
    expect(
      describeAudit(
        entry({
          action: 'settings.branding_set',
          details: JSON.stringify({ primaryColor: '#0e7c66' }),
        }),
      ),
    ).toBe('#0e7c66');
    expect(describeAudit(entry({ action: 'settings.password_changed', details: null }))).toBe('');
    expect(describeAudit(entry({ action: 'payments.created', details: 'not json' }))).toBe(
      'إيصال رقم 12 بمبلغ ',
    );
  });

  it('shows server times in Cairo time, with or without a zone', () => {
    expect(formatDateTime('2026-07-01T21:30:00')).toBe('02/07/2026 00:30');
    expect(formatDateTime('2026-12-14T08:05:00Z')).toBe('14/12/2026 10:05');
  });
});
