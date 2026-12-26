import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import {
  BillingOverview,
  CentreBilling,
  CentreBillingRow,
  PlatformPlan,
} from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { choose, type } from '../../testing/test-helpers';
import { PlatformBillingPage, daysLeftText } from './billing.page';
import { CentreBillingComponent, addDays, monthEnd } from './centre-billing';

const plans: PlatformPlan[] = [
  { id: 1, code: 'basic', name: 'Basic' },
  { id: 2, code: 'full', name: 'Full' },
];

function row(overrides: Partial<CentreBillingRow>): CentreBillingRow {
  return {
    centreId: 1,
    slug: 'alnoor',
    name: 'سنتر النور',
    status: 1,
    planCode: 'basic',
    state: 1,
    periodPlanCode: 'basic',
    periodPricePiasters: 50000,
    coveredUntil: '2027-02-01',
    daysLeft: 40,
    owedPiasters: 0,
    lastPaymentOn: '2026-12-01',
    lastPaymentPiasters: 50000,
    ...overrides,
  };
}

const overview: BillingOverview = {
  today: '2026-12-23',
  receivedThisMonthPiasters: 125050,
  renewalsDue: 2,
  renewalsDuePiasters: 150000,
  centres: [
    row({}),
    row({
      centreId: 2,
      name: 'سنتر المستقبل',
      state: 2,
      planCode: 'full',
      periodPlanCode: 'full',
      coveredUntil: '2027-01-02',
      daysLeft: 10,
      owedPiasters: 100000,
      lastPaymentOn: null,
      lastPaymentPiasters: null,
    }),
    row({
      centreId: 3,
      name: 'سنتر الأمل',
      state: 3,
      coveredUntil: '2026-12-20',
      daysLeft: -3,
      owedPiasters: -20000,
    }),
    row({
      centreId: 4,
      name: 'سنتر جديد',
      state: 0,
      periodPlanCode: null,
      periodPricePiasters: null,
      coveredUntil: null,
      daysLeft: null,
      lastPaymentOn: null,
      lastPaymentPiasters: null,
    }),
  ],
};

const text = (el: Element | null) => el!.textContent!.replace(/[^\S\u00a0]+/g, ' ').trim();
const rows = (el: Element) =>
  Array.from(el.querySelectorAll('tbody tr')).map((r) =>
    Array.from(r.querySelectorAll('td')).map((td) => text(td)),
  );

