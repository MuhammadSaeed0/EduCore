import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuditItem, PagedResult } from '../../core/api/models';
import { actionNames, describeAudit } from '../../shared/audit';
import { countOf, formatDateTime } from '../../shared/format';
import { exportList } from '../../testing/test-helpers';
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
      Array.from(r.querySelectorAll('td')).map((c) =>
        c.textContent!.trim().replace(/[^\S\u00a0]+/g, ' '),
      ),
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
        'إيصال رقم 12 بمبلغ 250\u00a0ج.م، السبب: خطأ في الطالب',
      ],
      ['14/12/2026 10:05', 'مدير المنصة إدارة المنصة', 'تغيير الخطة', 'الكاملة'],
    ]);
    expect(el.querySelector('.pager')!.textContent).toContain('صفحة 1 من 1 · عمليتان');
  });

  it('exports the whole trail of the area chosen to Excel', async () => {
    const { harness, el } = await open(page([]));
    const select = el.querySelector<HTMLSelectElement>('.toolbar select')!;
    select.value = 'payments';
    select.dispatchEvent(new Event('change'));
    http.expectOne('/api/audit?page=1&area=payments').flush(page([]));
    await harness.fixture.whenStable();
    await exportList(el, '/api/audit/export?area=payments');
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

  it('shows a new page from its start, but stays put when filtering or refreshing', async () => {
    const { harness, el } = await open(page([entry({})], 120));
    const scrolled: string[] = [];
    const trail = el.querySelector('app-audit-trail')!;
    trail.scrollIntoView = () => scrolled.push(rows(el)[0][1]);

    el.querySelector<HTMLButtonElement>('.toolbar button')!.click();
    http.expectOne('/api/audit?page=1').flush(page([entry({})], 120));
    await harness.fixture.whenStable();
    expect(scrolled).toEqual([]);

    el.querySelector<HTMLButtonElement>('.pager button:last-of-type')!.click();
    http.expectOne('/api/audit?page=2').flush(page([entry({ id: 9, actorName: 'منى' })], 120, 2));
    await harness.fixture.whenStable();
    // Once, and only after the new page's entries are on screen.
    expect(scrolled).toEqual(['منى']);
  });

  it('says why the trail could not be loaded', async () => {
    const harness = await RouterTestingHarness.create('/audit');
    http.expectOne('/api/audit?page=1').flush(null, { status: 403, statusText: 'Forbidden' });
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement!.querySelector('[role=alert]')).not.toBeNull();
  });
});

