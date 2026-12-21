import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { FamilyStatement } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { Clock } from '../../shared/clock';
import { useCentre } from '../../testing/centre';
import { signInAs } from '../../testing/test-helpers';
import { FamilyStatementPage } from './family-statement.page';

const statement: FamilyStatement = {
  date: '2026-12-14',
  month: '2026-12-01',
  guardianName: 'محمود حسن',
  guardianPhone: '01022222222',
  members: [
    {
      studentId: 7,
      fullName: 'سارة محمود',
      isActive: true,
      lines: [
        {
          chargeId: 1,
          groupName: 'رياضيات أولى',
          month: '2026-11-01',
          netPiasters: 20000,
          paidPiasters: 5000,
          remainingPiasters: 15000,
        },
        {
          chargeId: 2,
          groupName: 'رياضيات أولى',
          month: '2026-12-01',
          netPiasters: 20000,
          paidPiasters: 0,
          remainingPiasters: 20000,
        },
      ],
      duePiasters: 35000,
    },
    { studentId: 8, fullName: 'علي محمود', isActive: false, lines: [], duePiasters: 0 },
  ],
  moreSiblings: false,
  duePiasters: 35000,
};

describe('family statement', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'students/:id/statement', component: FamilyStatementPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-14' } },
      ],
    });
    useCentre(undefined, { receiptFooter: 'شكرًا لثقتكم' });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(value: FamilyStatement = statement) {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/students/7/statement');
    http.expectOne('/api/students/7/family-statement').flush(value);
    await harness.fixture.whenStable();
    return harness.routeNativeElement!;
  }

  const text = (el: Element | null) => el!.textContent!.replace(/[^\S\u00a0]+/g, ' ').trim();
  const details = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('.details dt')).map((dt) => [
      text(dt),
      text(dt.nextElementSibling),
    ]);

  it('lists each child’s unpaid months with the family total, under the centre’s name', async () => {
    const el = await open({ ...statement, moreSiblings: true });
    expect(text(el.querySelector('.centre-name'))).toBe('سنتر النور');
    expect(details(el)).toEqual([
      ['ولي الأمر', 'محمود حسن'],
      ['رقم ولي الأمر', '01022222222'],
      ['التاريخ', '14/12/2026'],
      ['المستحق حتى', 'ديسمبر 2026'],
    ]);
    const sara = el.querySelector('.member[data-student="7"]')!;
    expect(text(sara.querySelector('h2'))).toBe('سارة محمود');
    expect(
      Array.from(sara.querySelectorAll('tbody tr')).map((r) =>
        Array.from(r.querySelectorAll('td')).map((c) => text(c)),
      ),
    ).toEqual([
      ['نوفمبر 2026', 'رياضيات أولى', '200\u00a0ج.م', '50\u00a0ج.م', '150\u00a0ج.م'],
      ['ديسمبر 2026', 'رياضيات أولى', '200\u00a0ج.م', '0\u00a0ج.م', '200\u00a0ج.م'],
    ]);
    expect(Array.from(sara.querySelectorAll('tfoot th, tfoot td')).map((c) => text(c))).toEqual([
      'المستحق على سارة محمود',
      '350\u00a0ج.م',
    ]);
    const ali = el.querySelector('.member[data-student="8"]')!;
    expect(text(ali.querySelector('h2 .badge'))).toBe('مؤرشف');
    expect(text(ali.querySelector('p'))).toBe('لا يوجد مستحق.');
    expect(text(el.querySelector('.total'))).toBe('الإجمالي المستحق على الأسرة: 350\u00a0ج.م');
    expect(text(el.querySelector('.in-words'))).toBe('فقط ثلاثمائة وخمسون جنيهًا لا غير');
    expect(text(el.querySelector('.footer'))).toBe('شكرًا لثقتكم');
    expect(text(el.querySelector('.more-siblings'))).toBe(
      'يظهر أول 1 من الإخوة فقط، والإجمالي لهم وحدهم.',
    );
    expect(el.querySelector('a')!.getAttribute('href')).toBe('/students/7');
  });

  it('speaks of one child alone and skips what is not set', async () => {
    const centres = TestBed.inject(CentreService);
    centres.centre.update((c) => ({ ...c!, currency: 'USD', phone: null, address: null }));
    const el = await open({
      ...statement,
      guardianName: null,
      guardianPhone: null,
      members: [statement.members[0]],
    });
    expect(details(el)).toEqual([
      ['التاريخ', '14/12/2026'],
      ['المستحق حتى', 'ديسمبر 2026'],
    ]);
    expect(text(el.querySelector('.total'))).toBe('الإجمالي المستحق: 350\u00a0ج.م');
    expect(el.querySelector('.in-words')).toBeNull();
    expect(el.querySelector('.contact')).toBeNull();
    expect(el.querySelector('.more-siblings')).toBeNull();
  });

  it('prints on A4', async () => {
    const el = await open();
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent!.trim() === 'طباعة')!
      .click();
    expect(print).toHaveBeenCalled();
    expect(Array.from(document.head.querySelectorAll('style')).map((s) => s.textContent)).toContain(
      '@page { size: A4; margin: 12mm; }',
    );
    print.mockRestore();
  });
});
