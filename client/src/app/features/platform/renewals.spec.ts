import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DOCUMENT } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import {
  AuditItem,
  BillingSettings,
  CentreBilling,
  CentreBillingRow,
  CentreReceipt,
  PlatformCentreSummary,
  SubscriptionState,
} from '../../core/api/models';
import { defaultBranding } from '../../core/branding';
import { PlatformBrandingService } from '../../core/platform-branding.service';
import { auditActionName, describeAudit } from '../../shared/audit';
import { Clock } from '../../shared/clock';
import { signInAs, type } from '../../testing/test-helpers';
import { PlatformBillingPage } from './billing.page';
import { BillingSettingsComponent } from './billing-settings';
import { CentreBillingComponent, monthEnd, periodEnd } from './centre-billing';
import { CentreReceiptPage } from './centre-receipt.page';
import { PlatformCentreDetailPage } from './centre-detail.page';
import { PlatformCentresPage } from './centres.page';

/** The text as read, money's fixed spaces included as plain ones. */
const text = (el: Element | null | undefined) => el!.textContent!.replace(/\s+/g, ' ').trim();
const button = (el: Element, label: string) =>
  Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => text(b) === label);

const summary: CentreBillingRow = {
  centreId: 5,
  slug: 'alnoor',
  name: 'سنتر النور',
  status: 1,
  planCode: 'basic',
  state: 2,
  periodPlanCode: 'full',
  periodPricePiasters: 600000,
  coveredUntil: '2027-01-01',
  daysLeft: 9,
  owedPiasters: 0,
  lastPaymentOn: null,
  lastPaymentPiasters: null,
};

const billing: CentreBilling = {
  summary,
  renewal: {
    planId: 2,
    planCode: 'full',
    pricePiasters: 600000,
    startsOn: '2027-01-02',
    endsOn: '2028-01-01',
    months: 12,
    days: 365,
  },
  periods: [
    {
      id: 7,
      planId: 2,
      planCode: 'full',
      pricePiasters: 600000,
      startsOn: '2026-01-02',
      endsOn: '2027-01-01',
      notes: 'سنوي',
    },
  ],
  payments: [
    {
      id: 9,
      amountPiasters: 20000,
      paidOn: '2026-12-05',
      method: 3,
      reference: 'IP-1',
      notes: null,
      recordedByName: 'مدير المنصة',
    },
  ],
};

