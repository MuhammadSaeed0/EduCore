import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import {
  AuditItem,
  CentreFeatures,
  PlatformCentre,
  PlatformCentreSummary,
  PlatformPlan,
} from '../../core/api/models';
import { BrandingSettings } from '../../core/api/branding.api';
import { emptyTokens } from '../../core/branding';
import { routes } from '../../app.routes';
import { ConfirmService } from '../../shared/confirm';
import { signInAs, type } from '../../testing/test-helpers';
import { PlatformCentreDetailPage } from './centre-detail.page';
import { PlatformCentreNewPage } from './centre-new.page';
import { PlatformCentresPage } from './centres.page';

/** The real centre route, so its leave guard (and when it runs) is what the tests exercise. */
const detailRoute = routes.flatMap((r) => r.children ?? []).find((r) => r.path === 'centres/:id')!;

const brandingSettings: BrandingSettings = {
  primaryColor: null,
  layout: 1,
  density: 1,
  loginStyle: 1,
  receiptFooter: null,
  hasLogo: false,
  hasLoginImage: false,
  hasAppIcons: false,
  advancedEnabled: false,
  effective: { logoVersion: null, loginImageVersion: null },
  tokens: emptyTokens,
  themes: { allowed: ['tabler'], default: 'tabler' },
  themeSwitcherEnabled: false,
  lookEnabled: true,
};

