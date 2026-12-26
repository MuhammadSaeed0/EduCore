import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Charge, Payment, StudentBalance } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { PermissionKey } from '../../core/permissions';
import { choose, signInAs, type, exportButton, exportList } from '../../testing/test-helpers';
import { ChargesPage } from './charges.page';
import { PaymentFormPage } from './payment-form.page';
import { PaymentsPage } from './payments.page';
import { ReceiptPage } from './receipt.page';
import { useCentre } from '../../testing/centre';
import { CentreService } from '../../core/centre.service';

const charge = (
  id: number,
  month: string,
  remaining: number,
  extra: Partial<Charge> = {},
): Charge => ({
  id,
  studentId: 7,
  studentName: 'سارة محمود',
  groupId: 5,
  groupName: 'رياضيات أولى',
  month,
  amountPiasters: 30000,
  discountPiasters: 0,
  discountReason: null,
  netPiasters: 30000,
  paidPiasters: 30000 - remaining,
  remainingPiasters: remaining,
  ...extra,
});

const balance: StudentBalance = {
  studentId: 7,
  studentName: 'سارة محمود',
  netPiasters: 90000,
  paidPiasters: 40000,
  duePiasters: 20000,
  upcomingPiasters: 30000,
  charges: [
    charge(3, '2027-01-01', 30000),
    charge(1, '2026-11-01', 0),
    charge(2, '2026-12-01', 20000),
  ],
  recentPayments: [],
  siblings: [],
  moreSiblings: false,
  siblingDiscount: null,
  familyDuePiasters: 20000,
};

const payment: Payment = {
  id: 40,
  receiptNumber: 17,
  studentId: 7,
  studentName: 'سارة محمود',
  amountPiasters: 25000,
  paidOn: '2026-12-13',
  method: 1,
  reference: null,
  notes: null,
  recordedByName: 'موظف الاستقبال',
  createdAtUtc: '2026-12-13T10:00:00Z',
  isVoided: false,
  voidedAtUtc: null,
  voidedByName: null,
  voidReason: null,
  allocations: [
    {
      chargeId: 2,
      groupId: 5,
      groupName: 'رياضيات أولى',
      month: '2026-12-01',
      amountPiasters: 20000,
      refundedPiasters: 0,
      chargeRemainingPiasters: 10000,
    },
    {
      chargeId: 3,
      groupId: 5,
      groupName: 'رياضيات أولى',
      month: '2027-01-01',
      amountPiasters: 5000,
      refundedPiasters: 0,
      chargeRemainingPiasters: 25000,
    },
  ],
  refundedPiasters: 0,
  refunds: [],
};

