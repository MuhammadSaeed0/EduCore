import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { TrendMonth } from '../../core/api/trend.api';
import { TrendChartComponent } from './trend-chart';

const month = (name: string, values: Partial<TrendMonth> = {}): TrendMonth => ({
  month: `${name}-01`,
  collectedPiasters: 0,
  expensesPiasters: 0,
  payoutsPiasters: 0,
  netPiasters: 0,
  present: 0,
  recorded: 0,
  ...values,
});

const six: TrendMonth[] = [
  month('2026-07'),
  month('2026-08'),
  month('2026-09', {
    collectedPiasters: 400000,
    expensesPiasters: 60000,
    payoutsPiasters: 40000,
    netPiasters: 300000,
    present: 9,
    recorded: 10,
  }),
  month('2026-10', { collectedPiasters: -100000, netPiasters: -100000 }),
  month('2026-11', {
    collectedPiasters: 200050,
    netPiasters: 200050,
    present: 2,
    recorded: 3,
  }),
  month('2026-12', {
    collectedPiasters: 120000,
    expensesPiasters: 150000,
    netPiasters: -30000,
  }),
];

const text = (el: Element | null) => el!.textContent!.replace(/\s+/g, ' ').trim();

describe('TrendChartComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(months: TrendMonth[]) {
    const fixture = TestBed.createComponent(TrendChartComponent);
    fixture.detectChanges();
    http.expectOne('/api/reports/trend').flush({ months });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const all = (selector: string) => Array.from(el.querySelectorAll(selector));
    return { fixture, el, all };
  }

  const table = (all: (s: string) => Element[]) => ({
    head: all('table th[scope=col]').map(text),
    rows: all('table tbody tr').map((r) => Array.from(r.children).map(text)),
  });

  it('gives every number in a table for screen readers', async () => {
    const { all, el } = await render(six);
    expect(el.querySelector('table')!.closest('.visually-hidden')).not.toBeNull();
    const { head, rows } = table(all);
    expect(head).toEqual([
      'الشهر',
      'المحصل',
      'المصروفات',
      'مرتبات المدرسين',
      'الصافي',
      'نسبة الحضور',
    ]);
    expect(rows.length).toBe(6);
    expect(rows[2]).toEqual(['سبتمبر 2026', '4,000 ج.م', '600 ج.م', '400 ج.م', '3,000 ج.م', '90%']);
    expect(rows[4][1]).toBe('2,000.50 ج.م');
    expect(rows[4][5]).toBe('67%');
    // No attendance recorded is not 0%.
    expect(rows[0][5]).toBe('—');
  });

  it('draws both bars of a month on one scale, below the line when money went back', async () => {
    const { all } = await render(six);
    // From -1,000 to 4,000: the zero line sits a fifth of the way up.
    const bars = all('.trend-month').map((m) =>
      Array.from(m.querySelectorAll<HTMLElement>('.trend-bar')).map((b) => [
        b.style.bottom,
        b.style.height,
      ]),
    );
    expect(bars[2]).toEqual([
      ['20%', '80%'],
      ['20%', '20%'],
    ]);
    expect(bars[3][0]).toEqual(['0%', '20%']);
    expect(bars[0]).toEqual([]);
    expect(all('.trend-tick').map(text)).toEqual([
      '4,000',
      '3,000',
      '2,000',
      '1,000',
      '0',
      '-1,000',
    ]);
  });

  it('names the two series, the months, and each month’s net and attendance', async () => {
    const { all } = await render(six);
    expect(all('.trend-legend li').map(text)).toEqual(['المحصل', 'المصروفات ومرتبات المدرسين']);
    expect(all('.trend-name').map(text)).toEqual([
      'يوليو',
      'أغسطس',
      'سبتمبر',
      'أكتوبر',
      'نوفمبر',
      'ديسمبر',
    ]);
    // Whole pounds under the bars; the piasters are in the details and the table.
    expect(all('.trend-net').map(text)).toEqual(['0', '0', '3,000', '-1,000', '2,001', '-300']);
    expect(all('.trend-rate').map(text)).toEqual(['—', '—', '90%', '—', '67%', '—']);
  });

  it('details the current month, then the one pointed at or focused', async () => {
    const { fixture, el, all } = await render(six);
    const details = () => text(el.querySelector('.trend-details'));
    expect(details()).toContain('ديسمبر 2026');
    expect(details()).toContain('1,500 ج.م');

    all('.trend-month')[4].dispatchEvent(new Event('pointerenter'));
    fixture.detectChanges();
    expect(details()).toContain('نوفمبر 2026');
    expect(details()).toContain('2,000.50 ج.م');

    all('.trend-month')[2].dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    expect(details()).toContain('سبتمبر 2026');
    expect(details()).toContain('90%');
  });

  it('leaves out what the centre does not have', async () => {
    const { all, el } = await render(
      six.map((m) => ({
        ...m,
        expensesPiasters: null,
        payoutsPiasters: null,
        netPiasters: m.collectedPiasters,
        present: null,
        recorded: null,
      })),
    );
    expect(table(all).head).toEqual(['الشهر', 'المحصل']);
    // One series needs no legend, and its net would repeat it.
    expect(el.querySelector('.trend-legend')).toBeNull();
    expect(all('.trend-rate')).toEqual([]);
    expect(all('.trend-month')[2].querySelectorAll('.trend-bar').length).toBe(1);
    expect(text(el.querySelector('.trend-details'))).not.toContain('الصافي');
  });

  it('shows only the attendance figures when the centre has no billing', async () => {
    const { all, el } = await render(
      six.map((m) => ({
        ...m,
        collectedPiasters: null,
        expensesPiasters: null,
        payoutsPiasters: null,
        netPiasters: null,
      })),
    );
    expect(table(all).head).toEqual(['الشهر', 'نسبة الحضور']);
    expect(el.querySelector('.trend-plot')).toBeNull();
    expect(all('.trend-rate').map(text)[2]).toBe('90%');
  });

  it('says there is nothing yet instead of an empty chart', async () => {
    const { el } = await render(six.map((m) => month(m.month.slice(0, 7))));
    expect(el.querySelector('.trend-chart')).toBeNull();
    expect(text(el)).toContain('لسه مفيش');
  });

  it('is left out when the numbers cannot be read', async () => {
    const fixture = TestBed.createComponent(TrendChartComponent);
    fixture.detectChanges();
    http.expectOne('/api/reports/trend').flush(null, { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('section')).toBeNull();
  });
});