describe('platform pages', () => {
  let http: HttpTestingController;

  const plans: PlatformPlan[] = [
    { id: 1, code: 'basic', name: 'Basic' },
    { id: 2, code: 'full', name: 'Full' },
  ];

  const centre: PlatformCentre = {
    id: 5,
    slug: 'alnoor',
    name: 'سنتر النور',
    phone: null,
    address: null,
    currency: 'EGP',
    status: 1,
    planId: 1,
    planCode: 'basic',
    planName: 'Basic',
    isEarlyCentre: false,
    domains: [
      { id: 10, hostName: 'alnoor.com', isPrimary: true },
      { id: 11, hostName: 'www.alnoor.com', isPrimary: false },
    ],
    managers: [{ id: 3, fullName: 'أحمد', email: 'a@alnoor.com', phone: null, isActive: true }],
    createdAtUtc: '2026-12-01T10:00:00Z',
    updatedAtUtc: null,
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'centres', component: PlatformCentresPage },
          { path: 'centres/new', component: PlatformCentreNewPage },
          {
            path: 'centres/:id',
            component: PlatformCentreDetailPage,
            canDeactivate: detailRoute.canDeactivate,
            runGuardsAndResolvers: detailRoute.runGuardsAndResolvers,
          },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const rows = (el: Element) =>
    Array.from(el.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
    );

  const button = (el: Element, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text)!;

  /** Every limit kind as the server lists it, unlimited and unused unless given. */
  const limitsOf = (given: Partial<Record<string, [number, number | null]>> = {}) =>
    [
      ['students', 'الطلاب'],
      ['teachers', 'المدرسون'],
      ['staff', 'حسابات الموظفين والمديرين'],
      ['groups', 'المجموعات'],
      ['payments', 'المدفوعات والإيصالات'],
    ].map(([key, name]) => ({
      key,
      name,
      usage: given[key]?.[0] ?? 0,
      value: given[key]?.[1] ?? null,
    }));

  it('lists centres with their plan, status and figures in Arabic', async () => {
    const harness = await RouterTestingHarness.create('/centres');
    const list: PlatformCentreSummary[] = [
      {
        id: 5,
        slug: 'alnoor',
        name: 'سنتر النور',
        status: 1,
        planCode: 'full',
        planName: 'Full',
        primaryHostName: 'alnoor.com',
        limits: limitsOf({ students: [24, 50], groups: [6, null], staff: [3, 5] }),
        lastActivityUtc: '2026-12-14T08:05:00Z',
        subscription: { state: 1, daysLeft: 40 },
      },
      {
        id: 6,
        slug: 'old',
        name: 'سنتر قديم',
        status: 2,
        planCode: 'basic',
        planName: 'Basic',
        primaryHostName: null,
        limits: limitsOf(),
        lastActivityUtc: null,
        subscription: { state: 1, daysLeft: 40 },
      },
    ];
    http.expectOne('/api/platform/centres').flush(list);
    http.expectOne('/api/platform/backup').flush({
      lastBackupAtUtc: '2026-12-20T08:00:00Z',
      lastBackupBy: 'مالك المنصة',
      overdue: false,
    });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    // A backup this week: nothing to remind.
    expect(el.querySelector('.backup-reminder')).toBeNull();
    expect(Array.from(el.querySelectorAll('thead th')).map((th) => th.textContent!.trim())).toEqual(
      [
        'السنتر',
        'الحالة',
        'المعرّف',
        'الخطة',
        'الطلاب',
        'المجموعات',
        'الحسابات',
        'آخر نشاط',
        'النطاق الأساسي',
      ],
    );
    expect(rows(el)).toEqual([
      [
        'سنتر النور',
        'نشط',
        'alnoor',
        'الكاملة',
        '24 من 50',
        '6',
        '3 من 5',
        '14/12/2026',
        'alnoor.com',
      ],
      ['سنتر قديم', 'موقوف', 'old', 'الأساسية', '0', '0', '0', 'لا يوجد', '—'],
    ]);
    expect(el.querySelector('tbody a')!.getAttribute('href')).toBe('/centres/5');
    // The day keeps the column short; the time shows on hover.
    expect(el.querySelector('tbody td[title]')!.getAttribute('title')).toBe('14/12/2026 10:05');
    expect(el.querySelector('.near-limit')).toBeNull();
    // On phones: name and status as the card's header, the figures in a 2 x 2 grid.
    const first = el.querySelector('tbody tr')!;
    expect(
      Array.from(first.querySelectorAll('.phone-head')).map((c) => c.textContent!.trim()),
    ).toEqual(['سنتر النور', 'نشط']);
    expect(first.querySelectorAll('.phone-grid').length).toBe(4);
  });

  it('marks a centre at 90% or more of any limit, naming the limits', async () => {
    const harness = await RouterTestingHarness.create('/centres');
    const centre = (id: number, limits: ReturnType<typeof limitsOf>): PlatformCentreSummary => ({
      id,
      slug: 'c' + id,
      name: 'سنتر ' + id,
      status: 1,
      planCode: 'basic',
      planName: 'Basic',
      primaryHostName: null,
      limits,
      lastActivityUtc: null,
      subscription: { state: 1, daysLeft: 40 },
    });
    http.expectOne('/api/platform/centres').flush([
      // 45 of 50 is 90%; payments are not a column, yet are named.
      centre(1, limitsOf({ students: [45, 50], payments: [100, 100], groups: [8, 10] })),
      // 44 of 50 is under 90%.
      centre(2, limitsOf({ students: [44, 50] })),
      // A limit of 0 is reached at once.
      centre(3, limitsOf({ staff: [0, 0] })),
    ]);
    http
      .expectOne('/api/platform/backup')
      .flush({ lastBackupAtUtc: null, lastBackupBy: null, overdue: true });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    const trs = Array.from(el.querySelectorAll('tbody tr'));
    expect(trs.map((tr) => tr.classList.contains('near-limit'))).toEqual([true, false, true]);
    expect(trs[0].querySelector('.near-note')!.textContent!.trim()).toBe(
      'قارب الحد: الطلاب، المدفوعات والإيصالات',
    );
    expect(
      Array.from(trs[0].querySelectorAll('td.near')).map((td) => td.getAttribute('data-figure')),
    ).toEqual(['students']);
    expect(trs[1].querySelector('.near-note')).toBeNull();
    expect(trs[2].querySelector('.near-note')!.textContent).toContain('حسابات الموظفين والمديرين');
  });

  it('reminds of the backup when the last one is more than a week old', async () => {
    const harness = await RouterTestingHarness.create('/centres');
    http.expectOne('/api/platform/centres').flush([]);
    http.expectOne('/api/platform/backup').flush({
      lastBackupAtUtc: '2026-12-01T08:00:00Z',
      lastBackupBy: 'مالك المنصة',
      overdue: true,
    });
    await harness.fixture.whenStable();
    const reminder = harness.routeNativeElement!.querySelector('.backup-reminder')!;
    expect(reminder.textContent).toContain('منذ أكثر من أسبوع');
    // Not a super admin: no link, who to ask instead.
    expect(reminder.querySelector('a')).toBeNull();
    expect(reminder.textContent).toContain('اطلب من مالك المنصة');
  });

  it('says so when no backup was ever taken', async () => {
    const harness = await RouterTestingHarness.create('/centres');
    http.expectOne('/api/platform/centres').flush([]);
    http
      .expectOne('/api/platform/backup')
      .flush({ lastBackupAtUtc: null, lastBackupBy: null, overdue: true });
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement!.querySelector('.backup-reminder')!.textContent).toContain(
      'لم تُؤخذ أي نسخة احتياطية للمنصة بعد',
    );
  });

  async function openCentres() {
    const harness = await RouterTestingHarness.create('/centres');
    http.expectOne('/api/platform/centres').flush([]);
    http
      .expectOne('/api/platform/backup')
      .flush({ lastBackupAtUtc: null, lastBackupBy: null, overdue: false });
    await harness.fixture.whenStable();
    return harness.routeNativeElement!;
  }

  it('offers an operator a new centre', async () => {
    await signInAs('PlatformOperator');
    expect((await openCentres()).querySelector('a[href="/centres/new"]')).not.toBeNull();
  });

  it('offers a view-only account no new centre', async () => {
    await signInAs('PlatformViewer');
    expect((await openCentres()).querySelector('a[href="/centres/new"]')).toBeNull();
  });

  describe('new centre', () => {
    async function openForm() {
      const harness = await RouterTestingHarness.create('/centres/new');
      http.expectOne('/api/platform/plans').flush(plans);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('creates the centre and opens it', async () => {
      const { harness, el } = await openForm();
      type(el.querySelector<HTMLInputElement>('#centre-name')!, 'سنتر النور');
      type(el.querySelector<HTMLInputElement>('#centre-slug')!, ' alnoor ');
      type(el.querySelector<HTMLInputElement>('#centre-host')!, 'alnoor.com');
      const plan = el.querySelector<HTMLSelectElement>('#centre-plan')!;
      plan.selectedIndex = 1;
      plan.dispatchEvent(new Event('change'));
      el.querySelector('form')!.dispatchEvent(new Event('submit'));

      const create = http.expectOne(
        (r) => r.method === 'POST' && r.url === '/api/platform/centres',
      );
      expect(create.request.body).toEqual({
        name: 'سنتر النور',
        slug: 'alnoor',
        hostName: 'alnoor.com',
        planId: 2,
        phone: null,
        address: null,
      });
      create.flush({ ...centre, planId: 2 });
      await harness.fixture.whenStable();
      expect(TestBed.inject(Router).url).toBe('/centres/5');
      http.expectOne('/api/platform/centres/5').flush(centre);
      http.expectOne('/api/platform/plans').flush(plans);
    });

    it('requires the name, identifier and domain, then shows the server’s field errors', async () => {
      const { harness, el } = await openForm();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      await harness.fixture.whenStable();
      expect(el.querySelectorAll('.field-error').length).toBe(3);

      type(el.querySelector<HTMLInputElement>('#centre-name')!, 'سنتر');
      type(el.querySelector<HTMLInputElement>('#centre-slug')!, 'alnoor');
      type(el.querySelector<HTMLInputElement>('#centre-host')!, 'alnoor.com');
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      http
        .expectOne('/api/platform/centres')
        .flush(
          { status: 409, errors: { slug: ['duplicate'] } },
          { status: 409, statusText: 'Conflict' },
        );
      await harness.fixture.whenStable();
      const errors = Array.from(el.querySelectorAll('.field-error')).map((e) => e.textContent);
      expect(errors).toEqual(['هذه القيمة مستخدمة بالفعل.']);
    });
  });

  describe('centre detail', () => {
    const centreFeatures: CentreFeatures = {
      planCode: 'basic',
      planName: 'الأساسية',
      features: [
        {
          key: 'attendance',
          tier: 1,
          isAvailable: true,
          inPlan: true,
          isEnabled: true,
          platformOnly: false,
        },
      ],
    };

    /** Answers what the shown tab loads; the other tabs load nothing until they are opened. */
    function flushTab(tab: string, audit: AuditItem[] = []) {
      if (tab === 'features') {
        http.expectOne('/api/platform/centres/5/features').flush(centreFeatures);
      } else if (tab === 'limits') {
        http
          .expectOne('/api/platform/centres/5/limits')
          .flush([{ key: 'students', name: 'الطلاب', usage: 3, value: 5, isUnlimited: false }]);
      } else if (tab === 'branding') {
        http.expectOne('/api/platform/centres/5/branding').flush(brandingSettings);
      } else if (tab === 'audit') {
        http
          .expectOne('/api/platform/centres/5/audit?page=1')
          .flush({ items: audit, total: audit.length, page: 1, pageSize: 50 });
      }
    }

    async function openDetail(tab = '', value: PlatformCentre = centre, audit: AuditItem[] = []) {
      const harness = await RouterTestingHarness.create('/centres/5' + (tab ? `?tab=${tab}` : ''));
      http.expectOne('/api/platform/centres/5').flush(value);
      http.expectOne('/api/platform/plans').flush(plans);
      await harness.fixture.whenStable();
      flushTab(tab, audit);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    const tabs = (el: Element) =>
      Array.from(el.querySelectorAll<HTMLButtonElement>('[role="tab"]'));
    const selectedTab = (el: Element) =>
      el.querySelector('[role="tab"][aria-selected="true"]')!.textContent!.trim();
    const tab = (el: Element, label: string) =>
      tabs(el).find((t) => t.textContent!.trim() === label)!;
    const url = () => TestBed.inject(Router).url;

    const domainsSection = (el: Element) =>
      el.querySelector('section[aria-labelledby="domains-title"]')!;

    it('shows the centre’s audit trail, platform actions marked', async () => {
      const { el } = await openDetail('audit', centre, [
        {
          id: 3,
          createdAtUtc: '2026-12-14T08:05:00Z',
          actorName: 'مدير المنصة',
          byPlatform: true,
          action: 'platform.domain_added',
          entityType: 'domain',
          entityRef: 'alnoor.net',
          details: null,
        },
      ]);
      const section = el.querySelector('section[aria-labelledby="audit-title"]')!;
      expect(rows(section).map((r) => r.map((c) => c.replace(/\s+/g, ' ')))).toEqual([
        ['14/12/2026 10:05', 'مدير المنصة إدارة المنصة', 'إضافة نطاق', 'alnoor.net'],
      ]);
    });

    it('shows one section at a time under tabs, the centre’s header always above them', async () => {
      const { harness, el } = await openDetail();
      expect(el.querySelector('[role="tablist"]')!.getAttribute('aria-label')).toBe(
        'أقسام صفحة السنتر',
      );
      expect(tabs(el).map((t) => t.textContent!.trim())).toEqual([
        'البيانات',
        'الخطة',
        'الاشتراك',
        'النطاقات',
        'المديرون',
        'المميزات',
        'الحدود',
        'الشكل',
        'سجل العمليات',
      ]);
      // Only the chosen tab is in the keyboard's Tab order; the panel is labelled by it.
      expect(tabs(el).map((t) => t.getAttribute('aria-selected'))).toEqual([
        'true',
        ...Array(8).fill('false'),
      ]);
      expect(tabs(el).map((t) => t.tabIndex)).toEqual([0, ...Array(8).fill(-1)]);
      const panel = () => el.querySelector('[role="tabpanel"]')!;
      expect(panel().getAttribute('aria-labelledby')).toBe('centre-tab-details');
      expect(tabs(el)[0].getAttribute('aria-controls')).toBe(panel().id);
      expect(panel().querySelector('#details-title')).not.toBeNull();
      expect(el.querySelector('#plan-title')).toBeNull();

      tab(el, 'الشكل').click();
      await harness.fixture.whenStable();
      expect(url()).toBe('/centres/5?tab=branding');
      flushTab('branding');
      await harness.fixture.whenStable();
      expect(selectedTab(el)).toBe('الشكل');
      expect(panel().querySelector('#branding-title')).not.toBeNull();
      expect(el.querySelector('#details-title')).toBeNull();
      // The header stays: name, status and the suspend button.
      expect(el.querySelector('h1')!.textContent).toContain('سنتر النور');
      expect(button(el, 'إيقاف السنتر')).toBeDefined();

      // The details are the default tab, so their address carries no tab.
      tab(el, 'البيانات').click();
      await harness.fixture.whenStable();
      expect(url()).toBe('/centres/5');
      expect(panel().querySelector('#details-title')).not.toBeNull();
    });

    it('opens the tab in the address, and follows the address back and forward', async () => {
      const { harness, el } = await openDetail('audit');
      expect(selectedTab(el)).toBe('سجل العمليات');
      expect(el.querySelector('#audit-title')).not.toBeNull();

      // Back/forward change only the address; the page is kept and the centre not read again.
      const router = TestBed.inject(Router);
      await router.navigateByUrl('/centres/5?tab=plan');
      await harness.fixture.whenStable();
      expect(selectedTab(el)).toBe('الخطة');
      expect(el.querySelector('#plan-title')).not.toBeNull();
      expect(el.querySelector('#audit-title')).toBeNull();

      await router.navigateByUrl('/centres/5?tab=nothing');
      await harness.fixture.whenStable();
      expect(selectedTab(el)).toBe('البيانات');
      http.expectNone('/api/platform/centres/5');
    });

    it('moves the focus along the tabs with the arrow keys, Home and End', async () => {
      const { el } = await openDetail();
      const key = (from: HTMLElement, name: string) => {
        from.focus();
        from.dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true }));
        return (document.activeElement as HTMLElement).textContent!.trim();
      };
      const first = tabs(el)[0];
      // Right to left: the left arrow goes to the next tab, the right one wraps to the last.
      expect(key(first, 'ArrowLeft')).toBe('الخطة');
      expect(key(first, 'ArrowRight')).toBe('سجل العمليات');
      expect(key(first, 'End')).toBe('سجل العمليات');
      expect(key(tabs(el)[8], 'Home')).toBe('البيانات');
      expect(key(tabs(el)[8], 'ArrowLeft')).toBe('البيانات');
      // Moving the focus opens nothing.
      expect(selectedTab(el)).toBe('البيانات');
      expect(url()).toBe('/centres/5');
    });

    it('asks before a tab change drops unsaved edits, by click or by the address', async () => {
      const { harness, el } = await openDetail('limits');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);

      // Nothing edited yet: no question.
      tab(el, 'الخطة').click();
      await harness.fixture.whenStable();
      expect(ask).not.toHaveBeenCalled();
      expect(url()).toBe('/centres/5?tab=plan');

      tab(el, 'الحدود').click();
      await harness.fixture.whenStable();
      flushTab('limits');
      await harness.fixture.whenStable();
      type(el.querySelector<HTMLInputElement>('input[aria-label="حد الطلاب"]')!, '9');
      await harness.fixture.whenStable();

      tab(el, 'الخطة').click();
      await harness.fixture.whenStable();
      expect(ask).toHaveBeenCalledWith('توجد تغييرات لم تحفظ. الخروج بدون حفظ؟', 'خروج بدون حفظ');
      expect(url()).toBe('/centres/5?tab=limits');
      expect(selectedTab(el)).toBe('الحدود');
      expect(el.querySelector<HTMLInputElement>('input[aria-label="حد الطلاب"]')!.value).toBe('9');

      // Back/forward ask the same way.
      await TestBed.inject(Router).navigateByUrl('/centres/5?tab=audit');
      await harness.fixture.whenStable();
      expect(ask).toHaveBeenCalledTimes(2);
      expect(selectedTab(el)).toBe('الحدود');

      ask.mockResolvedValue(true);
      tab(el, 'الخطة').click();
      await harness.fixture.whenStable();
      expect(url()).toBe('/centres/5?tab=plan');
      expect(el.querySelector('#plan-title')).not.toBeNull();
    });

    it('shows domains with the primary one marked and not removable', async () => {
      const { harness, el } = await openDetail('domains');
      const section = domainsSection(el);
      const primary = section.querySelector('tr[data-host="alnoor.com"]')!;
      expect(primary.querySelector('.badge')!.textContent).toBe('أساسي');
      expect(primary.querySelectorAll('button').length).toBe(0);
      const other = section.querySelector('tr[data-host="www.alnoor.com"]')!;
      expect(
        Array.from(other.querySelectorAll('button')).map((b) => b.textContent!.trim()),
      ).toEqual(['جعله أساسيًا', 'حذف']);

      tab(el, 'المديرون').click();
      await harness.fixture.whenStable();
      const manager = el.querySelector('tr[data-manager="3"]')!;
      expect(
        Array.from(manager.querySelectorAll('td'))
          .slice(0, 3)
          .map((td) => td.textContent!.trim()),
      ).toEqual(['أحمد', 'a@alnoor.com', 'نشط']);
      expect(
        Array.from(manager.querySelectorAll('button')).map((b) => b.textContent!.trim()),
      ).toEqual([
        'تعديل',
        'إيقاف',
        'إعادة تعيين كلمة المرور',
        'اجعله المدير الماستر الأساسي',
        'حذف',
      ]);
    });

    it('adds a domain and clears the field; shows why one was refused', async () => {
      const { harness, el } = await openDetail('domains');
      const input = el.querySelector<HTMLInputElement>('#new-domain')!;
      type(input, 'alnoor.net');
      button(domainsSection(el), 'إضافة').click();
      const add = http.expectOne('/api/platform/centres/5/domains');
      expect(add.request.body).toEqual({ hostName: 'alnoor.net' });
      add.flush({
        ...centre,
        domains: [...centre.domains, { id: 12, hostName: 'alnoor.net', isPrimary: false }],
      });
      await harness.fixture.whenStable();
      expect(domainsSection(el).querySelector('tr[data-host="alnoor.net"]')).not.toBeNull();
      expect(input.value).toBe('');

      type(input, 'admin.educore.com');
      button(domainsSection(el), 'إضافة').click();
      http
        .expectOne('/api/platform/centres/5/domains')
        .flush(
          { status: 400, errors: { hostName: ['reserved'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await harness.fixture.whenStable();
      expect(domainsSection(el).querySelector('.field-error')!.textContent).toBe(
        'هذا النطاق محجوز لإدارة المنصة.',
      );
    });

    it('makes a domain primary, and removes one only after confirmation', async () => {
      const { harness, el } = await openDetail('domains');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask');

      button(domainsSection(el), 'جعله أساسيًا').click();
      http
        .expectOne(
          (r) => r.method === 'PUT' && r.url === '/api/platform/centres/5/domains/11/primary',
        )
        .flush({
          ...centre,
          domains: [
            { id: 10, hostName: 'alnoor.com', isPrimary: false },
            { id: 11, hostName: 'www.alnoor.com', isPrimary: true },
          ],
        });
      await harness.fixture.whenStable();
      expect(
        domainsSection(el).querySelector('tr[data-host="www.alnoor.com"] .badge'),
      ).not.toBeNull();

      ask.mockResolvedValueOnce(false);
      button(domainsSection(el), 'حذف').click();
      await harness.fixture.whenStable();
      http.expectNone('/api/platform/centres/5/domains/10');

      ask.mockResolvedValueOnce(true);
      button(domainsSection(el), 'حذف').click();
      await harness.fixture.whenStable();
      http
        .expectOne((r) => r.method === 'DELETE' && r.url === '/api/platform/centres/5/domains/10')
        .flush({ ...centre, domains: [{ id: 11, hostName: 'www.alnoor.com', isPrimary: true }] });
      await harness.fixture.whenStable();
      expect(domainsSection(el).querySelectorAll('tbody tr').length).toBe(1);
    });

    it('suspends after confirmation and offers to reactivate', async () => {
      const { harness, el } = await openDetail();
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(el, 'إيقاف السنتر').click();
      await harness.fixture.whenStable();
      const put = http.expectOne('/api/platform/centres/5/status');
      expect(put.request.body).toEqual({ status: 2 });
      put.flush({ ...centre, status: 2 });
      await harness.fixture.whenStable();
      expect(el.querySelector('h1 .badge')!.textContent).toBe('موقوف');

      button(el, 'تفعيل السنتر').click();
      const activate = http.expectOne('/api/platform/centres/5/status');
      expect(activate.request.body).toEqual({ status: 1 });
      activate.flush(centre);
    });

    it('changes the plan only after a different one is picked and confirmed', async () => {
      const { harness, el } = await openDetail('plan');
      const section = el.querySelector('section[aria-labelledby="plan-title"]')!;
      expect(section.querySelector('.early-centre')).toBeNull();
      expect(button(section, 'حفظ الخطة').disabled).toBe(true);

      const select = section.querySelector<HTMLSelectElement>('#centre-plan')!;
      select.value = '2';
      select.dispatchEvent(new Event('change'));
      await harness.fixture.whenStable();
      expect(button(section, 'حفظ الخطة').disabled).toBe(false);

      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(section, 'حفظ الخطة').click();
      await harness.fixture.whenStable();
      const put = http.expectOne('/api/platform/centres/5/plan');
      expect(put.request.body).toEqual({ planId: 2 });
      put.flush({ ...centre, planId: 2, planCode: 'full', planName: 'Full' });
      await harness.fixture.whenStable();
      expect(section.querySelector('strong')!.textContent).toBe('الكاملة');
    });

    it('says when a centre is from before the plans had limits', async () => {
      const { el } = await openDetail('plan', { ...centre, isEarlyCentre: true });
      expect(el.querySelector('.early-centre')!.textContent).toContain('حدود الخطط لا تنطبق');
    });

    it('adds a manager with a temporary password and reloads the list', async () => {
      const { harness, el } = await openDetail('managers');
      type(el.querySelector<HTMLInputElement>('#manager-name')!, 'سارة');
      type(el.querySelector<HTMLInputElement>('#manager-phone')!, '01011112222');
      type(el.querySelector<HTMLInputElement>('#manager-password')!, 'Temp-pass-1');
      button(el, 'إضافة المدير').click();

      const add = http.expectOne('/api/platform/centres/5/managers');
      expect(add.request.body).toEqual({
        fullName: 'سارة',
        email: null,
        phone: '01011112222',
        password: 'Temp-pass-1',
      });
      add.flush({ id: 4, fullName: 'سارة', email: null, phone: '01011112222', isActive: true });
      http.expectOne('/api/platform/centres/5').flush({
        ...centre,
        managers: [
          ...centre.managers,
          { id: 4, fullName: 'سارة', email: null, phone: '01011112222', isActive: true },
        ],
      });
      await harness.fixture.whenStable();
      expect(el.querySelector('[role="status"]')!.textContent).toContain('تمت إضافة المدير');
      expect(el.querySelector<HTMLInputElement>('#manager-password')!.value).toBe('');
      expect(rows(el.querySelector('section[aria-labelledby="managers-title"]')!).length).toBe(2);
    });

    const managersSection = (el: Element) =>
      el.querySelector('section[aria-labelledby="managers-title"]')!;

    it('edits a manager, which never touches their password', async () => {
      const { harness, el } = await openDetail('managers');
      button(managersSection(el), 'تعديل').click();
      await harness.fixture.whenStable();
      const name = el.querySelector<HTMLInputElement>('#edit-manager-name')!;
      expect(name.value).toBe('أحمد');
      expect(el.querySelector('.edit-manager input[type=password]')).toBeNull();
      expect(el.querySelector<HTMLInputElement>('#edit-manager-email')!.value).toBe('a@alnoor.com');

      type(name, 'أحمد علي');
      type(el.querySelector<HTMLInputElement>('#edit-manager-phone')!, '01011112222');
      button(managersSection(el), 'حفظ التعديل').click();
      const refused = http.expectOne('/api/platform/centres/5/managers/3');
      expect(refused.request.method).toBe('PUT');
      expect(refused.request.body).toEqual({
        fullName: 'أحمد علي',
        email: 'a@alnoor.com',
        phone: '01011112222',
      });
      refused.flush(
        { status: 400, errors: { phone: ['duplicate'] } },
        { status: 400, statusText: 'Bad Request' },
      );
      await harness.fixture.whenStable();
      expect(el.querySelector('.edit-manager .field-error')!.textContent).toBe(
        'هذه القيمة مستخدمة بالفعل.',
      );

      button(managersSection(el), 'حفظ التعديل').click();
      http.expectOne('/api/platform/centres/5/managers/3').flush({
        ...centre,
        managers: [{ ...centre.managers[0], fullName: 'أحمد علي', phone: '01011112222' }],
      });
      await harness.fixture.whenStable();
      expect(el.querySelector('.edit-manager')).toBeNull();
      expect(rows(managersSection(el))[0][0]).toBe('أحمد علي');
      expect(managersSection(el).querySelector('[role="status"]')!.textContent).toContain(
        'أحمد علي',
      );
    });

    it('resets a manager’s password after confirmation, and shows the temporary one once', async () => {
      const { harness, el } = await openDetail('managers');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
      const reset = () => button(managersSection(el), 'إعادة تعيين كلمة المرور').click();
      const panel = () => el.querySelector('app-temporary-password');
      reset();
      await harness.fixture.whenStable();
      expect(ask.mock.calls[0][0]).toContain('أحمد');
      http.expectNone('/api/platform/centres/5/managers/3/password');

      ask.mockResolvedValue(true);
      reset();
      await harness.fixture.whenStable();
      const post = http.expectOne('/api/platform/centres/5/managers/3/password');
      expect([post.request.method, post.request.body]).toEqual(['POST', null]);
      post.flush({ password: 'abcd-2345-efgh' });
      await harness.fixture.whenStable();
      expect(panel()!.querySelector('h3')!.textContent).toContain('أحمد');
      expect(panel()!.querySelector('code')!.textContent!.trim()).toBe('abcd-2345-efgh');

      // It is gone for good once the tab is left.
      const tab = (label: string) =>
        Array.from(el.querySelectorAll<HTMLElement>('[role="tab"]')).find(
          (t) => t.textContent!.trim() === label,
        )!;
      tab('البيانات').click();
      await harness.fixture.whenStable();
      tab('المديرون').click();
      await harness.fixture.whenStable();
      expect(managersSection(el)).not.toBeNull();
      expect(panel()).toBeNull();

      reset();
      await harness.fixture.whenStable();
      http
        .expectOne('/api/platform/centres/5/managers/3/password')
        .flush(null, { status: 404, statusText: 'Not Found' });
      await harness.fixture.whenStable();
      expect(managersSection(el).querySelector('[role="alert"]')!.textContent).toContain(
        'غير موجود',
      );
      expect(panel()).toBeNull();
    });

    it('stops a manager after confirmation, warning that nobody else manages the centre', async () => {
      const { harness, el } = await openDetail('managers');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(managersSection(el), 'إيقاف').click();
      await harness.fixture.whenStable();
      expect(ask.mock.calls[0][0]).toContain('آخر مدير نشط');
      const put = http.expectOne('/api/platform/centres/5/managers/3/active');
      expect(put.request.body).toEqual({ active: false });
      put.flush({ ...centre, managers: [{ ...centre.managers[0], isActive: false }] });
      await harness.fixture.whenStable();

      // Bringing one back needs no confirmation.
      button(managersSection(el), 'تفعيل').click();
      const back = http.expectOne('/api/platform/centres/5/managers/3/active');
      expect(back.request.body).toEqual({ active: true });
      back.flush(centre);
      expect(ask).toHaveBeenCalledTimes(1);
    });

    it('hands the centre to another manager as its owner', async () => {
      const { harness, el } = await openDetail('managers');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(managersSection(el), 'اجعله المدير الماستر الأساسي').click();
      await harness.fixture.whenStable();
      expect(ask.mock.calls[0][0]).toContain('يبقى مديرًا ماستر');
      const put = http.expectOne('/api/platform/centres/5/managers/3/owner');
      expect(put.request.method).toBe('PUT');
      put.flush({ ...centre, managers: [{ ...centre.managers[0], isOwner: true }] });
      await harness.fixture.whenStable();
      const manager = el.querySelector('tr[data-manager="3"]')!;
      expect(manager.querySelector('.badge.owner')!.textContent!.trim()).toBe(
        'المدير الماستر الأساسي',
      );
      expect(manager.querySelector('button.make-owner')).toBeNull();
      expect(managersSection(el).querySelector('[role="status"]')!.textContent).toContain(
        'أصبح أحمد المدير الماستر الأساسي',
      );
    });

    it('deletes a manager only after confirmation, and says why one must stay', async () => {
      const { harness, el } = await openDetail('managers');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
      button(managersSection(el), 'حذف').click();
      await harness.fixture.whenStable();
      http.expectNone('/api/platform/centres/5/managers/3');

      ask.mockResolvedValue(true);
      button(managersSection(el), 'حذف').click();
      await harness.fixture.whenStable();
      http
        .expectOne((r) => r.method === 'DELETE' && r.url === '/api/platform/centres/5/managers/3')
        .flush(
          { status: 409, errors: { id: ['has_records'] } },
          { status: 409, statusText: 'Conflict' },
        );
      await harness.fixture.whenStable();
      expect(managersSection(el).querySelector('[role="alert"]')!.textContent).toContain(
        'يمكنك إيقافه',
      );

      button(managersSection(el), 'حذف').click();
      await harness.fixture.whenStable();
      http.expectOne('/api/platform/centres/5/managers/3').flush({ ...centre, managers: [] });
      await harness.fixture.whenStable();
      expect(managersSection(el).querySelector('[role="alert"]')).toBeNull();
      expect(rows(managersSection(el))).toEqual([['لا يوجد مدير بعد.']]);
    });

    describe('for a view-only account', () => {
      beforeEach(() => signInAs('PlatformViewer'));

      it('shows the centre with a note, and no way to change its details, plan or status', async () => {
        const { harness, el } = await openDetail();
        expect(el.querySelector('.read-only-note')!.textContent).toContain('للمشاهدة فقط');
        expect(button(el, 'إيقاف السنتر')).toBeUndefined();
        const name = el.querySelector<HTMLInputElement>('#centre-name')!;
        expect(name.value).toBe('سنتر النور');
        for (const id of ['#centre-name', '#centre-phone', '#centre-address']) {
          expect(el.querySelector<HTMLInputElement>(id)!.disabled).toBe(true);
        }
        expect(button(el, 'حفظ البيانات')).toBeUndefined();

        tab(el, 'الخطة').click();
        await harness.fixture.whenStable();
        expect(el.querySelector<HTMLSelectElement>('#centre-plan')!.disabled).toBe(true);
        expect(button(el, 'حفظ الخطة')).toBeUndefined();
      });

      it('lists the domains and the managers without their actions or forms', async () => {
        const { harness, el } = await openDetail('domains');
        expect(rows(domainsSection(el)).length).toBe(2);
        expect(domainsSection(el).querySelector('button')).toBeNull();
        expect(domainsSection(el).querySelector('form')).toBeNull();

        tab(el, 'المديرون').click();
        await harness.fixture.whenStable();
        expect(rows(managersSection(el))[0][0]).toContain('أحمد');
        expect(managersSection(el).querySelector('button')).toBeNull();
        expect(managersSection(el).querySelector('form')).toBeNull();
      });

      it('shows the features and the limits as they are, with nothing to switch or save', async () => {
        const { harness, el } = await openDetail('features');
        const box = el.querySelector<HTMLInputElement>('tr[data-key="attendance"] input')!;
        expect(box.checked).toBe(true);
        expect(box.disabled).toBe(true);

        tab(el, 'الحدود').click();
        await harness.fixture.whenStable();
        flushTab('limits');
        await harness.fixture.whenStable();
        const students = el.querySelector('tr[data-key="students"]')!;
        expect(students.querySelector('input')).toBeNull();
        expect(students.textContent).toContain('5');
        expect(button(el, 'حفظ الحدود')).toBeUndefined();
        expect(el.textContent).toContain('الحد يمنع إضافة عناصر جديدة فقط');
      });

      it('shows the look locked, its sections still open', async () => {
        const { harness, el } = await openDetail('branding');
        const lock = el.querySelector<HTMLFieldSetElement>('fieldset.branding-lock')!;
        expect(lock.disabled).toBe(true);
        // It opens on the ready themes, each one inside the lock.
        const pick = el.querySelector('.ready-theme button.theme-option');
        expect(pick).not.toBeNull();
        expect(lock.contains(pick)).toBe(true);
        expect(el.querySelector('.save-row')).toBeNull();

        const fonts = Array.from(
          el.querySelectorAll<HTMLButtonElement>('.branding-tabs [role="tab"]'),
        ).find((t) => t.textContent!.trim() === 'الخطوط')!;
        fonts.click();
        await harness.fixture.whenStable();
        expect(fonts.getAttribute('aria-selected')).toBe('true');
        expect(el.querySelector<HTMLFieldSetElement>('fieldset.branding-lock')!.disabled).toBe(
          true,
        );
      });
    });
  });
});