describe('audit descriptions', () => {
  it('counts operations as Arabic does', () => {
    expect([0, 1, 2, 3, 10, 11, 73, 100, 103, 111].map((n) => countOf(n, 'operations'))).toEqual([
      '0 عملية',
      'عملية واحدة',
      'عمليتان',
      '3 عمليات',
      '10 عمليات',
      '11 عملية',
      '73 عملية',
      '100 عملية',
      '103 عمليات',
      '111 عملية',
    ]);
  });

  it('describes each kind of change', () => {
    expect(
      describeAudit(
        entry({
          action: 'expenses.created',
          entityRef: '4',
          details: JSON.stringify({ category: 1, amountPiasters: 500000, description: 'إيجار' }),
        }),
      ),
    ).toBe('مصروف رقم 4، إيجار، بمبلغ 5,000\u00a0ج.م: إيجار');
    expect(
      describeAudit(
        entry({
          action: 'expenses.voided',
          entityRef: '4',
          details: JSON.stringify({ category: 1, amountPiasters: 500000, reason: 'مكرر' }),
        }),
      ),
    ).toBe('مصروف رقم 4 بمبلغ 5,000\u00a0ج.م، السبب: مكرر');
    expect(
      describeAudit(
        entry({
          action: 'charges.generated',
          entityRef: '2026-12',
          details: JSON.stringify({ created: 14, existing: 2 }),
        }),
      ),
    ).toBe('شهر ديسمبر 2026: 14 اشتراكًا جديدًا');
    expect(
      describeAudit(
        entry({
          action: 'charges.discount_set',
          entityRef: '33',
          details: JSON.stringify({ month: '2026-11', discountPiasters: 5000, reason: null }),
        }),
      ),
    ).toBe('خصم 50\u00a0ج.م على اشتراك شهر نوفمبر 2026');
    const siblings = (details: object) =>
      describeAudit(
        entry({ action: 'charges.sibling_discount_set', details: JSON.stringify(details) }),
      );
    expect(siblings({ kind: 'Percentage', percentBasisPoints: 1000, allSiblings: false })).toBe(
      'خصم 10% من الاشتراك، من الأخ الثاني',
    );
    expect(siblings({ kind: 'Fixed', amountPiasters: 5000, allSiblings: true })).toBe(
      'خصم 50\u00a0ج.م من الاشتراك، لكل الإخوة',
    );
    expect(siblings({ kind: null, allSiblings: false })).toBe('إلغاء خصم الإخوة');
    expect(
      describeAudit(
        entry({
          action: 'charges.sibling_discount_student_set',
          details: JSON.stringify({ name: 'سارة', excluded: true }),
        }),
      ),
    ).toBe('سارة: مستثنى من خصم الإخوة');
    expect(
      describeAudit(
        entry({
          action: 'alerts.settings_set',
          details: JSON.stringify({ absencesInARow: 2, dueAfterDay: 15 }),
        }),
      ),
    ).toBe('غياب حصتين ورا بعض، والباقي من الاشتراكات بعد يوم 15');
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
    // Newer entries hold each part of the look that was saved.
    const look = (details: object) =>
      describeAudit(entry({ action: 'settings.branding_set', details: JSON.stringify(details) }));
    expect(
      look({ Colors: { primaryColor: '#7a1f5c', primaryHoverColor: null, accentColor: null } }),
    ).toBe('الألوان الأساسية: \u2066#7a1f5c\u2069');
    expect(
      look({ Colors: { primaryColor: null, primaryHoverColor: null, accentColor: null } }),
    ).toBe('الألوان الأساسية: اللون الافتراضي');
    expect(look({ Fonts: { font: null, fontSize: 15, lineHeight: 160 } })).toBe('الخطوط');
    expect(look({ TextColors: null })).toBe('ألوان النصوص والخلفيات');
    expect(
      look({
        General: { layout: 'Sidebar', loginStyle: 'Card', receiptFooter: null },
        Shape: { radius: 8, density: 'Comfortable', shadow: null },
      }),
    ).toBe('التخطيط والدخول، الشكل والحواف');
    // A ready theme names the theme picked, with the parts it cleared before it.
    expect(
      look({
        Colors: { primaryColor: null, primaryHoverColor: null, accentColor: null },
        Themes: { allowed: ['tabler', 'shams'], default: 'shams' },
      }),
    ).toBe('الألوان الأساسية: اللون الافتراضي، الثيمات الجاهزة: شمس');
    expect(look({ Themes: { allowed: ['tabler'], default: 'neon' } })).toBe('الثيمات الجاهزة');
    expect(
      describeAudit(
        entry({
          action: 'settings.password_changed',
          entityRef: '5',
          details: JSON.stringify({ fullName: 'منى السيد' }),
        }),
      ),
    ).toBe('منى السيد');
    // Entries saved before the name was kept still say whose password it was.
    expect(
      describeAudit(entry({ action: 'settings.password_changed', entityRef: '5', details: null })),
    ).toBe('الحساب رقم 5');
    expect(
      describeAudit(entry({ action: 'settings.logo_removed', entityRef: null, details: null })),
    ).toBe('الشعار');
    expect(
      describeAudit(
        entry({
          action: 'settings.login_image_set',
          entityRef: null,
          details: JSON.stringify({ contentType: 'image/png', bytes: 46080 }),
        }),
      ),
    ).toBe('صورة صفحة الدخول، 45 ك.ب');
    expect(describeAudit(entry({ action: 'payments.created', details: 'not json' }))).toBe(
      'إيصال رقم 12 بمبلغ ',
    );
  });

  it('describes the students and groups work', () => {
    expect(
      describeAudit(
        entry({
          action: 'students.student_created',
          entityType: 'student',
          entityRef: '41',
          details: JSON.stringify({
            name: 'سارة علي',
            grade: 'الصف الأول الثانوي',
            joinedOn: '2026-12-01',
          }),
        }),
      ),
    ).toBe('سارة علي، الصف الأول الثانوي، التحق يوم 01/12/2026');
    expect(
      describeAudit(
        entry({
          action: 'students.student_updated',
          details: JSON.stringify({ name: 'سارة علي', changed: ['phone', 'school'] }),
        }),
      ),
    ).toBe('سارة علي: تعديل الموبايل، المدرسة');
    expect(
      describeAudit(
        entry({
          action: 'students.student_updated',
          details: JSON.stringify({ name: 'سارة علي', changed: [] }),
        }),
      ),
    ).toBe('سارة علي: بدون تغيير في البيانات');
    expect(
      describeAudit(
        entry({ action: 'students.teacher_created', details: JSON.stringify({ name: 'أ. منى' }) }),
      ),
    ).toBe('أ. منى');
    expect(
      describeAudit(
        entry({
          action: 'students.group_created',
          details: JSON.stringify({
            name: 'فيزياء أولى',
            subject: 'فيزياء',
            grade: 'الصف الأول الثانوي',
            teacher: 'أ. منى',
            monthlyFeePiasters: 30000,
          }),
        }),
      ),
    ).toBe('فيزياء أولى، فيزياء، الصف الأول الثانوي، مع أ. منى، 300\u00a0ج.م شهريًا');
    expect(
      describeAudit(
        entry({
          action: 'students.enrolled',
          details: JSON.stringify({
            studentName: 'سارة علي',
            group: 'فيزياء أولى',
            enrolledOn: '2026-12-01',
          }),
        }),
      ),
    ).toBe('سارة علي في فيزياء أولى من يوم 01/12/2026');
    expect(
      describeAudit(
        entry({
          action: 'students.attendance_saved',
          details: JSON.stringify({
            group: 'فيزياء أولى',
            date: '2026-12-15',
            present: 12,
            absent: 2,
            excused: 1,
          }),
        }),
      ),
    ).toBe('فيزياء أولى، يوم 15/12/2026: حضر 12 وغاب 2 وبعذر 1');
  });

  it('never leaves the details empty, whatever the action', () => {
    for (const action of [...Object.keys(actionNames), 'something.new']) {
      for (const entityRef of ['7', null]) {
        const line = describeAudit(entry({ action, entityRef, details: null }));
        expect(line.trim(), action).not.toBe('');
      }
    }
  });

  it('shows server times in Cairo time, with or without a zone', () => {
    expect(formatDateTime('2026-07-01T21:30:00')).toBe('02/07/2026 00:30');
    expect(formatDateTime('2026-12-14T08:05:00Z')).toBe('14/12/2026 10:05');
  });
});