describe('renewing a centre’s subscription', () => {
  let http: HttpTestingController;
  const scrolled = vi.fn();

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'billing', component: PlatformBillingPage },
          { path: 'centres', component: PlatformCentresPage },
          { path: 'centres/:id', component: PlatformCentreDetailPage },
          { path: 'centres/:id/payments/:paymentId', component: CentreReceiptPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-23' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    scrolled.mockReset();
    Element.prototype.scrollIntoView = scrolled;
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  async function openTab(value: CentreBilling = billing, inputs: Record<string, unknown> = {}) {
    const fixture = TestBed.createComponent(CentreBillingComponent);
    const opened = vi.fn();
    fixture.componentInstance.renewOpened.subscribe(opened);
    fixture.componentRef.setInput('centreId', 5);
    for (const [name, v] of Object.entries(inputs)) {
      fixture.componentRef.setInput(name, v);
    }
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
    http.expectOne('/api/platform/plans').flush([
      { id: 1, code: 'basic', name: 'Basic' },
      { id: 2, code: 'full', name: 'Full' },
    ]);
    http.expectOne('/api/platform/centres/5/billing').flush(value);
    await fixture.whenStable();
    return { fixture, el: fixture.nativeElement as HTMLElement, opened };
  }

  const value = (el: Element, id: string) => el.querySelector<HTMLInputElement>('#' + id)!.value;

  it('keeps the length when a period moves: months as months, else the same days', () => {
    expect(monthEnd('2027-01-31', 3)).toBe('2027-04-29');
    expect(periodEnd('2027-02-01', { months: 12, days: 365 })).toBe('2028-01-31');
    expect(periodEnd('2027-02-01', { months: null, days: 10 })).toBe('2027-02-10');
    expect(periodEnd('2027-02-01', null)).toBe('2027-02-28');
  });

  it('opens the form filled with the renewal, and one click saves it', async () => {
    const { fixture, el } = await openTab();
    button(el, 'تجديد')!.click();
    await fixture.whenStable();

    expect(text(el.querySelector('.period-form h3'))).toBe('تجديد الاشتراك');
    expect(document.activeElement).toBe(el.querySelector('.period-form h3'));
    expect(scrolled).toHaveBeenCalled();
    expect(value(el, 'period-plan')).toBe('2');
    expect(value(el, 'period-price')).toBe('6000');
    expect(value(el, 'period-start')).toBe('02/01/2027');
    expect(value(el, 'period-end')).toBe('01/01/2028');

    button(el, 'حفظ التجديد')!.click();
    const add = http.expectOne('/api/platform/centres/5/billing/periods');
    expect(add.request.method).toBe('POST');
    expect(add.request.body).toEqual({
      planId: 2,
      pricePiasters: 600000,
      startsOn: '2027-01-02',
      endsOn: '2028-01-01',
      notes: null,
    });
    add.flush({
      ...billing,
      renewal: { ...billing.renewal!, startsOn: '2028-01-02', endsOn: '2029-01-01' },
    });
    await fixture.whenStable();

    // The focus leaves the form, so a second press does not add the year after as well.
    const done = el.querySelector<HTMLElement>('.billing-done')!;
    expect(text(done)).toBe('تم تجديد الاشتراك حتى 01/01/2028.');
    expect(document.activeElement).toBe(done);
    expect(text(el.querySelector('.period-form h3'))).toBe('فترة جديدة');
    fixture.nativeElement.remove();
  });

  it('opens the renewal at once when the billing list asked for it, dropping an edit', async () => {
    const { fixture, el, opened } = await openTab(billing, { renew: true });
    expect(text(el.querySelector('.period-form h3'))).toBe('تجديد الاشتراك');
    expect(opened).toHaveBeenCalledTimes(1);

    button(el.querySelector('table.periods')!, 'تعديل')!.click();
    await fixture.whenStable();
    expect(text(el.querySelector('.period-form h3'))).toBe('تعديل الفترة');
    button(el, 'تجديد')!.click();
    await fixture.whenStable();
    expect(text(el.querySelector('.period-form h3'))).toBe('تجديد الاشتراك');
    expect(value(el, 'period-start')).toBe('02/01/2027');
    expect(value(el, 'period-notes')).toBe('');
    fixture.nativeElement.remove();
  });

  it('moves the end with a new start by the renewal’s length', async () => {
    const { fixture, el } = await openTab();
    const start = el.querySelector<HTMLInputElement>('#period-start')!;
    type(start, '01/02/2027');
    start.dispatchEvent(new Event('change'));
    start.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
    expect(value(el, 'period-end')).toBe('31/01/2028');
    fixture.nativeElement.remove();
  });

  it('offers no renewal without a period, nor to a view-only account', async () => {
    const none = await openTab({ ...billing, renewal: null, periods: [] });
    expect(button(none.el, 'تجديد')).toBeUndefined();
    expect(none.el.querySelector('.remind')).toBeNull();
    none.fixture.nativeElement.remove();

    const viewer = await openTab(billing, { readOnly: true, renew: true });
    expect(viewer.el.querySelector('button')).toBeNull();
    expect(viewer.el.querySelector('form')).toBeNull();
    // They may still open the receipt.
    expect(viewer.el.querySelector('table.centre-payments a')!.getAttribute('href')).toBe(
      '/centres/5/payments/9',
    );
    viewer.fixture.nativeElement.remove();
  });

  it('opens the reminder in WhatsApp, and says when no manager can be reached', async () => {
    const { fixture, el } = await openTab();
    const tab = { opener: {}, location: { href: '' }, close: vi.fn() };
    const open = vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
    const remind = el.querySelector<HTMLButtonElement>('button.remind')!;
    expect(text(remind)).toBe('تذكير على واتساب');

    remind.click();
    expect(open).toHaveBeenCalledWith('', '_blank');
    const sent = http.expectOne('/api/platform/centres/5/billing/reminder');
    expect(sent.request.method).toBe('POST');
    sent.flush({ phone: '201001234567', text: 'جدد يا أحمد', managerName: 'أحمد' });
    await fixture.whenStable();
    expect(tab.location.href).toBe(
      'https://wa.me/201001234567?text=' + encodeURIComponent('جدد يا أحمد'),
    );
    expect(text(el.querySelector('.billing-done'))).toBe('فُتحت رسالة التجديد للمدير أحمد.');

    remind.click();
    http
      .expectOne('/api/platform/centres/5/billing/reminder')
      .flush({ errors: { phone: ['no_manager_mobile'] } }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
    expect(tab.close).toHaveBeenCalled();
    expect(text(el.querySelector('.centre-billing-summary [role=alert]'))).toBe(
      'لا يوجد لأي مدير نشط في السنتر رقم موبايل يصلح لواتساب. أضف الرقم من تبويب "المديرون".',
    );
    expect(el.querySelector('.billing-done')).toBeNull();
    fixture.nativeElement.remove();
  });

  it('opens from the list’s link, then leaves the address so a reload does not repeat it', async () => {
    await signInAs('PlatformOperator');
    const harness = await RouterTestingHarness.create('/centres/5?tab=billing&renew=1');
    http.expectOne('/api/platform/centres/5').flush({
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
      domains: [],
      managers: [],
      createdAtUtc: '2026-12-01T10:00:00Z',
      updatedAtUtc: null,
    });
    await harness.fixture.whenStable();
    http.match('/api/platform/plans').forEach((r) => r.flush([]));
    http.expectOne('/api/platform/centres/5/billing').flush(billing);
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/centres/5?tab=billing');
    const el = harness.routeNativeElement!;
    expect(text(el.querySelector('.period-form h3'))).toBe('تجديد الاشتراك');
    expect(value(el, 'period-start')).toBe('02/01/2027');
  });

  describe('on the billing list', () => {
    async function open() {
      const harness = await RouterTestingHarness.create('/billing');
      http.expectOne('/api/platform/billing').flush({
        today: '2026-12-23',
        receivedThisMonthPiasters: 0,
        renewalsDue: 0,
        renewalsDuePiasters: 0,
        centres: [
          summary,
          { ...summary, centreId: 6, name: 'سنتر جديد', state: 0, daysLeft: null },
        ],
      });
      await harness.fixture.whenStable();
      return harness.routeNativeElement!;
    }

    it('offers to renew the centres that have a period', async () => {
      await signInAs('PlatformOperator');
      const el = await open();
      const renew = el.querySelector<HTMLAnchorElement>('tr[data-centre="5"] a.renew')!;
      expect(text(renew)).toBe('تجديد');
      expect(renew.getAttribute('aria-label')).toBe('تجديد اشتراك سنتر النور');
      expect(renew.getAttribute('href')).toBe('/centres/5?tab=billing&renew=1');
      expect(el.querySelector('tr[data-centre="6"] a.renew')).toBeNull();
    });

    it('offers nothing to a view-only account', async () => {
      await signInAs('PlatformViewer');
      const el = await open();
      expect(el.querySelectorAll('tbody tr').length).toBe(2);
      expect(el.querySelector('a.renew')).toBeNull();
    });
  });

  it('marks centres ending soon or expired in the centres list, leading to their subscription', async () => {
    const centre = (
      id: number,
      state: SubscriptionState,
      daysLeft: number | null,
    ): PlatformCentreSummary => ({
      id,
      slug: 'c' + id,
      name: 'سنتر ' + id,
      status: 1,
      planCode: 'basic',
      planName: 'Basic',
      primaryHostName: null,
      limits: [],
      lastActivityUtc: null,
      subscription: { state, daysLeft },
    });
    const harness = await RouterTestingHarness.create('/centres');
    http
      .expectOne('/api/platform/centres')
      .flush([
        centre(1, 1, 40),
        centre(2, 2, 9),
        centre(3, 3, -3),
        centre(4, 0, null),
        centre(5, 4, 30),
      ]);
    http.expectOne('/api/platform/backup').flush({ overdue: false });
    await harness.fixture.whenStable();
    const badges = Array.from(
      harness.routeNativeElement!.querySelectorAll<HTMLAnchorElement>('a.subscription-note'),
    );
    expect(badges.map((b) => [text(b), b.getAttribute('href')])).toEqual([
      ['الاشتراك: باقي 9 أيام', '/centres/2?tab=billing'],
      ['الاشتراك: انتهى منذ 3 أيام', '/centres/3?tab=billing'],
    ]);
    expect(badges[0].classList).toContain('warning');
    expect(badges[1].classList).toContain('negative');
  });

  describe('a payment’s receipt', () => {
    const receipt: CentreReceipt = {
      number: 9,
      issuerName: 'شركة التعليم',
      centreName: 'سنتر النور',
      centrePhone: '01001234567',
      centreAddress: '12 شارع النصر',
      amountPiasters: 125050,
      paidOn: '2026-12-05',
      method: 3,
      reference: 'IP-1',
      recordedByName: 'مدير المنصة',
      periods: [
        {
          planCode: 'basic',
          startsOn: '2026-11-02',
          endsOn: '2026-12-01',
          pricePiasters: 50000,
          amountPiasters: 30000,
        },
        {
          planCode: 'full',
          startsOn: '2026-12-02',
          endsOn: '2027-01-01',
          pricePiasters: 90000,
          amountPiasters: 90000,
        },
      ],
      aheadPiasters: 5050,
    };

    async function open(r: CentreReceipt = receipt) {
      TestBed.inject(PlatformBrandingService).look.set({
        ...defaultBranding,
        logoUrl: '/api/platform/branding/logo?v=2',
        receiptFooter: 'شكرًا لتعاملكم معنا',
      });
      const harness = await RouterTestingHarness.create('/centres/5/payments/9');
      http.expectOne('/api/platform/centres/5/billing/payments/9').flush(r);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('shows the platform’s look, the centre, the periods covered and the amount in words', async () => {
      const { el } = await open();
      const sheet = el.querySelector('article')!;
      expect(sheet.querySelector('img')!.getAttribute('src')).toBe(
        '/api/platform/branding/logo?v=2',
      );
      expect(text(sheet.querySelector('.issuer'))).toBe('شركة التعليم');
      expect(text(sheet.querySelector('h1'))).toBe('إيصال رقم 9');
      const details = Array.from(sheet.querySelectorAll('dt')).map((dt) => [
        text(dt),
        text(dt.nextElementSibling),
      ]);
      expect(details).toEqual([
        ['السنتر', 'سنتر النور'],
        ['العنوان', '12 شارع النصر'],
        ['التليفون', '01001234567'],
        ['تاريخ الدفع', '05/12/2026'],
        ['طريقة الدفع', 'إنستاباي'],
        ['رقم العملية', 'IP-1'],
        ['استلم المبلغ', 'مدير المنصة'],
      ]);
      const cells = Array.from(sheet.querySelectorAll('tbody tr')).map((tr) =>
        Array.from(tr.querySelectorAll('td')).map(text),
      );
      expect(cells).toEqual([
        ['من 02/11/2026 إلى 01/12/2026', 'الأساسية', '500 ج.م', '300 ج.م'],
        ['من 02/12/2026 إلى 01/01/2027', 'الكاملة', '900 ج.م', '900 ج.م'],
        ['مدفوع مقدمًا لفترة قادمة', '—', '—', '50.50 ج.م'],
      ]);
      expect(text(sheet.querySelector('.total'))).toBe('الإجمالي: 1,250.50 ج.م');
      expect(text(sheet.querySelector('.in-words'))).toContain('ألف ومائتان وخمسون');
      expect(text(sheet.querySelector('.footer'))).toBe('شكرًا لتعاملكم معنا');
      expect(el.querySelector('.no-print a')!.getAttribute('href')).toBe('/centres/5?tab=billing');
    });

    it('prints on A4 while it is open, and leaves other pages alone', async () => {
      const { harness, el } = await open();
      const styles = () =>
        Array.from(TestBed.inject(DOCUMENT).head.querySelectorAll('style'))
          .map((s) => s.textContent)
          .filter((s) => s!.includes('@page') && s!.includes('A4'));
      expect(styles().length).toBe(1);
      const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
      button(el, 'طباعة')!.click();
      expect(print).toHaveBeenCalledTimes(1);
      await harness.navigateByUrl('/centres');
      http.expectOne('/api/platform/centres').flush([]);
      http.expectOne('/api/platform/backup').flush({ overdue: false });
      expect(styles().length).toBe(0);
    });

    it('without an issuer uses the platform’s title and tells a super admin where to write it', async () => {
      await signInAs('PlatformSuperAdmin');
      const { el } = await open({ ...receipt, issuerName: null, reference: null });
      expect(text(el.querySelector('.issuer'))).toBe('إدارة المنصة');
      const hint = el.querySelector('.issuer-hint')!;
      expect(hint.classList).toContain('no-print');
      expect(hint.querySelector('a')!.getAttribute('href')).toBe('/platform-settings');
      expect(text(el.querySelector('dl'))).not.toContain('رقم العملية');
    });

    it('says so when there is no such payment', async () => {
      const harness = await RouterTestingHarness.create('/centres/5/payments/9');
      http
        .expectOne('/api/platform/centres/5/billing/payments/9')
        .flush(null, { status: 404, statusText: 'Not Found' });
      await harness.fixture.whenStable();
      expect(harness.routeNativeElement!.querySelector('[role=alert]')).not.toBeNull();
      expect(harness.routeNativeElement!.querySelector('article')).toBeNull();
    });
  });

  describe('what receipts and reminders say', () => {
    const settings: BillingSettings = {
      issuerName: null,
      template: 'أهلًا {اسم_المدير}\nحتى {تاريخ_الانتهاء}\n{اسم_الجهة}',
      isDefault: true,
      defaultTemplate: 'أهلًا {اسم_المدير}\nحتى {تاريخ_الانتهاء}\n{اسم_الجهة}',
      placeholders: ['{اسم_المدير}', '{تاريخ_الانتهاء}', '{اسم_الجهة}'],
    };

    async function open(start: BillingSettings = settings) {
      const fixture = TestBed.createComponent(BillingSettingsComponent);
      fixture.detectChanges();
      http.expectOne('/api/platform/billing/settings').flush(start);
      await fixture.whenStable();
      return { fixture, el: fixture.nativeElement as HTMLElement };
    }

    it('saves the issuer and the wording together, with a live preview', async () => {
      const { fixture, el } = await open();
      const save = () => button(el, 'حفظ')!;
      expect(save().disabled).toBe(true);
      expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);

      type(el.querySelector<HTMLInputElement>('#issuer-name')!, 'شركة التعليم');
      const box = el.querySelector<HTMLTextAreaElement>('textarea')!;
      type(box, 'جدد يا ');
      await fixture.whenStable();
      box.setSelectionRange(7, 7);
      button(el, 'اسم المدير')!.click();
      await fixture.whenStable();
      expect(box.value).toBe('جدد يا {اسم_المدير}');
      expect(text(el.querySelector('.reminder-preview'))).toBe('جدد يا أحمد محمود');
      expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);

      save().click();
      const put = http.expectOne('/api/platform/billing/settings');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({
        issuerName: 'شركة التعليم',
        template: 'جدد يا {اسم_المدير}',
      });
      put.flush({
        ...settings,
        issuerName: 'شركة التعليم',
        template: 'جدد يا {اسم_المدير}',
        isDefault: false,
      });
      await fixture.whenStable();
      expect(text(el.querySelector('[role=status]'))).toBe('تم الحفظ.');
      expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);

      // Back to the default wording: put in the box, saved like any change.
      button(el, 'الرجوع للرسالة الأصلية')!.click();
      await fixture.whenStable();
      expect(box.value).toBe(settings.defaultTemplate);
      expect(text(el.querySelector('.reminder-preview'))).toContain('شركة التعليم');
      expect(save().disabled).toBe(false);
    });

    it('shows what the server refused beside its field', async () => {
      const { fixture, el } = await open();
      type(el.querySelector<HTMLInputElement>('#issuer-name')!, 'س');
      await fixture.whenStable();
      button(el, 'حفظ')!.click();
      http
        .expectOne('/api/platform/billing/settings')
        .flush({ errors: { issuerName: ['too_long'] } }, { status: 400, statusText: 'Bad' });
      await fixture.whenStable();
      expect(text(el.querySelector('.field-error'))).toBe('النص أطول من المسموح.');
      expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
    });
  });

  it('words the reminder and the settings in the trail', () => {
    const item = (action: string, details: object): AuditItem => ({
      id: 1,
      createdAtUtc: '2026-12-26T10:00:00Z',
      actorName: 'مالك المنصة',
      byPlatform: true,
      action,
      entityType: 'subscription',
      entityRef: null,
      details: JSON.stringify(details),
    });
    const sent = item('platform.billing_reminder_sent', {
      fullName: 'أحمد',
      coveredUntil: '2027-01-01',
    });
    expect(auditActionName(sent.action)).toBe('تذكير بتجديد الاشتراك');
    expect(describeAudit(sent)).toBe('أحمد، مغطى حتى 01/01/2027');
    const set = item('platform.billing_settings_set', { issuerName: 'شركة', isDefault: true });
    expect(auditActionName(set.action)).toBe('تعديل بيانات إيصالات السناتر ورسالة التجديد');
    expect(describeAudit(set)).toBe('شركة');
  });
});
