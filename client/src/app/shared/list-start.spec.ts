import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { ChargesPage } from '../features/billing/charges.page';
import { PaymentsPage } from '../features/billing/payments.page';
import { ExpensesPage } from '../features/expenses/expenses.page';
import { OverduePage } from '../features/reports/overdue.page';
import { StudentsPage } from '../features/students/students.page';
import { useCentre } from '../testing/centre';
import { signInAs } from '../testing/test-helpers';
import { Clock } from './clock';

const lists: [string, Type<unknown>, string, object][] = [
  ['charges', ChargesPage, '/api/charges', { id: 1, studentId: 7 }],
  ['payments', PaymentsPage, '/api/payments', { id: 1, studentId: 7, paidOn: '2026-12-01' }],
  ['expenses', ExpensesPage, '/api/expenses', { id: 1, category: 1, spentOn: '2026-12-01' }],
  ['overdue', OverduePage, '/api/reports/overdue', { studentId: 7, oldestMonth: '2026-12-01' }],
  ['students', StudentsPage, '/api/students', { id: 7, fullName: 'سارة', activeGroups: 1 }],
];

describe('turning the page of a long list', () => {
  it.each(lists)('shows %s from the start, but a filter stays put', async (_, page, url, item) => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'list', component: page }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    const http = TestBed.inject(HttpTestingController);
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/list');
    const el = harness.routeNativeElement!;
    const answer = async (count: number, number: number) => {
      const items = Array.from({ length: count }, (_, i) => ({ ...item, id: i, studentId: i }));
      http
        .expectOne((r) => r.url === url && (r.params.get('page') ?? '1') === `${number}`)
        .flush({ items, total: 250, page: number, pageSize: 100, amountPiasters: 0 });
      await harness.fixture.whenStable();
    };
    await answer(3, 1);

    const scrolled: number[] = [];
    const start = el.querySelector('.list-start')!;
    start.scrollIntoView = () => scrolled.push(start.querySelectorAll('tbody tr').length);

    const pager = () => el.querySelectorAll<HTMLButtonElement>('.pager button');
    pager()[1].click();
    expect(scrolled).toEqual([]);
    await answer(2, 2);
    // Once, and only after the new page's rows are on screen.
    expect(scrolled).toEqual([2]);

    pager()[0].click();
    await answer(3, 1);
    expect(scrolled).toEqual([2, 3]);

    const filters = el.querySelectorAll('.toolbar select, .toolbar input[type=checkbox]');
    filters[filters.length - 1].dispatchEvent(new Event('change'));
    await answer(1, 1);
    expect(scrolled).toEqual([2, 3]);
  });
});
