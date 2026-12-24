import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ImportRow, StudentImportPreview } from '../../core/api/student-import.api';
import { StudentImportPage, rowProblems } from './student-import.page';

function row(n: number, change: Partial<ImportRow> = {}): ImportRow {
  return {
    row: n,
    fullName: `طالب ${n}`,
    grade: 'الصف الأول الثانوي',
    gradeId: 10,
    phone: null,
    guardianName: null,
    guardianPhone: null,
    notes: null,
    errors: {},
    duplicate: null,
    ...change,
  };
}

const preview: StudentImportPreview = {
  token: 'abc123',
  rows: [
    row(2),
    row(3, { phone: '01012345678', guardianName: 'محمد', guardianPhone: '01112223333' }),
    row(4, {
      fullName: '',
      grade: 'الصف السابع',
      gradeId: null,
      errors: { fullName: ['required'], grade: ['not_found'] },
    }),
    row(5, {
      duplicate: {
        studentId: 7,
        row: null,
        fullName: 'يوسف إبراهيم',
        isActive: true,
        sameName: false,
        samePhone: true,
      },
    }),
    row(6, {
      duplicate: {
        studentId: null,
        row: 2,
        fullName: 'طالب 2',
        isActive: true,
        sameName: true,
        samePhone: false,
      },
    }),
  ],
  unknownGrades: ['الصف السابع'],
  room: null,
};

describe('StudentImportPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(result: StudentImportPreview = preview) {
    const fixture = TestBed.createComponent(StudentImportPage);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const file = new File(['x'], 'students.csv', { type: 'text/csv' });

    const choose = async (f: File) => {
      const input = el.querySelector<HTMLInputElement>('input[type=file]')!;
      Object.defineProperty(input, 'files', { value: [f], configurable: true });
      input.dispatchEvent(new Event('change'));
      fixture.detectChanges();
    };
    await choose(file);
    const request = http.expectOne('/api/students/import/preview');
    expect(request.request.method).toBe('POST');
    expect(((request.request.body as FormData).get('file') as File).name).toBe(file.name);
    request.flush(result);
    await fixture.whenStable();
    fixture.detectChanges();

    const rows = () =>
      Array.from(el.querySelectorAll<HTMLTableRowElement>('.import-table tbody tr:not(.empty)'));
    const box = (n: number) =>
      rows()
        .find((r) => r.cells[1].textContent!.trim() === String(n))!
        .querySelector<HTMLInputElement>('input[type=checkbox]')!;
    const ticked = () =>
      rows()
        .filter((r) => r.querySelector<HTMLInputElement>('input')!.checked)
        .map((r) => Number(r.cells[1].textContent!.trim()));
    const button = (label: string) =>
      Array.from(el.querySelectorAll('button')).find((b) =>
        b.textContent!.trim().startsWith(label),
      )!;
    const click = async (target: HTMLElement) => {
      target.click();
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { fixture, el, file, choose, rows, box, ticked, button, click };
  }

  it('shows every row with its problems and ticks only the ready ones', async () => {
    const { el, rows, box, ticked } = await render();

    expect(rows()).toHaveLength(5);
    expect(el.textContent).toContain('5 طلاب في الملف: 2 جاهز، 2 ممكن يكون مكرر، 1 فيه أخطاء.');
    expect(ticked()).toEqual([2, 3]);

    const bad = rows()[2];
    expect(bad.classList).toContain('import-bad');
    expect(box(4).disabled).toBe(true);
    expect(
      Array.from(bad.querySelectorAll('.import-problems li')).map((li) => li.textContent!.trim()),
    ).toEqual(['الاسم مطلوب', 'الصف «الصف السابع» مش موجود في السنتر']);

    // A possible repeat can be ticked, and links to the student it may repeat.
    expect(box(5).disabled).toBe(false);
    expect(rows()[3].textContent).toContain('نفس موبايل');
    expect(rows()[3].querySelector('a')!.getAttribute('href')).toBe('/students/7');
    expect(rows()[4].textContent).toContain('نفس اسم');
    expect(rows()[4].textContent).toContain('سطر 2');

    const warning = el.querySelector('.status.warning')!;
    expect(warning.textContent).toContain('الصف السابع');
    expect(warning.querySelector('a')!.getAttribute('href')).toBe('/settings?tab=catalog');
  });

  it('imports the ticked rows of the same file with its token', async () => {
    const { el, file, box, button, click } = await render();

    box(5).click();
    box(2).click();
    expect(button('استيراد').textContent!.trim()).toBe('استيراد طالبين');
    await click(button('استيراد'));

    const request = http.expectOne('/api/students/import');
    const body = request.request.body as FormData;
    expect((body.get('file') as File).name).toBe(file.name);
    expect(body.get('token')).toBe('abc123');
    expect(body.get('rows')).toBe('3,5');
    request.flush({ imported: 2 });
    await click(el);

    expect(el.querySelector('.import-table')).toBeNull();
    expect(el.querySelector('.status.success')!.textContent).toContain('تم استيراد طالبين.');
  });

  it('filters the rows and ticks every pickable row shown', async () => {
    const { el, rows, ticked, click } = await render();
    const chip = (label: string) =>
      Array.from(el.querySelectorAll<HTMLButtonElement>('button.chip')).find((b) =>
        b.textContent!.includes(label),
      )!;

    expect(chip('مكررة').textContent!.trim()).toBe('مكررة (2)');
    await click(chip('مكررة'));
    expect(rows().map((r) => r.cells[1].textContent!.trim())).toEqual(['5', '6']);

    await click(el.querySelector<HTMLInputElement>('thead input[type=checkbox]')!);
    await click(chip('الكل'));
    expect(ticked()).toEqual([2, 3, 5, 6]);

    await click(el.querySelector<HTMLInputElement>('thead input[type=checkbox]')!);
    expect(ticked()).toEqual([]);
    expect(
      Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === 'استيراد')!
        .disabled,
    ).toBe(true);
  });

  it('stops a choice above the plan limit before sending it', async () => {
    const { el, button } = await render({ ...preview, room: 1 });

    expect(el.querySelector('.status.error')!.textContent).toContain(
      'خطة السنتر تسمح بإضافة طالب واحد بس',
    );
    expect(button('استيراد').disabled).toBe(true);
  });

  it('words a file the server refuses', async () => {
    const fixture = TestBed.createComponent(StudentImportPage);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const input = el.querySelector<HTMLInputElement>('input[type=file]')!;
    Object.defineProperty(input, 'files', {
      value: [new File(['x'], 'a.csv')],
      configurable: true,
    });
    input.dispatchEvent(new Event('change'));
    http
      .expectOne('/api/students/import/preview')
      .flush({ errors: { grade: ['missing_column'] } }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(el.querySelector('.status.error')!.textContent).toContain('الملف ناقصه عمود «الصف»');

    // An Excel workbook is not sent at all.
    Object.defineProperty(input, 'files', {
      value: [new File(['x'], 'students.xlsx')],
      configurable: true,
    });
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(el.querySelector('.status.error')!.textContent).toContain('الملف لازم يكون CSV');
  });

  it('describes each problem of a row in words', () => {
    expect(
      rowProblems(
        row(9, {
          grade: 'الصف الثالث',
          errors: { phone: ['invalid_phone'], grade: ['archived'], notes: ['too_long'] },
        }),
      ),
    ).toEqual(['موبايل الطالب غير صحيح', 'الصف «الصف الثالث» مؤرشف', 'الملاحظات أطول من المسموح']);
  });
});
