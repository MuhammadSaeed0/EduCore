import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Expense, ExpensePage } from '../../core/api/expenses.api';
import { Clock } from '../../shared/clock';
import { useCentre } from '../../testing/centre';
import { choose, signInAs, type, exportList } from '../../testing/test-helpers';
import { ExpensesPage } from './expenses.page';

const rent: Expense = {
  id: 3,
  number: 1,
  category: 1,
  amountPiasters: 500000,
  spentOn: '2026-12-01',
  description: 'إيجار ديسمبر',
  recordedByName: 'المدير',
  createdAtUtc: '2026-12-01T08:00:00Z',
  isVoided: false,
  voidedAtUtc: null,
  voidedByName: null,
  voidReason: null,
};

const page = (items: Expense[], amountPiasters: number): ExpensePage => ({
  items,
  total: items.length,
  page: 1,
  pageSize: 50,
  amountPiasters,
});

const firstLoad = '/api/expenses?from=2026-12-01&to=2026-12-13&includeVoided=true&pageSize=50';

describe('ExpensesPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'expenses', component: ExpensesPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(items: Expense[] = [rent], amount = 500000) {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/expenses');
    http.expectOne(firstLoad).flush(page(items, amount));
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text)!;
  const rows = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td'))
        .slice(0, 6)
        .map((td) => td.textContent!.trim()),
    );

  it('lists this month’s expenses with their total', async () => {
    const voided: Expense = {
      ...rent,
      id: 4,
      number: 2,
      category: 4,
      amountPiasters: 1500,
      description: 'ورق',
      isVoided: true,
      voidedByName: 'المدير',
      voidReason: 'مكرر',
    };
    const { el } = await open([voided, rent]);
    expect(el.querySelector('.total')!.textContent).toContain('5,000\u00a0ج.م');
    expect(rows(el)).toEqual([
      [
        '2',
        '01/12/2026',
        'أدوات ومستلزمات',
        expect.stringContaining('ملغي'),
        '15\u00a0ج.م',
        'المدير',
      ],
      ['1', '01/12/2026', 'إيجار', 'إيجار ديسمبر', '5,000\u00a0ج.م', 'المدير'],
    ]);
    expect(el.querySelector('tr[data-number="2"]')!.textContent).toContain('السبب: مكرر');
    expect(el.querySelector('tr[data-number="2"] button')).toBeNull();
  });

  it('filters by period, category and voided ones on the server', async () => {
    const { harness, el } = await open();
    choose(el.querySelector<HTMLSelectElement>('#filter-category')!, 'صيانة');
    http
      .expectOne(
        '/api/expenses?from=2026-12-01&to=2026-12-13&category=6&includeVoided=true&pageSize=50',
      )
      .flush(page([], 0));
    const voided = el.querySelector<HTMLInputElement>('.toolbar input[type=checkbox]')!;
    voided.click();
    http
      .expectOne(
        '/api/expenses?from=2026-12-01&to=2026-12-13&category=6&includeVoided=false&pageSize=50',
      )
      .flush(page([], 0));
    await harness.fixture.whenStable();
    expect(el.querySelector('tbody')!.textContent).toContain('لا توجد مصروفات في هذه الفترة.');
  });

  it('exports every expense of the filters shown to Excel', async () => {
    const { harness, el } = await open();
    choose(el.querySelector<HTMLSelectElement>('#filter-category')!, 'صيانة');
    http
      .expectOne(
        '/api/expenses?from=2026-12-01&to=2026-12-13&category=6&includeVoided=true&pageSize=50',
      )
      .flush(page([], 0));
    await harness.fixture.whenStable();
    expect(
      await exportList(el, '/api/expenses/export?from=2026-12-01&to=2026-12-13&category=6'),
    ).toBe('list-alnoor-2026-12-13.csv');
  });

  it('records an expense in pounds and reloads the list', async () => {
    const { harness, el } = await open([]);
    choose(el.querySelector<HTMLSelectElement>('#expense-category')!, 'كهرباء ومياه وإنترنت');
    type(el.querySelector<HTMLInputElement>('#expense-amount')!, '٣٢٠٫٥');
    const date = el.querySelector<HTMLInputElement>('#expense-date')!;
    expect(date.value).toBe('13/12/2026');
    expect(
      date.closest('app-date-input')!.querySelector<HTMLInputElement>('input[type=date]')!.max,
    ).toBe('2026-12-13');
    type(el.querySelector<HTMLInputElement>('#expense-description')!, '  فاتورة الكهرباء ');
    await harness.fixture.whenStable();
    button(el, 'تسجيل المصروف').click();

    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/expenses');
    expect(post.request.body).toEqual({
      category: 3,
      amountPiasters: 32050,
      spentOn: '2026-12-13',
      description: 'فاتورة الكهرباء',
    });
    post.flush(
      { ...rent, id: 9, number: 7, category: 3, amountPiasters: 32050 },
      { status: 201, statusText: 'Created' },
    );
    http.expectOne(firstLoad).flush(page([], 0));
    await harness.fixture.whenStable();
    expect(el.querySelector('[role=status]')!.textContent).toContain('رقم 7');
    expect(el.querySelector<HTMLInputElement>('#expense-amount')!.value).toBe('');
  });

  it('checks the amount before sending and shows the server’s reasons', async () => {
    const { harness, el } = await open([]);
    type(el.querySelector<HTMLInputElement>('#expense-amount')!, 'كتير');
    button(el, 'تسجيل المصروف').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#expense-amount ~ app-field-errors')!.textContent).toContain(
      'اكتب المبلغ بالجنيه',
    );

    type(el.querySelector<HTMLInputElement>('#expense-amount')!, '0');
    await harness.fixture.whenStable();
    button(el, 'تسجيل المصروف').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#expense-amount ~ app-field-errors')!.textContent).toContain(
      'اكتب المبلغ بالجنيه',
    );

    type(el.querySelector<HTMLInputElement>('#expense-amount')!, '100');
    button(el, 'تسجيل المصروف').click();
    http
      .expectOne((r) => r.method === 'POST' && r.url === '/api/expenses')
      .flush({ errors: { description: ['required'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(el.textContent).toContain('هذا الحقل مطلوب.');
    expect(el.querySelector('[role=status]')).toBeNull();
  });

  it('voids an expense only with a reason', async () => {
    const { harness, el } = await open();
    el.querySelector<HTMLButtonElement>('tr[data-number="1"] button')!.click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#void-expense-title')!.textContent).toContain('رقم 1');

    button(el, 'تأكيد الإلغاء').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#void-expense-title')!.parentElement!.textContent).toContain(
      'اكتب سبب الإلغاء.',
    );

    type(el.querySelector<HTMLInputElement>('#void-reason')!, ' مكرر ');
    button(el, 'تأكيد الإلغاء').click();
    const request = http.expectOne('/api/expenses/3/void');
    expect(request.request.body).toEqual({ reason: 'مكرر' });
    request.flush({ ...rent, isVoided: true, voidReason: 'مكرر', voidedByName: 'المدير' });
    http.expectOne(firstLoad).flush(page([{ ...rent, isVoided: true }], 0));
    await harness.fixture.whenStable();
    expect(el.querySelector('#void-expense-title')).toBeNull();
    expect(el.querySelector('tr[data-number="1"] .badge')!.textContent).toBe('ملغي');
  });
});