describe('billing pages', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'charges', component: ChargesPage },
          { path: 'payments', component: PaymentsPage },
          { path: 'payments/new', component: PaymentFormPage },
          { path: 'payments/:id', component: ReceiptPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text)!;
  const amountInputs = (el: HTMLElement) =>
    Array.from(el.querySelectorAll<HTMLInputElement>('input.amount'));

  describe('payment form', () => {
    async function openForm() {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/payments/new?studentId=7');
      http.expectOne('/api/students/7/balance').flush(balance);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('splits the amount over unpaid months, oldest first, and opens the receipt', async () => {
      const { harness, el } = await openForm();
      const rows = Array.from(el.querySelectorAll('tbody tr')).map(
        (r) => r.querySelector('td')!.textContent,
      );
      expect(rows).toEqual(['ديسمبر 2026', 'يناير 2027']);

      type(el.querySelector('#payment-total')!, '250');
      await harness.fixture.whenStable();
      expect(amountInputs(el).map((i) => i.value)).toEqual(['200', '50']);
      expect(el.querySelector('.total')!.textContent).toContain('250\u00a0ج.م');

      type(el.querySelector('#payment-notes')!, ' نقدًا ');
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      const request = http.expectOne('/api/payments');
      expect(request.request.body).toEqual({
        studentId: 7,
        paidOn: '2026-12-13',
        method: 1,
        reference: null,
        notes: 'نقدًا',
        allocations: [
          { chargeId: 2, amountPiasters: 20000 },
          { chargeId: 3, amountPiasters: 5000 },
        ],
      });
      request.flush(payment);
      await harness.fixture.whenStable();
      http.expectOne('/api/payments/40').flush(payment);
      await harness.fixture.whenStable();
      expect(harness.routeNativeElement!.querySelector('h1')!.textContent).toContain('17');
    });

    it('starts on cash and asks for a reference only for other methods', async () => {
      const { harness, el } = await openForm();
      const method = el.querySelector<HTMLSelectElement>('#payment-method')!;
      expect(method.selectedOptions[0].textContent!.trim()).toBe('نقدي');
      expect(Array.from(method.options).map((o) => o.textContent!.trim())).toEqual([
        'نقدي',
        'فودافون كاش أو محفظة',
        'إنستاباي',
        'تحويل بنكي',
        'طريقة أخرى',
      ]);
      expect(el.querySelector('#payment-reference')).toBeNull();

      choose(method, 'فودافون كاش أو محفظة');
      await harness.fixture.whenStable();
      const reference = el.querySelector<HTMLInputElement>('#payment-reference')!;
      expect(reference.maxLength).toBe(100);
      type(reference, ' VF-123 ');
      type(el.querySelector('#payment-total')!, '250');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      const request = http.expectOne('/api/payments');
      expect(request.request.body).toMatchObject({ method: 2, reference: 'VF-123' });
      request.flush({ ...payment, method: 2, reference: 'VF-123' });
      await harness.fixture.whenStable();
      http.expectOne('/api/payments/40').flush({ ...payment, method: 2, reference: 'VF-123' });
      await harness.fixture.whenStable();
    });

    it('drops a reference typed before going back to cash', async () => {
      const { harness, el } = await openForm();
      const method = el.querySelector<HTMLSelectElement>('#payment-method')!;
      choose(method, 'إنستاباي');
      await harness.fixture.whenStable();
      type(el.querySelector('#payment-reference')!, 'IP-9');
      choose(method, 'نقدي');
      await harness.fixture.whenStable();
      expect(el.querySelector('#payment-reference')).toBeNull();
      type(el.querySelector('#payment-total')!, '100');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      const request = http.expectOne('/api/payments');
      expect(request.request.body).toMatchObject({ method: 1, reference: null });
      request.flush(payment);
      await harness.fixture.whenStable();
      http.expectOne('/api/payments/40').flush(payment);
      await harness.fixture.whenStable();
    });

    it('lets the split be changed by hand and checks each line before sending', async () => {
      const { harness, el } = await openForm();
      type(amountInputs(el)[1], '120.5');
      await harness.fixture.whenStable();
      expect(el.querySelector<HTMLInputElement>('#payment-total')!.value).toBe('120.5');

      type(amountInputs(el)[0], '250');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      await harness.fixture.whenStable();
      http.expectNone('/api/payments');
      expect(el.querySelector('.field-error')!.textContent).toBe('أكبر من الباقي.');
    });

    it('says when the amount is more than what is owed', async () => {
      const { harness, el } = await openForm();
      type(el.querySelector('#payment-total')!, '600');
      await harness.fixture.whenStable();
      expect(el.querySelector('[role=alert]')!.textContent).toContain(
        'المبلغ أكبر من المستحق بـ 100\u00a0ج.م',
      );
    });

    it('asks for an amount', async () => {
      const { harness, el } = await openForm();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      await harness.fixture.whenStable();
      http.expectNone('/api/payments');
      expect(el.querySelector('[role=alert]')!.textContent).toBe('اكتب المبلغ المدفوع.');
    });

    it('shows a conflict in Arabic and reloads what is still owed', async () => {
      const { harness, el } = await openForm();
      type(el.querySelector('#payment-total')!, '100');
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      http
        .expectOne('/api/payments')
        .flush(
          { errors: { allocations: ['exceeds_remaining'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      http.expectOne('/api/students/7/balance').flush(balance);
      await harness.fixture.whenStable();
      expect(el.querySelector('[role=alert]')!.textContent).toContain(
        'المبلغ أكبر من الباقي على الاشتراك.',
      );
    });

    it('asks for the student first when none is given', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/payments/new');
      expect(harness.routeNativeElement!.querySelector('app-student-picker')).not.toBeNull();
    });
  });

  describe('receipt', () => {
    async function openReceipt(
      role: 'Manager' | 'Employee',
      value: Payment = payment,
      permissions?: PermissionKey[],
    ) {
      await signInAs(role, permissions);
      const harness = await RouterTestingHarness.create('/payments/40');
      http.expectOne('/api/payments/40').flush(value);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('shows the centre, the months paid and the total, without void for employees', async () => {
      const { el } = await openReceipt('Employee');
      expect(el.querySelector('.centre-name')!.textContent).toBe('سنتر النور');
      const rows = Array.from(el.querySelectorAll('.receipt tbody tr')).map((r) =>
        Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
      );
      expect(rows).toEqual([
        ['ديسمبر 2026', 'رياضيات أولى', '200\u00a0ج.م'],
        ['يناير 2027', 'رياضيات أولى', '50\u00a0ج.م'],
      ]);
      expect(el.querySelector('.receipt .total')!.textContent).toContain('250\u00a0ج.م');
      expect(el.querySelector('#void-reason')).toBeNull();
      expect(el.querySelector('.payment-method')!.textContent!.trim()).toBe('نقدي');
      expect(el.querySelector('.payment-reference')).toBeNull();
    });

    it('lets an employee given the permission void a receipt, and hides another payment without payments', async () => {
      const { el } = await openReceipt('Employee', payment, ['void_receipts']);
      expect(el.querySelector('#void-reason')).not.toBeNull();
      expect(el.textContent).not.toContain('دفعة أخرى');
    });

    it('shows how it was paid and the transfer reference', async () => {
      const { el } = await openReceipt('Employee', {
        ...payment,
        method: 4,
        reference: 'TRX-88',
      });
      expect(el.querySelector('.payment-method')!.textContent!.trim()).toBe('تحويل بنكي');
      expect(el.querySelector('.payment-reference')!.textContent!.trim()).toBe('TRX-88');
    });

    it('shows the logo, contact line, amount in words and footer of the centre', async () => {
      useCentre(undefined, { logoUrl: '/api/centre/logo?v=3', receiptFooter: 'شكرًا لثقتكم' });
      const { el } = await openReceipt('Employee');
      expect(el.querySelector<HTMLImageElement>('.receipt img.logo')!.getAttribute('src')).toBe(
        '/api/centre/logo?v=3',
      );
      expect(el.querySelector('.receipt .contact')!.textContent).toBe(
        '12 شارع النيل، الجيزة · 0221234567',
      );
      expect(el.querySelector('.receipt .in-words')!.textContent).toBe(
        'فقط مائتان وخمسون جنيهًا لا غير',
      );
      expect(el.querySelector('.receipt .footer')!.textContent).toBe('شكرًا لثقتكم');
    });

    it('leaves out what the centre has not set, and the words for other currencies', async () => {
      useCentre();
      const centres = TestBed.inject(CentreService);
      centres.centre.update((c) => ({ ...c!, currency: 'USD', phone: null, address: null }));
      const { el } = await openReceipt('Employee');
      expect(el.querySelector('.receipt img.logo')).toBeNull();
      expect(el.querySelector('.receipt .contact')).toBeNull();
      expect(el.querySelector('.receipt .in-words')).toBeNull();
      expect(el.querySelector('.receipt .footer')).toBeNull();
    });

    it('prints on the paper chosen and remembers the choice on this device', async () => {
      localStorage.removeItem('educore.receiptPaper');
      const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
      const { harness, el } = await openReceipt('Employee');
      const paper = el.querySelector<HTMLSelectElement>('.receipt-toolbar select')!;
      expect(paper.value).toBe('a5');
      expect(el.querySelector('.receipt')!.classList).not.toContain('thermal');

      button(el, 'طباعة').click();
      const pageStyle = () =>
        Array.from(document.head.querySelectorAll('style')).find((s) =>
          s.textContent!.includes('@page'),
        );
      expect(pageStyle()!.textContent).toContain('A5');

      choose(paper, 'طابعة إيصالات 80 مم');
      await harness.fixture.whenStable();
      expect(el.querySelector('.receipt')!.classList).toContain('thermal');
      expect(localStorage.getItem('educore.receiptPaper')).toBe('thermal');
      button(el, 'طباعة').click();
      expect(pageStyle()!.textContent).toContain('80mm');
      expect(print).toHaveBeenCalledTimes(2);

      harness.fixture.destroy();
      expect(pageStyle()).toBeUndefined();
      localStorage.removeItem('educore.receiptPaper');
    });

    it('lets a manager void it with a reason after confirming', async () => {
      const { harness, el } = await openReceipt('Manager');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);

      button(el, 'إلغاء الإيصال').click();
      await harness.fixture.whenStable();
      expect(el.querySelector('#void-title ~ [role=alert]')!.textContent).toBe('اكتب سبب الإلغاء.');
      expect(ask).not.toHaveBeenCalled();

      type(el.querySelector('#void-reason')!, 'مبلغ مكرر');
      button(el, 'إلغاء الإيصال').click();
      await harness.fixture.whenStable();
      const request = http.expectOne('/api/payments/40/void');
      expect(request.request.body).toEqual({ reason: 'مبلغ مكرر' });
      request.flush({
        ...payment,
        isVoided: true,
        voidedByName: 'المدير',
        voidReason: 'مبلغ مكرر',
      });
      await harness.fixture.whenStable();
      expect(el.querySelector('h1 .badge')!.textContent).toBe('ملغي');
      expect(el.textContent).toContain('السبب: مبلغ مكرر');
      expect(el.querySelector('#void-reason')).toBeNull();
    });

    const refundedPayment: Payment = {
      ...payment,
      allocations: [
        { ...payment.allocations[0], refundedPiasters: 5000, chargeRemainingPiasters: 15000 },
        payment.allocations[1],
      ],
      refundedPiasters: 5000,
      refunds: [
        {
          id: 3,
          chargeId: 2,
          groupName: 'رياضيات أولى',
          month: '2026-12-01',
          amountPiasters: 5000,
          refundedOn: '2026-12-13',
          method: 2,
          reason: 'غاب أسبوعين',
          recordedByName: 'المدير',
          createdAtUtc: '2026-12-13T12:00:00Z',
        },
      ],
    };

    it('lets a manager give part of one month back, saying first what is left on the student', async () => {
      const { harness, el } = await openReceipt('Manager');
      const settle = () => harness.fixture.whenStable();
      button(el, 'رد مبلغ').click();
      await settle();
      const dialog = el.querySelector<HTMLElement>('dialog.refund')!;
      expect(dialog.querySelector('#refund-max')!.textContent).toContain('200\u00a0ج.م');
      expect(dialog.querySelector('.refund-outcome')).toBeNull();

      // More than the month was paid from this receipt.
      type(dialog.querySelector('#refund-amount')!, '201');
      type(dialog.querySelector('#refund-reason')!, 'غاب أسبوعين');
      button(dialog, 'رد المبلغ').click();
      await settle();
      expect(dialog.querySelector('[role=alert]')!.textContent).toContain('200\u00a0ج.م');

      type(dialog.querySelector('#refund-amount')!, '50');
      await settle();
      // 100 was still owed; giving 50 back makes it 150.
      expect(dialog.querySelector('.refund-outcome')!.textContent).toBe(
        'سيصبح الباقي على الطالب عن ديسمبر 2026: 150\u00a0ج.م.',
      );
      dialog.querySelector<HTMLInputElement>('input[value=yes]')!.click();
      await settle();
      expect(dialog.querySelector('.refund-outcome')!.textContent).toBe(
        'لن يبقى على الطالب شيء عن ديسمبر 2026، ويُسجَّل 150\u00a0ج.م خصمًا.',
      );
      dialog.querySelector<HTMLInputElement>('input[value=no]')!.click();
      choose(dialog.querySelector('#refund-method')!, 'فودافون كاش أو محفظة');
      button(dialog, 'رد المبلغ').click();
      const request = http.expectOne('/api/payments/40/refunds');
      expect(request.request.body).toEqual({
        chargeId: 2,
        amountPiasters: 5000,
        refundedOn: '2026-12-13',
        reason: 'غاب أسبوعين',
        method: 2,
        discountRemainder: false,
      });
      request.flush(refundedPayment);
      await settle();

      expect(el.querySelector('dialog.refund form')).toBeNull();
      const line = el.querySelector('.receipt table.refunds tbody tr')!.textContent!;
      for (const part of ['13/12/2026', 'ديسمبر 2026', 'غاب أسبوعين', 'المدير', '50\u00a0ج.م']) {
        expect(line).toContain(part);
      }
      expect(el.querySelector('.receipt .after-refunds')!.textContent).toContain('200\u00a0ج.م');
      // Voiding it now would count the money twice.
      expect(el.querySelector('#void-reason')).toBeNull();
      expect(el.querySelector('.cannot-void')).not.toBeNull();
    });

    it('sends the month chosen and the rest as a discount, and explains a refusal', async () => {
      const { harness, el } = await openReceipt('Manager');
      button(el, 'رد مبلغ').click();
      await harness.fixture.whenStable();
      const dialog = el.querySelector<HTMLElement>('dialog.refund')!;
      const month = dialog.querySelector<HTMLSelectElement>('#refund-charge')!;
      month.value = '3';
      month.dispatchEvent(new Event('change'));
      await harness.fixture.whenStable();
      expect(dialog.querySelector('#refund-max')!.textContent).toContain('50\u00a0ج.م');

      type(dialog.querySelector('#refund-amount')!, '50');
      button(dialog, 'رد المبلغ').click();
      await harness.fixture.whenStable();
      expect(dialog.querySelector('[role=alert]')!.textContent).toBe('اكتب سبب الرد.');

      type(dialog.querySelector('#refund-reason')!, 'لن يحضر');
      dialog.querySelector<HTMLInputElement>('input[value=yes]')!.click();
      button(dialog, 'رد المبلغ').click();
      const request = http.expectOne('/api/payments/40/refunds');
      expect(request.request.body).toMatchObject({ chargeId: 3, discountRemainder: true });
      request.flush(
        { errors: { discountRemainder: ['month_closed'] } },
        { status: 400, statusText: 'Bad Request' },
      );
      await harness.fixture.whenStable();
      expect(dialog.querySelector('[role=alert]')!.textContent).toContain('شهر هذا الاشتراك مقفول');
    });

    it('offers no refund to employees, whatever their permissions', async () => {
      const { el } = await openReceipt('Employee', payment, ['payments', 'void_receipts']);
      expect(el.querySelector('.receipt-toolbar')!.textContent).not.toContain('رد مبلغ');
    });

    it('offers no refund once everything was given back', async () => {
      const { el } = await openReceipt('Manager', {
        ...refundedPayment,
        allocations: payment.allocations.map((a) => ({
          ...a,
          refundedPiasters: a.amountPiasters,
        })),
      });
      expect(el.querySelector('.receipt-toolbar')!.textContent).not.toContain('رد مبلغ');
      expect(el.querySelector('table.refunds')).not.toBeNull();
    });
  });

  describe('charges', () => {
    async function openCharges(role: 'Manager' | 'Employee', permissions?: PermissionKey[]) {
      await signInAs(role, permissions);
      const harness = await RouterTestingHarness.create('/charges');
      http.expectOne('/api/groups?includeArchived=true').flush([
        { id: 5, name: 'رياضيات أولى' },
        { id: 6, name: 'فيزياء' },
      ]);
      http.expectOne('/api/charges?month=2026-12&pageSize=100').flush({
        items: [charge(2, '2026-12-01', 20000)],
        total: 1,
        page: 1,
        pageSize: 100,
        summary,
      });
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    const summary = {
      charges: 3,
      amountPiasters: 130000,
      discountPiasters: 10000,
      netPiasters: 120000,
      paidPiasters: 70050,
      remainingPiasters: 49950,
    };

    const figures = (el: HTMLElement) =>
      Array.from(el.querySelectorAll('.charge-summary .stat')).map((stat) => [
        stat.querySelector('.stat-label')!.textContent!.trim(),
        stat.querySelector('.stat-value')!.textContent!.trim(),
      ]);

    it('lets managers, not employees, export the charges of the filters shown', async () => {
      const { el } = await openCharges('Manager');
      await exportList(el, '/api/charges/export?month=2026-12');
    });

    it('offers no export to employees', async () => {
      const { el } = await openCharges('Employee');
      expect(exportButton(el)).toBeUndefined();
      expect(el.querySelector('td.row-actions button.secondary')).toBeNull();
    });

    it('shows an employee the export, discounts and collecting their permissions allow', async () => {
      const { el } = await openCharges('Employee', ['finance_reports', 'discounts']);
      expect(exportButton(el)).toBeDefined();
      expect(el.querySelector('td.row-actions button.secondary')!.textContent!.trim()).toBe('خصم');
      // No payments permission: no «تحصيل», and generating months stays with managers.
      expect(el.querySelector('td.row-actions a.button')).toBeNull();
      expect(el.textContent).not.toContain('إنشاء اشتراكات');
    });

    it('shows the totals of every matching charge, not only this page', async () => {
      const { el } = await openCharges('Employee');
      expect(figures(el)).toEqual([
        ['المطلوب بعد الخصم', '1,200\u00a0ج.م'],
        ['الخصومات', '100\u00a0ج.م'],
        ['المحصل', '700.50\u00a0ج.م'],
        ['الباقي', '499.50\u00a0ج.م'],
        ['نسبة التحصيل', '58%'],
      ]);
    });

    it('rounds the rate down and shows a dash when nothing is due', async () => {
      const { harness, el } = await openCharges('Employee');
      const [status] = Array.from(el.querySelectorAll('select')).filter(
        (s) => !s.closest('app-month-picker'),
      );
      choose(status, 'غير مدفوع');
      http.expectOne('/api/charges?month=2026-12&status=1&pageSize=100').flush({
        items: [],
        total: 0,
        page: 1,
        pageSize: 100,
        summary: { ...summary, netPiasters: 1000, paidPiasters: 999 },
      });
      await harness.fixture.whenStable();
      expect(figures(el)[4]).toEqual(['نسبة التحصيل', '99%']);

      choose(status, 'مدفوع');
      http.expectOne('/api/charges?month=2026-12&status=2&pageSize=100').flush({
        items: [],
        total: 0,
        page: 1,
        pageSize: 100,
        summary: { ...summary, netPiasters: 0, paidPiasters: 0 },
      });
      await harness.fixture.whenStable();
      expect(figures(el)[4]).toEqual(['نسبة التحصيل', '—']);
    });

    it('searches after typing stops, together with the other filters, from the first page', async () => {
      const { harness, el } = await openCharges('Employee');
      const [status] = Array.from(el.querySelectorAll('select')).filter(
        (s) => !s.closest('app-month-picker'),
      );
      choose(status, 'غير مدفوع');
      http
        .expectOne('/api/charges?month=2026-12&status=1&pageSize=100')
        .flush({ items: [], total: 250, page: 1, pageSize: 100, summary });
      await harness.fixture.whenStable();
      button(el, 'التالي').click();
      http
        .expectOne('/api/charges?month=2026-12&status=1&page=2&pageSize=100')
        .flush({ items: [], total: 250, page: 2, pageSize: 100, summary });
      await harness.fixture.whenStable();

      vi.useFakeTimers();
      try {
        const search = el.querySelector<HTMLInputElement>('#charges-search')!;
        type(search, '010');
        vi.advanceTimersByTime(100);
        type(search, ' 0101 ');
        vi.advanceTimersByTime(299);
        http.expectNone((r) => r.url === '/api/charges');
        vi.advanceTimersByTime(1);
        http
          .expectOne('/api/charges?month=2026-12&status=1&search=0101&pageSize=100')
          .flush({ items: [], total: 0, page: 1, pageSize: 100, summary });
      } finally {
        vi.useRealTimers();
      }
      await harness.fixture.whenStable();
      expect(el.querySelector('tbody td')!.textContent!.trim()).toBe(
        'لا توجد اشتراكات تطابق البحث في هذا الشهر.',
      );
    });

    it('lists this month’s charges with a link to collect, and filters on the server', async () => {
      const { harness, el } = await openCharges('Employee');
      const cells = Array.from(el.querySelectorAll('tbody td')).map((td) => td.textContent!.trim());
      expect(cells.slice(0, 7)).toEqual([
        'سارة محمود',
        'رياضيات أولى',
        '300\u00a0ج.م',
        '—',
        '300\u00a0ج.م',
        '100\u00a0ج.م',
        '200\u00a0ج.م',
      ]);
      expect(el.querySelector('td.row-actions a')!.getAttribute('href')).toBe(
        '/payments/new?studentId=7',
      );
      // The phone card: what is left stands out; with no discount, fee and discount are left out.
      const card = Array.from(el.querySelectorAll('tbody tr:first-child td'));
      expect(card.map((td) => td.className.trim())).toEqual([
        'phone-head',
        'phone-head',
        'phone-meta phone-hide',
        'phone-meta phone-hide',
        'phone-meta',
        'phone-meta',
        'phone-key',
        'row-actions',
      ]);
      expect(card[6].getAttribute('data-label')).toBe('الباقي');
      expect(el.textContent).not.toContain('إنشاء اشتراكات');
      expect(button(el, 'خصم')).toBeUndefined();

      const [status, group] = Array.from(el.querySelectorAll('select')).filter(
        (s) => !s.closest('app-month-picker'),
      );
      choose(status, 'غير مدفوع');
      http
        .expectOne('/api/charges?month=2026-12&status=1&pageSize=100')
        .flush({ items: [], total: 0, page: 1, pageSize: 100 });
      choose(group, 'فيزياء');
      http
        .expectOne('/api/charges?month=2026-12&groupId=6&status=1&pageSize=100')
        .flush({ items: [], total: 0, page: 1, pageSize: 100 });
      await harness.fixture.whenStable();
      expect(el.querySelector('tbody td')!.textContent!.trim()).toBe(
        'لا توجد اشتراكات لهذا الشهر.',
      );
    });

    it('opens on the status a link asks for (unpaid, from the home page)', async () => {
      await signInAs('Manager');
      const harness = await RouterTestingHarness.create('/charges?status=1');
      http.expectOne('/api/groups?includeArchived=true').flush([]);
      http
        .expectOne('/api/charges?month=2026-12&status=1&pageSize=100')
        .flush({ items: [], total: 0, page: 1, pageSize: 100, summary });
      await harness.fixture.whenStable();
      const [status] = Array.from(
        harness.routeNativeElement!.querySelectorAll<HTMLSelectElement>('select'),
      ).filter((s) => !s.closest('app-month-picker'));
      expect(status.selectedOptions[0].textContent!.trim()).toBe('غير مدفوع');
    });

    it('lets a manager create the month’s charges after confirming', async () => {
      const { harness, el } = await openCharges('Manager');
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(el, 'إنشاء اشتراكات ديسمبر 2026').click();
      await harness.fixture.whenStable();
      http
        .expectOne(
          (r) => r.method === 'POST' && r.urlWithParams === '/api/charges/generate?month=2026-12',
        )
        .flush({ month: '2026-12-01', created: 4, alreadyExisting: 1 });
      http
        .expectOne('/api/charges?month=2026-12&pageSize=100')
        .flush({ items: [], total: 0, page: 1, pageSize: 100 });
      await harness.fixture.whenStable();
      expect(el.querySelector('.status.success')!.textContent).toContain(
        'تم إنشاء 4 اشتراكات جديدة',
      );
    });

    it('lets a manager set a discount and shows why the server refused one', async () => {
      const { harness, el } = await openCharges('Manager');
      button(el, 'خصم').click();
      await harness.fixture.whenStable();
      type(el.querySelector('#discount-amount')!, '250');
      type(el.querySelector('#discount-reason')!, 'أخوات');
      button(el, 'حفظ الخصم').click();
      const refused = http.expectOne('/api/charges/2/discount');
      expect(refused.request.body).toEqual({ discountPiasters: 25000, reason: 'أخوات' });
      refused.flush(
        { errors: { discountPiasters: ['below_paid'] } },
        { status: 409, statusText: 'Conflict' },
      );
      await harness.fixture.whenStable();
      expect(el.querySelector('tr.inline-edit [role=alert]')!.textContent).toContain(
        'لا يمكن أن يقل الاشتراك بعد الخصم عن المدفوع بالفعل.',
      );

      type(el.querySelector('#discount-amount')!, '50');
      button(el, 'حفظ الخصم').click();
      http
        .expectOne('/api/charges/2/discount')
        .flush(charge(2, '2026-12-01', 15000, { discountPiasters: 5000, netPiasters: 25000 }));
      await harness.fixture.whenStable();
      expect(el.querySelector('tr.inline-edit')).toBeNull();
      expect(el.querySelectorAll('tbody td')[3].textContent!.trim()).toBe('50\u00a0ج.م');
    });
  });

  describe('payments list', () => {
    it('shows this month’s receipts and can hide voided ones', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/payments');
      http.expectOne('/api/payments?from=2026-12-01&to=2026-12-13&pageSize=50').flush({
        items: [
          {
            id: 40,
            receiptNumber: 17,
            studentId: 7,
            studentName: 'سارة محمود',
            amountPiasters: 25000,
            paidOn: '2026-12-13',
            method: 2,
            recordedByName: 'موظف الاستقبال',
            isVoided: true,
          },
        ],
        total: 1,
        page: 1,
        pageSize: 50,
        amountPiasters: 0,
        recorders: [{ userId: 2, name: 'موظف الاستقبال' }],
      });
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      expect(el.querySelector('tbody td')!.textContent).toContain('ملغي');
      expect(el.querySelector('.total')!.textContent!.trim()).toBe(
        'إجمالي المستلم في هذه الفترة: 0\u00a0ج.م',
      );
      expect(el.querySelector('.total-note')!.textContent).toContain('لا تدخل في الإجمالي');
      // One person received everything: no filter to offer.
      expect(el.querySelector('#payments-recorder')).toBeNull();
      expect(el.querySelector('tbody a')!.getAttribute('href')).toBe('/payments/40');
      expect(el.querySelector('td[data-method]')!.textContent!.trim()).toBe('فودافون كاش أو محفظة');

      el.querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
      http
        .expectOne('/api/payments?from=2026-12-01&to=2026-12-13&includeVoided=false&pageSize=50')
        .flush({ items: [], total: 0, page: 1, pageSize: 50, amountPiasters: 0, recorders: [] });
      await harness.fixture.whenStable();
      expect(el.querySelector('tbody td')!.textContent!.trim()).toBe(
        'لا توجد مدفوعات في هذه الفترة.',
      );
      expect(el.querySelector('.total-note')).toBeNull();
    });

    const listPage = (amountPiasters: number, recorders = twoRecorders) => ({
      items: [],
      total: 0,
      page: 1,
      pageSize: 50,
      amountPiasters,
      recorders,
    });
    const twoRecorders = [
      { userId: 1, name: 'المدير' },
      { userId: 2, name: 'موظف الاستقبال' },
    ];

    it('lets managers export every payment of the filters shown', async () => {
      await signInAs('Manager');
      const harness = await RouterTestingHarness.create('/payments');
      http.expectOne('/api/payments?from=2026-12-01&to=2026-12-13&pageSize=50').flush(listPage(0));
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      choose(el.querySelector<HTMLSelectElement>('#payments-method')!, 'إنستاباي');
      http
        .expectOne('/api/payments?from=2026-12-01&to=2026-12-13&method=3&pageSize=50')
        .flush(listPage(0));
      el.querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
      http
        .expectOne(
          '/api/payments?from=2026-12-01&to=2026-12-13&includeVoided=false&method=3&pageSize=50',
        )
        .flush(listPage(0));
      await harness.fixture.whenStable();
      await exportList(
        el,
        '/api/payments/export?from=2026-12-01&to=2026-12-13&includeVoided=false&method=3',
      );
    });

    it('offers employees no export of the payments', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/payments');
      http.expectOne('/api/payments?from=2026-12-01&to=2026-12-13&pageSize=50').flush(listPage(0));
      await harness.fixture.whenStable();
      expect(exportButton(harness.routeNativeElement!)).toBeUndefined();
    });

    it('searches after typing stops and filters by who received the money', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/payments');
      http
        .expectOne('/api/payments?from=2026-12-01&to=2026-12-13&pageSize=50')
        .flush(listPage(125050));
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      expect(el.querySelector('.total')!.textContent).toContain('1,250.50\u00a0ج.م');

      const recorder = el.querySelector<HTMLSelectElement>('#payments-recorder')!;
      expect(Array.from(recorder.options).map((o) => o.textContent!.trim())).toEqual([
        'الكل',
        'المدير',
        'موظف الاستقبال',
      ]);
      choose(recorder, 'موظف الاستقبال');
      // The period's list no longer has them, but the choice stays shown.
      http
        .expectOne('/api/payments?from=2026-12-01&to=2026-12-13&recordedBy=2&pageSize=50')
        .flush(listPage(30000, [{ userId: 1, name: 'المدير' }]));
      await harness.fixture.whenStable();
      expect(recorder.selectedOptions[0].textContent!.trim()).toBe('موظف الاستقبال');

      vi.useFakeTimers();
      try {
        const search = el.querySelector<HTMLInputElement>('#payments-search')!;
        type(search, '1');
        vi.advanceTimersByTime(100);
        type(search, ' 17 ');
        vi.advanceTimersByTime(299);
        http.expectNone((r) => r.url === '/api/payments');
        vi.advanceTimersByTime(1);
        http
          .expectOne(
            '/api/payments?from=2026-12-01&to=2026-12-13&search=17&recordedBy=2&pageSize=50',
          )
          .flush(listPage(0));
      } finally {
        vi.useRealTimers();
      }
      await harness.fixture.whenStable();
      expect(el.querySelector('tbody td')!.textContent!.trim()).toBe(
        'لا توجد مدفوعات تطابق البحث في هذه الفترة.',
      );

      choose(el.querySelector<HTMLSelectElement>('#payments-recorder')!, 'الكل');
      http
        .expectOne('/api/payments?from=2026-12-01&to=2026-12-13&search=17&pageSize=50')
        .flush(listPage(0));
    });

    it('filters by how the money was paid', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/payments');
      http.expectOne('/api/payments?from=2026-12-01&to=2026-12-13&pageSize=50').flush(listPage(0));
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      const method = el.querySelector<HTMLSelectElement>('#payments-method')!;
      expect(method.options[0].textContent!.trim()).toBe('الكل');
      choose(method, 'إنستاباي');
      http
        .expectOne('/api/payments?from=2026-12-01&to=2026-12-13&method=3&pageSize=50')
        .flush(listPage(0));
      await harness.fixture.whenStable();
      expect(el.querySelector('tbody td')!.textContent!.trim()).toBe(
        'لا توجد مدفوعات تطابق البحث في هذه الفترة.',
      );
      choose(method, 'الكل');
      http.expectOne('/api/payments?from=2026-12-01&to=2026-12-13&pageSize=50').flush(listPage(0));
    });
  });
});