describe('platform billing', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'billing', component: PlatformBillingPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-23' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('words the days left and moves dates by days and months', () => {
    expect(daysLeftText(row({ daysLeft: 10 }))).toBe('باقي 10 أيام');
    expect(daysLeftText(row({ daysLeft: 1 }))).toBe('باقي يوم واحد');
    expect(daysLeftText(row({ daysLeft: 0 }))).toBe('ينتهي اليوم');
    expect(daysLeftText(row({ daysLeft: -2 }))).toBe('انتهى منذ يومين');
    expect(daysLeftText(row({ daysLeft: null }))).toBe('—');
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
    expect(monthEnd('2026-12-05')).toBe('2027-01-04');
    expect(monthEnd('2027-01-31')).toBe('2027-02-27');
    expect(monthEnd('2026-12-01')).toBe('2026-12-31');
  });

  it('lists every centre, the soonest to end first, with badges and the month’s totals', async () => {
    const harness = await RouterTestingHarness.create('/billing');
    http.expectOne('/api/platform/billing').flush(overview);
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;

    const stat = (s: Element) =>
      `${text(s.querySelector('.stat-label'))} ${text(s.querySelector('.stat-value'))}`;
    expect(Array.from(el.querySelectorAll('.stat')).map(stat)).toEqual([
      'المستلم هذا الشهر 1,250.50 ج.م',
      'تجديدات خلال 30 يومًا سنتران · 1,500 ج.م',
      'المستحق على السناتر 1,000 ج.م',
    ]);
    expect(rows(el)).toEqual([
      [
        'سنتر الأمل منتهي',
        'الأساسية',
        '20/12/2026',
        'انتهى منذ 3 أيام',
        'مدفوع مقدمًا 200 ج.م',
        '01/12/2026 · 500 ج.م',
        'تجديد',
      ],
      [
        'سنتر المستقبل ينتهي خلال 14 يومًا',
        'الكاملة',
        '02/01/2027',
        'باقي 10 أيام',
        '1,000 ج.م',
        'لا يوجد',
        'تجديد',
      ],
      [
        'سنتر النور',
        'الأساسية',
        '01/02/2027',
        'باقي 40 يومًا',
        '0 ج.م',
        '01/12/2026 · 500 ج.م',
        'تجديد',
      ],
      ['سنتر جديد بدون اشتراك', 'الأساسية', '—', '—', '0 ج.م', 'لا يوجد', ''],
    ]);
    expect(el.querySelector('tr[data-centre="3"] .pill')!.classList).toContain('negative');
    expect(el.querySelector('tr[data-centre="2"] .pill')!.classList).toContain('warning');
    expect(el.querySelector('tr[data-centre="2"] td.owed')!.classList).toContain('loss');
    expect(el.querySelector('tr[data-centre="2"] a')!.getAttribute('href')).toBe(
      '/centres/2?tab=billing',
    );

    choose(el.querySelector<HTMLSelectElement>('#billing-filter')!, 'ينتهي قريبًا أو منتهي');
    await harness.fixture.whenStable();
    expect(rows(el).map((r) => r[0])).toEqual([
      'سنتر الأمل منتهي',
      'سنتر المستقبل ينتهي خلال 14 يومًا',
    ]);
    choose(el.querySelector<HTMLSelectElement>('#billing-filter')!, 'بدون اشتراك');
    await harness.fixture.whenStable();
    expect(rows(el).map((r) => r[0])).toEqual(['سنتر جديد بدون اشتراك']);
  });

  describe('a centre’s subscription tab', () => {
    const billing: CentreBilling = {
      summary: row({
        centreId: 5,
        state: 2,
        daysLeft: 9,
        coveredUntil: '2027-01-01',
        owedPiasters: 30000,
      }),
      renewal: {
        planId: 1,
        planCode: 'basic',
        pricePiasters: 50000,
        startsOn: '2027-01-02',
        endsOn: '2027-02-01',
        months: 1,
        days: 31,
      },
      periods: [
        {
          id: 7,
          planId: 1,
          planCode: 'basic',
          pricePiasters: 50000,
          startsOn: '2026-12-02',
          endsOn: '2027-01-01',
          notes: 'شهري',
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

    async function open(value: CentreBilling = billing, readOnly = false) {
      const fixture = TestBed.createComponent(CentreBillingComponent);
      fixture.componentRef.setInput('centreId', 5);
      fixture.componentRef.setInput('readOnly', readOnly);
      fixture.detectChanges();
      http.expectOne('/api/platform/plans').flush(plans);
      http.expectOne('/api/platform/centres/5/billing').flush(value);
      await fixture.whenStable();
      return { fixture, el: fixture.nativeElement as HTMLElement };
    }

    it('shows where the centre stands, its periods and payments', async () => {
      const { el } = await open();
      expect(text(el.querySelector('#billing-summary-title'))).toBe('الاشتراك ينتهي خلال 14 يومًا');
      expect(
        Array.from(el.querySelectorAll('.centre-billing-summary dt')).map((dt) => [
          text(dt),
          text(dt.nextElementSibling),
        ]),
      ).toEqual([
        ['خطة الفترة', 'الأساسية'],
        ['مغطى حتى', '01/01/2027 · باقي 9 أيام'],
        ['المستحق', '300 ج.م'],
        ['آخر دفعة', '01/12/2026 · 500 ج.م'],
      ]);
      expect(rows(el.querySelector('table.periods')!)[0].slice(0, 5)).toEqual([
        '02/12/2026',
        '01/01/2027',
        'الأساسية',
        '500 ج.م',
        'شهري',
      ]);
      expect(rows(el.querySelector('table.centre-payments')!)[0].slice(0, 5)).toEqual([
        '05/12/2026',
        '200 ج.م',
        'إنستاباي',
        'IP-1',
        'مدير المنصة',
      ]);
    });

    it('shows a view-only account the periods and payments, without forms or actions', async () => {
      const { el } = await open(billing, true);
      expect(rows(el.querySelector('table.periods')!)[0]).toEqual([
        '02/12/2026',
        '01/01/2027',
        'الأساسية',
        '500 ج.م',
        'شهري',
      ]);
      // The receipt is theirs to open too.
      expect(rows(el.querySelector('table.centre-payments')!)[0].slice(5)).toEqual(['إيصال']);
      expect(el.querySelector('form')).toBeNull();
      expect(el.querySelector('button')).toBeNull();
    });

    it('offers the next period from the day after the last one, and adds it', async () => {
      const { fixture, el } = await open();
      const start = el.querySelector<HTMLInputElement>('#period-start')!;
      const end = el.querySelector<HTMLInputElement>('#period-end')!;
      expect(start.value).toBe('02/01/2027');
      expect(end.value).toBe('01/02/2027');
      expect(el.querySelector<HTMLInputElement>('#period-price')!.value).toBe('500');

      type(el.querySelector<HTMLInputElement>('#period-price')!, '٦٠٠');
      choose(el.querySelector<HTMLSelectElement>('#period-plan')!, 'الكاملة');
      type(el.querySelector<HTMLInputElement>('#period-notes')!, ' تجديد ');
      el.querySelector('form.period-form')!.dispatchEvent(new Event('submit'));
      const add = http.expectOne(
        (r) => r.method === 'POST' && r.url === '/api/platform/centres/5/billing/periods',
      );
      expect(add.request.body).toEqual({
        planId: 2,
        pricePiasters: 60000,
        startsOn: '2027-01-02',
        endsOn: '2027-02-01',
        notes: 'تجديد',
      });
      add.flush({ errors: { startsOn: ['overlaps'] } }, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();
      expect(text(el.querySelector('.period-form .field-error'))).toBe(
        'هذه الفترة تتداخل مع فترة أخرى لنفس السنتر.',
      );
    });

    it('edits a period in the same form', async () => {
      const { fixture, el } = await open();
      Array.from(el.querySelectorAll<HTMLButtonElement>('table.periods button'))
        .find((b) => text(b) === 'تعديل')!
        .click();
      await fixture.whenStable();
      expect(text(el.querySelector('.period-form h3'))).toBe('تعديل الفترة');
      expect(el.querySelector<HTMLInputElement>('#period-start')!.value).toBe('02/12/2026');
      type(el.querySelector<HTMLInputElement>('#period-price')!, '450.5');
      el.querySelector('form.period-form')!.dispatchEvent(new Event('submit'));
      const put = http.expectOne('/api/platform/centres/5/billing/periods/7');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toMatchObject({
        pricePiasters: 45050,
        startsOn: '2026-12-02',
        endsOn: '2027-01-01',
        notes: 'شهري',
      });
      put.flush(billing);
      await fixture.whenStable();
      expect(text(el.querySelector('.period-form h3'))).toBe('فترة جديدة');
    });

    it('records a payment with its method and reference, and removes one after asking', async () => {
      const { fixture, el } = await open();
      expect(el.querySelector('#centre-payment-reference')).toBeNull();
      type(el.querySelector<HTMLInputElement>('#centre-payment-amount')!, '250');
      choose(el.querySelector<HTMLSelectElement>('#centre-payment-method')!, 'تحويل بنكي');
      await fixture.whenStable();
      type(el.querySelector<HTMLInputElement>('#centre-payment-reference')!, ' TR-9 ');
      el.querySelector('form.centre-payment-form')!.dispatchEvent(new Event('submit'));
      const add = http.expectOne('/api/platform/centres/5/billing/payments');
      expect(add.request.body).toEqual({
        amountPiasters: 25000,
        paidOn: '2026-12-23',
        method: 4,
        reference: 'TR-9',
        notes: null,
      });
      add.flush(billing);
      await fixture.whenStable();
      expect(el.querySelector<HTMLInputElement>('#centre-payment-amount')!.value).toBe('');

      // Nothing typed: told, nothing sent.
      el.querySelector('form.centre-payment-form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
      expect(text(el.querySelector('.centre-payment-form .field-error'))).not.toBe('');

      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      Array.from(el.querySelectorAll<HTMLButtonElement>('table.centre-payments button'))
        .find((b) => text(b) === 'حذف')!
        .click();
      await fixture.whenStable();
      expect(ask).toHaveBeenCalledWith('حذف دفعة 200 ج.م بتاريخ 05/12/2026؟', 'حذف الدفعة');
      const remove = http.expectOne('/api/platform/centres/5/billing/payments/9');
      expect(remove.request.method).toBe('DELETE');
      remove.flush({ ...billing, payments: [] });
      await fixture.whenStable();
      expect(text(el.querySelector('table.centre-payments tbody'))).toBe(
        'لم يدفع السنتر شيئًا بعد.',
      );
    });
  });
});
